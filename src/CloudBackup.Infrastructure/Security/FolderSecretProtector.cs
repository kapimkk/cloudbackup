using System.Security.Cryptography;
using System.Text;

namespace CloudBackup.Infrastructure.Security;

/// <summary>
/// Cifra senhas do config.json com uma chave guardada na própria pasta portátil
/// (<c>credentials/senhas.key</c>). As senhas abrem em qualquer computador para onde a pasta for
/// levada, mas não aparecem em texto no config.json. Quem tiver a pasta inteira consegue abri-las:
/// guarde a pasta como guardaria as senhas.
/// </summary>
public sealed class FolderSecretProtector(string keyFilePath)
{
    /// <summary>Prefixo dos valores cifrados com a chave da pasta.</summary>
    public const string Prefix = "pasta:";

    private const int NonceSize = 12;
    private const int TagSize = 16;

    /// <summary>Arquivo da chave.</summary>
    public string KeyFilePath { get; } = keyFilePath;

    /// <summary>O valor foi cifrado com a chave da pasta.</summary>
    public static bool IsProtected(string? value) =>
        value is not null && value.StartsWith(Prefix, StringComparison.Ordinal);

    /// <summary>Cifra o texto, criando a chave na primeira vez. Vazio continua vazio.</summary>
    public string Protect(string? plain)
    {
        if (string.IsNullOrEmpty(plain) || IsProtected(plain) || SecretProtector.IsProtected(plain))
            return plain ?? string.Empty;

        var key = LoadOrCreateKey();
        var data = Encoding.UTF8.GetBytes(plain);
        var nonce = RandomNumberGenerator.GetBytes(NonceSize);
        var cipher = new byte[data.Length];
        var tag = new byte[TagSize];
        using (var aes = new AesGcm(key, TagSize))
            aes.Encrypt(nonce, data, cipher, tag);

        return Prefix + Convert.ToBase64String([.. nonce, .. tag, .. cipher]);
    }

    /// <summary>Decifra o texto. Falso quando a chave sumiu ou não é a mesma que cifrou.</summary>
    public bool TryUnprotect(string? stored, out string plain)
    {
        plain = stored ?? string.Empty;
        if (!IsProtected(stored))
            return true;

        try
        {
            if (!File.Exists(KeyFilePath))
            {
                plain = string.Empty;
                return false;
            }

            var key = File.ReadAllBytes(KeyFilePath);
            var payload = Convert.FromBase64String(stored![Prefix.Length..]);
            if (key.Length != 32 || payload.Length < NonceSize + TagSize)
            {
                plain = string.Empty;
                return false;
            }

            var nonce = payload.AsSpan(0, NonceSize);
            var tag = payload.AsSpan(NonceSize, TagSize);
            var cipher = payload.AsSpan(NonceSize + TagSize);
            var data = new byte[cipher.Length];
            using (var aes = new AesGcm(key, TagSize))
                aes.Decrypt(nonce, cipher, tag, data);

            plain = Encoding.UTF8.GetString(data);
            return true;
        }
        catch (Exception exception) when (exception is FormatException or CryptographicException or IOException or UnauthorizedAccessException)
        {
            plain = string.Empty;
            return false;
        }
    }

    private byte[] LoadOrCreateKey()
    {
        if (File.Exists(KeyFilePath))
        {
            var existing = File.ReadAllBytes(KeyFilePath);
            if (existing.Length == 32)
                return existing;
        }

        Directory.CreateDirectory(Path.GetDirectoryName(KeyFilePath)!);
        var key = RandomNumberGenerator.GetBytes(32);
        File.WriteAllBytes(KeyFilePath, key);
        return key;
    }
}
