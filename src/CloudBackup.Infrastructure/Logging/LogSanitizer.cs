using System.Text.RegularExpressions;

namespace CloudBackup.Infrastructure.Logging;

/// <summary>
/// Remove padrões comuns de senha e de token antes de gravar ou imprimir um log.
/// </summary>
public static partial class LogSanitizer
{
    public static string Sanitize(string? message)
    {
        if (string.IsNullOrEmpty(message))
            return string.Empty;

        try
        {
            var cleaned = SecretPattern().Replace(message, "$1=[redigido]");
            cleaned = BearerPattern().Replace(cleaned, "Bearer [redigido]");
            return GoogleTokenPattern().Replace(cleaned, "[token redigido]");
        }
        catch (RegexMatchTimeoutException)
        {
            return "[mensagem omitida por segurança]";
        }
    }

    // senha=..., "client_secret": "...", refresh_token=..., PGPASSWORD=..., MYSQL_PWD=...
    [GeneratedRegex(
        "(?i)\\b(password|passwd|pwd|senha|pgpassword|mysql_pwd|client_secret|refresh_token|access_token|id_token|private_key)\"?\\s*[:=]\\s*\"?[^\\s\",}]+",
        RegexOptions.CultureInvariant,
        matchTimeoutMilliseconds: 1000)]
    private static partial Regex SecretPattern();

    [GeneratedRegex("(?i)\\bBearer\\s+[A-Za-z0-9._~+/=-]+", RegexOptions.CultureInvariant, matchTimeoutMilliseconds: 1000)]
    private static partial Regex BearerPattern();

    // Tokens de acesso (ya29.) e de renovação (1//) do Google, mesmo soltos no texto.
    [GeneratedRegex("\\b(ya29\\.[A-Za-z0-9._-]{10,}|1//[A-Za-z0-9._-]{10,})", RegexOptions.CultureInvariant, matchTimeoutMilliseconds: 1000)]
    private static partial Regex GoogleTokenPattern();
}
