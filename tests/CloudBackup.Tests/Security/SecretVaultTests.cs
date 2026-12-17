using System.Text;
using CloudBackup.Domain.Configuration;
using CloudBackup.Domain.Exceptions;
using CloudBackup.Infrastructure.Configuration;
using CloudBackup.Infrastructure.Logging;
using CloudBackup.Infrastructure.Portability;
using CloudBackup.Infrastructure.Security;
using CloudBackup.Tests.Support;
using Google.Apis.Auth.OAuth2.Responses;
using Google.Apis.Json;
using Google.Apis.Util.Store;

namespace CloudBackup.Tests.Security;

public sealed class SecretVaultTests : TempWorkspace
{
    // Iterações baixas só para o teste ser rápido; o programa usa 600.000.
    private const int TestIterations = 2_000;
    private const string Master = "cavalo correto bateria grampo";

    private string MachineDirectory(string name) => Path.Combine(Root, "maquina-" + name);

    private SecretVault NewVault(string machine = "a") =>
        new(Paths.CredentialsDirectory, new MachineKeyStore(MachineDirectory(machine)), TestIterations);

    [Fact]
    public void Created_vault_encrypts_and_opens_with_the_master_password_only()
    {
        var vault = NewVault();
        vault.Create(Master);
        var sealedBytes = vault.Encrypt("segredo-do-token"u8, SecretVault.FilePurpose);

        Assert.True(SecretVault.IsEncrypted(sealedBytes));
        Assert.DoesNotContain("segredo", Encoding.UTF8.GetString(sealedBytes), StringComparison.Ordinal);
        var header = File.ReadAllText(vault.HeaderPath);
        Assert.Contains("PBKDF2-HMAC-SHA256", header, StringComparison.Ordinal);

        var otherComputer = NewVault("b");
        Assert.False(otherComputer.TryUnlockFromMachine());
        Assert.False(otherComputer.Unlock("senha errada qualquer"));
        Assert.Throws<BackupExecutionException>(() => otherComputer.Decrypt(sealedBytes, SecretVault.FilePurpose));

        Assert.True(otherComputer.Unlock(Master));
        Assert.Equal("segredo-do-token", Encoding.UTF8.GetString(otherComputer.Decrypt(sealedBytes, SecretVault.FilePurpose)));

        // Depois de desbloqueado uma vez, o mesmo computador abre sozinho (como o backup agendado).
        Assert.True(NewVault("b").TryUnlockFromMachine());
    }

    [Fact]
    public void Altered_file_or_header_does_not_open()
    {
        var vault = NewVault();
        vault.Create(Master);
        var sealedBytes = vault.Encrypt("dados"u8, SecretVault.FilePurpose);
        sealedBytes[^1] ^= 0x01;
        Assert.Throws<BackupExecutionException>(() => vault.Decrypt(sealedBytes, SecretVault.FilePurpose));

        // Baixar as iterações no cofre.json (para facilitar ataque) é recusado na leitura.
        var original = File.ReadAllText(vault.HeaderPath);
        File.WriteAllText(vault.HeaderPath, original.Replace($"\"iterations\": {TestIterations}", "\"iterations\": 1", StringComparison.Ordinal));
        Assert.Throws<BackupExecutionException>(() => NewVault("c").Unlock(Master));

        // Qualquer outra troca nos parâmetros invalida a chave guardada (o AAD amarra os parâmetros).
        File.WriteAllText(vault.HeaderPath, original.Replace($"\"iterations\": {TestIterations}", "\"iterations\": 100000", StringComparison.Ordinal));
        Assert.False(NewVault("d").Unlock(Master));
    }

    [Fact]
    public void Changing_the_master_password_keeps_the_data()
    {
        var vault = NewVault();
        vault.Create(Master);
        var sealedBytes = vault.Encrypt("dados"u8, SecretVault.FilePurpose);

        Assert.Throws<BackupExecutionException>(() => vault.ChangePassword("errada errada", "outra senha bem longa"));
        vault.ChangePassword(Master, "outra senha bem longa");

        var fresh = NewVault("d");
        Assert.False(fresh.Unlock(Master));
        Assert.True(fresh.Unlock("outra senha bem longa"));
        Assert.Equal("dados", Encoding.UTF8.GetString(fresh.Decrypt(sealedBytes, SecretVault.FilePurpose)));
    }

    [Fact]
    public void Forgetting_this_computer_requires_the_password_again()
    {
        var vault = NewVault();
        vault.Create(Master);
        vault.ForgetThisMachine();

        Assert.False(vault.IsUnlocked);
        Assert.False(NewVault().TryUnlockFromMachine());
    }

    [Theory]
    [InlineData("curta", "curta", false)]
    [InlineData("aaaaaaaaaaaa", "aaaaaaaaaaaa", false)]
    [InlineData("frase longa ok", "frase longa outra", false)]
    [InlineData("frase longa ok", "frase longa ok", true)]
    public void New_master_password_rules(string password, string confirmation, bool valid)
    {
        Assert.Equal(valid, SecretVault.ValidateNewPassword(password, confirmation).Length == 0);
    }

