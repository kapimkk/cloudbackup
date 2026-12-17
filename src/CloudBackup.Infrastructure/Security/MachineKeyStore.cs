using System.Text;

namespace CloudBackup.Infrastructure.Security;

/// <summary>
/// Guarda, fora da pasta portátil, a chave do cofre já aberta neste computador, para o backup agendado
/// rodar sem pedir a senha mestra.
/// </summary>
public interface IMachineKeyStore
{
    /// <summary>Chave guardada para o cofre, ou nulo.</summary>
    byte[]? Load(string vaultId);

    /// <summary>Guarda a chave do cofre neste computador.</summary>
    void Save(string vaultId, byte[] key);

    /// <summary>Esquece a chave do cofre neste computador.</summary>
    void Delete(string vaultId);
}

/// <summary>
/// Windows: chave cifrada com DPAPI do usuário em %LOCALAPPDATA%\CloudBackupPortable\cofre.
/// Linux: arquivo com permissão 0600 em ~/.config/cloudbackup-portable/cofre (o mesmo modelo das chaves SSH).
/// Fica fora da pasta do programa: copiar a pasta não leva este desbloqueio junto.
/// </summary>
public sealed class MachineKeyStore(string? directory = null) : IMachineKeyStore
{
    private static readonly byte[] Entropy = Encoding.UTF8.GetBytes("CloudBackupPortable.vault.machine.v1");

    /// <summary>Pasta onde ficam as chaves deste usuário.</summary>
    public string Directory { get; } = directory ?? DefaultDirectory();

    /// <inheritdoc />
    public byte[]? Load(string vaultId)
    {
        var path = PathFor(vaultId);
        try
        {
            if (!File.Exists(path))
                return null;

            var stored = File.ReadAllBytes(path);
            var key = SecretProtector.IsSupported ? SecretProtector.TryUnprotectBytes(stored, Entropy) : stored;
            return key is { Length: 32 } ? key : null;
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            return null;
        }
    }

    /// <inheritdoc />
    public void Save(string vaultId, byte[] key)
    {
        ArgumentNullException.ThrowIfNull(key);
        System.IO.Directory.CreateDirectory(Directory);
        var path = PathFor(vaultId);
        var data = SecretProtector.IsSupported ? SecretProtector.ProtectBytes(key, Entropy) : key;
        var temporary = path + ".tmp";
        File.WriteAllBytes(temporary, data);
        if (!OperatingSystem.IsWindows())
            File.SetUnixFileMode(temporary, UnixFileMode.UserRead | UnixFileMode.UserWrite);
        File.Move(temporary, path, overwrite: true);
    }

    /// <inheritdoc />
    public void Delete(string vaultId)
    {
        var path = PathFor(vaultId);
        if (File.Exists(path))
            File.Delete(path);
    }

    private string PathFor(string vaultId)
    {
        if (!Guid.TryParse(vaultId, out var id))
            throw new ArgumentException("Identificador de cofre inválido.", nameof(vaultId));

        return Path.Combine(Directory, id.ToString("N") + ".key");
    }

    private static string DefaultDirectory()
    {
        if (OperatingSystem.IsWindows())
        {
            return Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                "CloudBackupPortable",
                "cofre");
        }

        var config = Environment.GetEnvironmentVariable("XDG_CONFIG_HOME");
        if (string.IsNullOrWhiteSpace(config))
            config = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".config");

        return Path.Combine(config, "cloudbackup-portable", "cofre");
    }
}
