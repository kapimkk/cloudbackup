using System.IO.Compression;
using System.Security.Cryptography;
using System.Text;
using CloudBackup.Domain.Backups;
using CloudBackup.Domain.Configuration;
using CloudBackup.Domain.Exceptions;
using CloudBackup.Infrastructure.Compression;
using CloudBackup.Infrastructure.Configuration;
using CloudBackup.Tests.Support;

namespace CloudBackup.Tests.Infrastructure;

public sealed class EncryptedZipTests : TempWorkspace
{
    private const string Password = "frase longa 123";

    private string PlainZip()
    {
        var path = Path.Combine(Root, "a.zip");
        using var archive = ZipFile.Open(path, ZipArchiveMode.Create);
        using (var writer = new StreamWriter(archive.CreateEntry("pasta/ação.txt").Open()))
            writer.Write("segredo-visivel");
        using (var stream = archive.CreateEntry("dados.bin").Open())
            stream.Write(RandomNumberGenerator.GetBytes(3_000_000));
        archive.CreateEntry("vazio.txt");
        return path;
    }

    [Fact]
    public async Task Protected_zip_replaces_the_open_one_and_opens_only_with_the_password()
    {
        var path = await new ArchiveProtector(new RecordingLogger()).ProtectAsync(PlainZip(), Password);

        Assert.True(EncryptedZip.IsEncrypted(path));
        Assert.Equal([path], Directory.GetFiles(Root));
        Assert.DoesNotContain("segredo-visivel", Encoding.Latin1.GetString(File.ReadAllBytes(path)), StringComparison.Ordinal);
        Assert.True(EncryptedZip.PasswordOpens(path, Password));
        Assert.False(EncryptedZip.PasswordOpens(path, "outra senha qualquer"));

        var output = Path.Combine(Root, "saida");
        EncryptedZip.ExtractAll(path, output, Password, default);
        Assert.Equal("segredo-visivel", File.ReadAllText(Path.Combine(output, "pasta", "ação.txt")));
        Assert.Equal(3_000_000, new FileInfo(Path.Combine(output, "dados.bin")).Length);
        Assert.Equal(0, new FileInfo(Path.Combine(output, "vazio.txt")).Length);
    }

    [Fact]
    public async Task Changed_bytes_are_detected()
    {
        var path = await new ArchiveProtector(new RecordingLogger()).ProtectAsync(PlainZip(), Password);
        var bytes = File.ReadAllBytes(path);
        bytes[bytes.Length / 2] ^= 0xFF;
        File.WriteAllBytes(path, bytes);

        Assert.ThrowsAny<Exception>(() => EncryptedZip.Verify(path, Password, default));
    }

    [Fact]
    public async Task Dump_without_zip_becomes_a_protected_zip_and_saved_passwords_open_it()
    {
        var dump = Path.Combine(Root, "vendas.dump");
        File.WriteAllText(dump, "PGDMP");
        var path = await new ArchiveProtector(new RecordingLogger()).ProtectAsync(dump, Password);
        Assert.EndsWith(".zip", path, StringComparison.Ordinal);
        Assert.False(File.Exists(dump));

        var config = new InMemoryConfigService();
        var book = new ZipPasswordBook(config);
        await Assert.ThrowsAsync<ZipPasswordException>(() => book.ResolveAsync(path, null));
        config.Config.BackupJobs[0].ZipPassword = Password;
        Assert.Equal(Password, await book.ResolveAsync(path, null));
        Assert.Null(await book.ResolveAsync(PlainZip(), null));
    }

    [Theory]
    [InlineData("", false)]
    [InlineData("curta", false)]
    [InlineData("senha com ação", false)]
    [InlineData("uma frase boa!", true)]
    public void Password_rules(string password, bool valid) => Assert.Equal(valid, ZipPasswordRules.Validate(password).Length == 0);

    [Fact]
    public async Task Zip_password_is_not_readable_in_config()
    {
        var config = AppConfig.CreateDefault();
        config.BackupJobs[0].EncryptZip = true;
        config.BackupJobs[0].ZipPassword = Password;
        config.BackupJobs[1].ZipPassword = Password + "2";
        config.BackupJobs[1].DatabaseConfig!.Password = "senha-do-banco";
        await new JsonConfigService(Paths, new RecordingLogger()).SaveAsync(config);

        var text = await File.ReadAllTextAsync(Paths.ConfigFilePath);
        Assert.DoesNotContain(Password, text, StringComparison.Ordinal);
        Assert.DoesNotContain("senha-do-banco", text, StringComparison.Ordinal);

        var loaded = await new JsonConfigService(Paths, new RecordingLogger()).LoadAsync();
        Assert.True(loaded.BackupJobs[0].EncryptZip);
        Assert.Equal(Password, loaded.BackupJobs[0].ZipPassword);
        Assert.Equal(Password + "2", loaded.BackupJobs[1].ZipPassword);
        Assert.Equal("senha-do-banco", loaded.BackupJobs[1].DatabaseConfig!.Password);
    }
}
