using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using CloudBackup.Domain.Exceptions;

namespace CloudBackup.Infrastructure.Security;

/// <summary>
/// Cofre dos dados sensíveis da pasta portátil (tokens do Google, credenciais e senhas de banco).
/// <para>
/// Uma chave aleatória de 256 bits (DEK) cifra cada arquivo com AES-256-GCM (NIST SP 800-38D: nonce
/// aleatório de 96 bits, tag de 128 bits; a tag garante a integridade: arquivo alterado não abre).
/// A DEK é guardada de dois jeitos:
/// </para>
/// <list type="bullet">
/// <item>em <c>credentials/cofre.json</c>, cifrada com uma chave derivada da senha mestra
/// (PBKDF2-HMAC-SHA256, 600.000 iterações, sal de 16 bytes, conforme o OWASP Password Storage Cheat Sheet);</item>
/// <item>em cada computador já desbloqueado, fora da pasta (<see cref="IMachineKeyStore"/>, DPAPI no Windows),
/// para o backup agendado rodar sem digitar nada.</item>
/// </list>
/// Quem copiar só a pasta precisa da senha mestra para abrir qualquer segredo.
/// </summary>
public sealed class SecretVault
{
    /// <summary>Nome do arquivo do cofre, dentro de credentials/.</summary>
    public const string FileName = "cofre.json";

    /// <summary>Tamanho mínimo da senha mestra.</summary>
    public const int MinimumPasswordLength = 10;

    /// <summary>Iterações do PBKDF2-HMAC-SHA256 para cofres novos (OWASP).</summary>
    public const int DefaultIterations = 600_000;

    /// <summary>Prefixo das senhas do config.json cifradas pelo cofre.</summary>
    public const string TextPrefix = "cofre:";

    /// <summary>Uso dos arquivos cifrados (entra no AAD).</summary>
    public const string FilePurpose = "arquivo";

    /// <summary>Uso das senhas do config.json (entra no AAD).</summary>
    public const string PasswordPurpose = "senha";