    [Fact]
    public void Migration_encrypts_tokens_and_credentials_and_keeps_them_readable()
    {
        Directory.CreateDirectory(Paths.TokensDirectory);
        Directory.CreateDirectory(Paths.CredentialsDirectory);
        var token = Path.Combine(Paths.TokensDirectory, "Google.Apis.Auth.OAuth2.Responses.TokenResponse-cloudbackup-portable");
        var client = Path.Combine(Paths.CredentialsDirectory, "client_secret_1.json");
        File.WriteAllText(token, "{\"refresh_token\":\"1//abc\"}");
        File.WriteAllText(client, "{\"installed\":{\"client_secret\":\"xyz\"}}");

        var vault = NewVault();
        vault.Create(Master);
        var count = VaultMigration.EncryptPortableSecrets(Paths, vault);

        Assert.Equal(2, count);
        Assert.True(SecureFile.IsEncrypted(token));
        Assert.True(SecureFile.IsEncrypted(client));
        Assert.False(SecureFile.IsEncrypted(vault.HeaderPath));
        Assert.DoesNotContain("1//abc", File.ReadAllText(token), StringComparison.Ordinal);
        Assert.Equal("{\"refresh_token\":\"1//abc\"}", SecureFile.ReadAllText(token, vault));
        Assert.Equal(0, VaultMigration.EncryptPortableSecrets(Paths, vault));

        var locked = NewVault("z");
        Assert.Throws<BackupExecutionException>(() => SecureFile.ReadAllText(token, locked));

        Assert.Equal(2, VaultMigration.DeleteEncryptedSecrets(Paths));
        Assert.True(File.Exists(vault.HeaderPath));
    }

    [Fact]
    public async Task Google_token_store_writes_encrypted_and_reads_old_plain_tokens()
    {
        var vault = NewVault();
        Directory.CreateDirectory(Paths.TokensDirectory);
        var legacy = Path.Combine(Paths.TokensDirectory, FileDataStore.GenerateStoredKey("cloudbackup-portable", typeof(TokenResponse)));
        File.WriteAllText(legacy, NewtonsoftJsonSerializer.Instance.Serialize(new TokenResponse { RefreshToken = "1//antigo" }));

        vault.Create(Master);
        var store = new EncryptedFileDataStore(Paths.TokensDirectory, vault);
        Assert.Equal("1//antigo", (await store.GetAsync<TokenResponse>("cloudbackup-portable")).RefreshToken);

        await store.StoreAsync("cloudbackup-portable", new TokenResponse { RefreshToken = "1//novo" });
        Assert.DoesNotContain("1//novo", File.ReadAllText(legacy), StringComparison.Ordinal);
        Assert.Equal("1//novo", (await store.GetAsync<TokenResponse>("cloudbackup-portable")).RefreshToken);

        await store.ClearAsync();
        Assert.Null(await store.GetAsync<TokenResponse>("cloudbackup-portable"));
    }

    private static AppConfig WithPassword(string password)
    {
        var config = AppConfig.CreateDefault();
        config.BackupJobs[1].DatabaseConfig!.Password = password;
        return config;
    }

    [Fact]
    public async Task Config_passwords_go_to_the_vault_and_a_locked_vault_never_overwrites_them()
    {
        // Senha antiga com a chave da pasta (versão anterior).
        await new JsonConfigService(Paths, new RecordingLogger()).SaveAsync(WithPassword("s3nha"));
        Assert.True(File.Exists(Paths.PasswordKeyFilePath));

        var vault = NewVault();
        vault.Create(Master);
        var service = new JsonConfigService(Paths, new RecordingLogger(), vault);
        var loaded = await service.LoadAsync();

        Assert.Equal("s3nha", loaded.BackupJobs[1].DatabaseConfig!.Password);
        var disk = File.ReadAllText(Paths.ConfigFilePath);
        Assert.Contains(SecretVault.TextPrefix, disk, StringComparison.Ordinal);
        Assert.DoesNotContain(FolderSecretProtector.Prefix, disk, StringComparison.Ordinal);
        Assert.False(File.Exists(Paths.PasswordKeyFilePath));

        var locked = NewVault("outro-pc");
        var lockedService = new JsonConfigService(Paths, new RecordingLogger(), locked);
        var empty = await lockedService.LoadAsync();
        Assert.Equal(string.Empty, empty.BackupJobs[1].DatabaseConfig!.Password);
        await Assert.ThrowsAsync<CloudBackup.Domain.Exceptions.ConfigurationException>(() => lockedService.SaveAsync(empty));
        Assert.Equal(disk, File.ReadAllText(Paths.ConfigFilePath));

        Assert.True(locked.Unlock(Master));
        Assert.Equal("s3nha", (await lockedService.LoadAsync()).BackupJobs[1].DatabaseConfig!.Password);
    }

    [Theory]
    [InlineData("PGPASSWORD=abc123 pg_dump", "abc123")]
    [InlineData("{\"client_secret\": \"GOCSPX-xyz\"}", "GOCSPX-xyz")]
    [InlineData("Authorization: Bearer ya29.a0AfH6SMBxxxxxxx", "ya29.a0AfH6SMBxxxxxxx")]
    [InlineData("token 1//0gAbCdEfGhIjKlMn solto", "1//0gAbCdEfGhIjKlMn")]
    [InlineData("refresh_token=1//zzzzzzzzzzzz", "1//zzzzzzzzzzzz")]
    public void Logs_never_keep_tokens_or_secrets(string message, string secret)
    {
        Assert.DoesNotContain(secret, LogSanitizer.Sanitize(message), StringComparison.Ordinal);
    }

    [Fact]
    public void Text_with_normal_words_is_not_redacted()
    {
        const string message = "OAuth token not found. Open the application in GUI mode once.";
        Assert.Equal(message, LogSanitizer.Sanitize(message));
    }
}
