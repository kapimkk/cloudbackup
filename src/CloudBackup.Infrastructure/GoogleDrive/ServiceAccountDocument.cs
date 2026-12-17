using System.Text.Json;
using System.Text.Json.Serialization;
using CloudBackup.Domain.Exceptions;
using CloudBackup.Infrastructure.Security;

namespace CloudBackup.Infrastructure.GoogleDrive;

/// <summary>
/// Grava e lê o JSON da conta de serviço sem o operador editar o arquivo.
/// </summary>
public static class ServiceAccountDocument
{
    private static readonly JsonSerializerOptions Options = new() { WriteIndented = true };

    /// <summary>Dados editados na tela.</summary>
    public sealed class Fields
    {
        /// <summary>Projeto Google Cloud.</summary>
        public string ProjectId { get; init; } = string.Empty;

        /// <summary>E-mail da conta de serviço.</summary>
        public string ClientEmail { get; init; } = string.Empty;

        /// <summary>Identificador da chave. Pode ficar vazio.</summary>
        public string PrivateKeyId { get; init; } = string.Empty;

        /// <summary>Chave privada PEM.</summary>
        public string PrivateKey { get; init; } = string.Empty;
    }

    /// <summary>Lê o JSON se ele existir e for uma conta de serviço.</summary>
    public static Fields? TryRead(string path)
    {
        if (string.IsNullOrWhiteSpace(path) || !File.Exists(path))
            return null;

        try
        {
            var body = JsonSerializer.Deserialize<Body>(SecureFile.ReadAllText(path), Options);
            if (body is null || !string.Equals(body.Type, "service_account", StringComparison.OrdinalIgnoreCase))
                return null;

            return new Fields
            {
                ProjectId = body.ProjectId ?? string.Empty,
                ClientEmail = body.ClientEmail ?? string.Empty,
                PrivateKeyId = body.PrivateKeyId ?? string.Empty,
                PrivateKey = body.PrivateKey ?? string.Empty
            };
        }
        catch (Exception exception) when (exception is JsonException or BackupExecutionException)
        {
            return null;
        }
    }

    /// <summary>Grava credentials/chaves.json no formato aceito pelo Google.</summary>
    public static void Write(string path, Fields fields)
    {
        ArgumentNullException.ThrowIfNull(fields);
        if (string.IsNullOrWhiteSpace(fields.ProjectId))
            throw new BackupExecutionException("Informe o projeto do Google Cloud.");

        if (string.IsNullOrWhiteSpace(fields.ClientEmail) || !fields.ClientEmail.Contains('@'))
            throw new BackupExecutionException("Informe o e-mail da conta de serviço.");

        var key = NormalizeKey(fields.PrivateKey);
        var directory = Path.GetDirectoryName(path);
        if (!string.IsNullOrEmpty(directory))
            Directory.CreateDirectory(directory);

        var body = new Body
        {
            Type = "service_account",
            ProjectId = fields.ProjectId.Trim(),
            PrivateKeyId = fields.PrivateKeyId?.Trim() ?? string.Empty,
            PrivateKey = key,
            ClientEmail = fields.ClientEmail.Trim(),
            ClientId = string.Empty,
            AuthUri = "https://accounts.google.com/o/oauth2/auth",
            TokenUri = "https://oauth2.googleapis.com/token",
            AuthProviderX509CertUrl = "https://www.googleapis.com/oauth2/v1/certs",
            ClientX509CertUrl = "https://www.googleapis.com/robot/v1/metadata/x509/"
                + Uri.EscapeDataString(fields.ClientEmail.Trim()),
            UniverseDomain = "googleapis.com"
        };
        SecureFile.WriteAllText(path, JsonSerializer.Serialize(body, Options));
    }

    private static string NormalizeKey(string? value)
    {
        var key = (value ?? string.Empty).Trim().Replace("\\n", "\n", StringComparison.Ordinal);
        if (!key.Contains("BEGIN PRIVATE KEY", StringComparison.Ordinal))
            throw new BackupExecutionException("Cole a chave privada completa, com a linha BEGIN PRIVATE KEY.");

        if (!key.EndsWith('\n'))
            key += "\n";

        return key;
    }

    private sealed class Body
    {
        [JsonPropertyName("type")]
        public string Type { get; set; } = "service_account";

        [JsonPropertyName("project_id")]
        public string ProjectId { get; set; } = string.Empty;

        [JsonPropertyName("private_key_id")]
        public string PrivateKeyId { get; set; } = string.Empty;

        [JsonPropertyName("private_key")]
        public string PrivateKey { get; set; } = string.Empty;

        [JsonPropertyName("client_email")]
        public string ClientEmail { get; set; } = string.Empty;

        [JsonPropertyName("client_id")]
        public string ClientId { get; set; } = string.Empty;

        [JsonPropertyName("auth_uri")]
        public string AuthUri { get; set; } = string.Empty;

        [JsonPropertyName("token_uri")]
        public string TokenUri { get; set; } = string.Empty;

        [JsonPropertyName("auth_provider_x509_cert_url")]
        public string AuthProviderX509CertUrl { get; set; } = string.Empty;

        [JsonPropertyName("client_x509_cert_url")]
        public string ClientX509CertUrl { get; set; } = string.Empty;

        [JsonPropertyName("universe_domain")]
        public string UniverseDomain { get; set; } = "googleapis.com";
    }
}