    private const int MinimumIterations = 100_000;
    private const int KeySize = 32;
    private const int SaltSize = 16;
    private const int NonceSize = 12;
    private const int TagSize = 16;
    private static readonly byte[] Magic = "CBV1"u8.ToArray();

    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = true,
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase
    };

    private readonly IMachineKeyStore _machine;
    private readonly int _iterations;
    private readonly object _gate = new();
    private byte[]? _key;
    private Header? _header;

    /// <summary>Cria o cofre de uma pasta de credenciais.</summary>
    public SecretVault(string credentialsDirectory, IMachineKeyStore machine, int iterations = DefaultIterations)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(credentialsDirectory);
        ArgumentNullException.ThrowIfNull(machine);
        CredentialsDirectory = credentialsDirectory;
        _machine = machine;
        _iterations = Math.Max(iterations, 1);
    }

    /// <summary>Cofre do processo (o mesmo do contêiner de serviços).</summary>
    public static SecretVault? Current { get; set; }

    /// <summary>Pasta credentials/ da pasta portátil.</summary>
    public string CredentialsDirectory { get; }

    /// <summary>Arquivo do cofre.</summary>
    public string HeaderPath => Path.Combine(CredentialsDirectory, FileName);

    /// <summary>A pasta já tem cofre (senha mestra criada).</summary>
    public bool Exists => File.Exists(HeaderPath);

    /// <summary>A chave está aberta neste processo.</summary>
    public bool IsUnlocked
    {
        get
        {
            lock (_gate)
                return _key is not null;
        }
    }

    /// <summary>Identificador do cofre (liga a chave deste computador à pasta).</summary>
    public string? Id => ReadHeaderOrNull()?.Id;

    /// <summary>Confere a senha mestra antes de criar ou trocar: devolve o problema ou vazio.</summary>
    public static string ValidateNewPassword(string? password, string? confirmation)
    {
        if (string.IsNullOrEmpty(password) || password.Length < MinimumPasswordLength)
            return $"A senha mestra precisa ter pelo menos {MinimumPasswordLength} caracteres. Uma frase com várias palavras é fácil de lembrar e difícil de adivinhar.";

        if (password.Trim().Length == 0 || password.Distinct().Count() < 4)
            return "A senha mestra é fácil demais de adivinhar. Use letras e palavras variadas.";

        if (!string.Equals(password, confirmation, StringComparison.Ordinal))
            return "A confirmação não é igual à senha mestra.";

        return string.Empty;
    }

    /// <summary>Cria o cofre com uma senha mestra nova e já o deixa aberto neste computador.</summary>
    public void Create(string password)
    {
        var problem = ValidateNewPassword(password, password);
        if (problem.Length > 0)
            throw new BackupExecutionException(problem);

        lock (_gate)
        {
            if (Exists)
                throw new BackupExecutionException("Esta pasta já tem senha mestra.");

            var key = RandomNumberGenerator.GetBytes(KeySize);
            var header = new Header { Id = Guid.NewGuid().ToString(), Iterations = _iterations, CreatedAt = DateTimeOffset.Now };
            Wrap(header, key, password);
            WriteHeader(header);
            _header = header;
            _key = key;
            _machine.Save(header.Id, key);
        }
    }

    /// <summary>Abre o cofre com a senha mestra e lembra neste computador. Falso com senha errada.</summary>
    public bool Unlock(string password)
    {
        var header = ReadHeader();
        var key = Unwrap(header, password);
        if (key is null)
            return false;

        lock (_gate)
        {
            _header = header;
            _key = key;
        }

        _machine.Save(header.Id, key);
        return true;
    }

    /// <summary>Abre com a chave já guardada neste computador. Falso quando o computador ainda não foi desbloqueado.</summary>
    public bool TryUnlockFromMachine()
    {
        if (IsUnlocked)
            return true;

        var header = ReadHeaderOrNull();
        if (header is null)
            return false;

        var key = _machine.Load(header.Id);
        if (key is null || !KeyMatches(header, key))
            return false;

        lock (_gate)
        {
            _header = header;
            _key = key;
        }

        return true;
    }

    /// <summary>Troca a senha mestra. Os arquivos continuam com a mesma chave.</summary>
    public void ChangePassword(string current, string next)
    {
        var problem = ValidateNewPassword(next, next);
        if (problem.Length > 0)
            throw new BackupExecutionException(problem);

        var header = ReadHeader();
        var key = Unwrap(header, current)
            ?? throw new BackupExecutionException("A senha mestra atual está errada.");

        var updated = new Header { Id = header.Id, Iterations = _iterations, CreatedAt = header.CreatedAt };
        Wrap(updated, key, next);
        lock (_gate)
        {
            WriteHeader(updated);
            _header = updated;
            _key = key;
        }

        _machine.Save(updated.Id, key);
    }

    /// <summary>Esquece o desbloqueio deste computador (a pasta continua com o cofre).</summary>
    public void ForgetThisMachine()
    {
        var id = ReadHeaderOrNull()?.Id;
        if (id is not null)
            _machine.Delete(id);

        Lock();
    }

    /// <summary>Fecha a chave neste processo.</summary>
    public void Lock()
    {
        lock (_gate)
        {
            if (_key is not null)
                CryptographicOperations.ZeroMemory(_key);
            _key = null;
        }
    }

    /// <summary>Apaga o cofre (para recomeçar quando a senha mestra foi esquecida).</summary>
    public void Reset()
    {
        ForgetThisMachine();
        lock (_gate)
        {
            if (File.Exists(HeaderPath))
                File.Delete(HeaderPath);
            _header = null;
        }
    }

    /// <summary>O conteúdo já está cifrado pelo cofre.</summary>
    public static bool IsEncrypted(ReadOnlySpan<byte> data) =>
        data.Length >= Magic.Length + NonceSize + TagSize && data[..Magic.Length].SequenceEqual(Magic);

    /// <summary>Cifra bytes com AES-256-GCM.</summary>
    public byte[] Encrypt(ReadOnlySpan<byte> plain, string purpose)
    {
        var (key, id) = RequireKey();
        var nonce = RandomNumberGenerator.GetBytes(NonceSize);
        var output = new byte[Magic.Length + NonceSize + TagSize + plain.Length];
        Magic.CopyTo(output, 0);
        nonce.CopyTo(output, Magic.Length);
        using var aes = new AesGcm(key, TagSize);
        aes.Encrypt(
            nonce,
            plain,
            output.AsSpan(Magic.Length + NonceSize + TagSize),
            output.AsSpan(Magic.Length + NonceSize, TagSize),
            Aad(id, purpose));
        return output;
    }

    /// <summary>Decifra bytes; falha se o arquivo foi alterado ou é de outro cofre.</summary>
    public byte[] Decrypt(ReadOnlySpan<byte> data, string purpose)
    {
        if (!IsEncrypted(data))
            throw new BackupExecutionException("O arquivo não está no formato do cofre.");

        var (key, id) = RequireKey();
        var nonce = data.Slice(Magic.Length, NonceSize);
        var tag = data.Slice(Magic.Length + NonceSize, TagSize);
        var cipher = data[(Magic.Length + NonceSize + TagSize)..];
        var plain = new byte[cipher.Length];
        try
        {
            using var aes = new AesGcm(key, TagSize);
            aes.Decrypt(nonce, cipher, tag, plain, Aad(id, purpose));
            return plain;
        }
        catch (CryptographicException)
        {
            throw new BackupExecutionException(
                "Um arquivo protegido foi alterado ou é de outra pasta e não pôde ser aberto. Se ele foi trocado, autorize ou importe de novo.");
        }
    }

    /// <summary>Cifra uma senha do config.json.</summary>
    public string ProtectText(string? plain)
    {
        if (string.IsNullOrEmpty(plain) || plain.StartsWith(TextPrefix, StringComparison.Ordinal))
            return plain ?? string.Empty;

        return TextPrefix + Convert.ToBase64String(Encrypt(Encoding.UTF8.GetBytes(plain), PasswordPurpose));
    }

    /// <summary>Decifra uma senha do config.json. Falso com o cofre trancado ou valor alterado.</summary>
    public bool TryUnprotectText(string? stored, out string plain)
    {
        plain = stored ?? string.Empty;
        if (stored is null || !stored.StartsWith(TextPrefix, StringComparison.Ordinal))
            return true;

        if (!IsUnlocked)
        {
            plain = string.Empty;
            return false;
        }

        try
        {
            plain = Encoding.UTF8.GetString(Decrypt(Convert.FromBase64String(stored[TextPrefix.Length..]), PasswordPurpose));
            return true;
        }
        catch (Exception exception) when (exception is FormatException or BackupExecutionException)
        {
            plain = string.Empty;
            return false;
        }
    }

    private (byte[] Key, string Id) RequireKey()
    {
        lock (_gate)
        {
            if (_key is null || _header is null)
            {
                throw new BackupExecutionException(
                    "Os dados protegidos estão trancados. Abra o CloudBackup neste computador e digite a senha mestra.");
            }

            return (_key, _header.Id);
        }
    }

    private static byte[] Aad(string id, string purpose) =>
        Encoding.UTF8.GetBytes("cloudbackup-vault-v1|" + id + "|" + purpose);

    private static byte[] HeaderAad(Header header) =>
        Encoding.UTF8.GetBytes("cloudbackup-vault-key-v1|" + header.Id + "|" + header.Kdf + "|" + header.Iterations.ToString(System.Globalization.CultureInfo.InvariantCulture));

    private static void Wrap(Header header, byte[] key, string password)
    {
        var salt = RandomNumberGenerator.GetBytes(SaltSize);
        var kek = Derive(password, salt, header.Iterations);
        try
        {
            var nonce = RandomNumberGenerator.GetBytes(NonceSize);
            var cipher = new byte[key.Length];
            var tag = new byte[TagSize];
            using (var aes = new AesGcm(kek, TagSize))
                aes.Encrypt(nonce, key, cipher, tag, HeaderAad(header));

            header.Salt = Convert.ToBase64String(salt);
            header.WrappedKey = Convert.ToBase64String([.. nonce, .. tag, .. cipher]);
            header.Check = Convert.ToBase64String(KeyCheck(key));
        }
        finally
        {
            CryptographicOperations.ZeroMemory(kek);
        }
    }

    private static byte[]? Unwrap(Header header, string password)
    {
        if (string.IsNullOrEmpty(password))
            return null;

        byte[] salt;
        byte[] wrapped;
        try
        {
            salt = Convert.FromBase64String(header.Salt);
            wrapped = Convert.FromBase64String(header.WrappedKey);
        }
        catch (FormatException)
        {
            throw new BackupExecutionException("O arquivo credentials/cofre.json está danificado.");
        }

        if (wrapped.Length != NonceSize + TagSize + KeySize)
            throw new BackupExecutionException("O arquivo credentials/cofre.json está danificado.");

        var kek = Derive(password, salt, header.Iterations);
        try
        {
            var key = new byte[KeySize];
            using var aes = new AesGcm(kek, TagSize);
            aes.Decrypt(
                wrapped.AsSpan(0, NonceSize),
                wrapped.AsSpan(NonceSize + TagSize),
                wrapped.AsSpan(NonceSize, TagSize),
                key,
                HeaderAad(header));
            return key;
        }
        catch (CryptographicException)
        {
            return null;
        }
        finally
        {
            CryptographicOperations.ZeroMemory(kek);
        }
    }

    private static bool KeyMatches(Header header, byte[] key)
    {
        try
        {
            return CryptographicOperations.FixedTimeEquals(KeyCheck(key), Convert.FromBase64String(header.Check));
        }
        catch (FormatException)
        {
            return false;
        }
    }

    // Identifica a chave sem revelá-la: confirma que a chave guardada no computador é deste cofre.
    private static byte[] KeyCheck(byte[] key) =>
        HMACSHA256.HashData(key, "cloudbackup-vault-check-v1"u8);

    private static byte[] Derive(string password, byte[] salt, int iterations) =>
        Rfc2898DeriveBytes.Pbkdf2(Encoding.UTF8.GetBytes(password), salt, iterations, HashAlgorithmName.SHA256, KeySize);

    private Header ReadHeader() =>
        ReadHeaderOrNull() ?? throw new BackupExecutionException("Esta pasta ainda não tem senha mestra.");

    private Header? ReadHeaderOrNull()
    {
        lock (_gate)
        {
            if (_header is not null && File.Exists(HeaderPath))
                return _header;
        }

        if (!File.Exists(HeaderPath))
            return null;

        Header? header;
        try
        {
            header = JsonSerializer.Deserialize<Header>(File.ReadAllText(HeaderPath), JsonOptions);
        }
        catch (JsonException)
        {
            throw new BackupExecutionException("O arquivo credentials/cofre.json está danificado.");
        }

        if (header is null
            || header.Version != 1
            || header.Kdf != Header.Pbkdf2
            || header.Iterations < MinimumIterations && header.Iterations != _iterations
            || !Guid.TryParse(header.Id, out _))
        {
            throw new BackupExecutionException("O arquivo credentials/cofre.json está danificado ou é de uma versão mais nova.");
        }

        return header;
    }

    private void WriteHeader(Header header)
    {
        Directory.CreateDirectory(CredentialsDirectory);
        var temporary = HeaderPath + ".tmp";
        File.WriteAllText(temporary, JsonSerializer.Serialize(header, JsonOptions));
        File.Move(temporary, HeaderPath, overwrite: true);
    }

    private sealed class Header
    {
        public const string Pbkdf2 = "PBKDF2-HMAC-SHA256";

        public int Version { get; set; } = 1;

        public string Id { get; set; } = string.Empty;

        public string Kdf { get; set; } = Pbkdf2;

        public int Iterations { get; set; } = DefaultIterations;

        public string Salt { get; set; } = string.Empty;

        public string WrappedKey { get; set; } = string.Empty;

        public string Check { get; set; } = string.Empty;

        [JsonPropertyName("createdAt")]
        public DateTimeOffset CreatedAt { get; set; }
    }
}
