using System.Text.Json;
using System.Text.Json.Nodes;
using CloudBackup.Domain.Exceptions;
using CloudBackup.Infrastructure.Security;

namespace CloudBackup.Infrastructure.GoogleDrive;

/// <summary>
/// Lê e grava o client_secret.json de um aplicativo desktop do Google, para o usuário só colar ID e segredo.
/// </summary>
public static class OAuthClientDocument
{
    /// <summary>Campos do cliente OAuth.</summary>
    public sealed record Fields(string ClientId, string ClientSecret, string ProjectId);

    /// <summary>Lê o bloco <c>installed</c> (ou <c>web</c>). Devolve nulo se o arquivo não for de OAuth.</summary>
    public static Fields? TryRead(string path)
    {
        try
        {
            if (!File.Exists(path))
                return null;

            var root = JsonNode.Parse(SecureFile.ReadAllText(path));
            var block = root?["installed"] ?? root?["web"];
            if (block is null)
                return null;

            return new Fields(
                block["client_id"]?.GetValue<string>() ?? string.Empty,
                block["client_secret"]?.GetValue<string>() ?? string.Empty,
                block["project_id"]?.GetValue<string>() ?? string.Empty);
        }
        catch (Exception exception) when (exception is JsonException or IOException or UnauthorizedAccessException or InvalidOperationException or BackupExecutionException)
        {
            return null;
        }
    }

    /// <summary>Grava no formato baixado do Google Cloud Console.</summary>
    public static void Write(string path, Fields fields)
    {
        ArgumentNullException.ThrowIfNull(fields);
        var clientId = fields.ClientId?.Trim() ?? string.Empty;
        var secret = fields.ClientSecret?.Trim() ?? string.Empty;
        if (!clientId.EndsWith(".apps.googleusercontent.com", StringComparison.OrdinalIgnoreCase))
            throw new BackupExecutionException("O Client ID termina com .apps.googleusercontent.com. Copie-o do Google Cloud Console.");
        if (secret.Length == 0)
            throw new BackupExecutionException("Informe o Client secret.");

        var project = string.IsNullOrWhiteSpace(fields.ProjectId) ? ProjectFromClientId(clientId) : fields.ProjectId.Trim();
        var document = new JsonObject
        {
            ["installed"] = new JsonObject
            {
                ["client_id"] = clientId,
                ["project_id"] = project,
                ["auth_uri"] = "https://accounts.google.com/o/oauth2/auth",
                ["token_uri"] = "https://oauth2.googleapis.com/token",
                ["auth_provider_x509_cert_url"] = "https://www.googleapis.com/oauth2/v1/certs",
                ["client_secret"] = secret,
                ["redirect_uris"] = new JsonArray("http://localhost")
            }
        };

        var directory = Path.GetDirectoryName(path);
        if (!string.IsNullOrEmpty(directory))
            Directory.CreateDirectory(directory);
        SecureFile.WriteAllText(path, document.ToJsonString(new JsonSerializerOptions { WriteIndented = true }));
    }

    private static string ProjectFromClientId(string clientId)
    {
        var dash = clientId.IndexOf('-', StringComparison.Ordinal);
        return dash > 0 ? clientId[..dash] : "cloudbackup";
    }
}
