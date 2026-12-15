using System.Text.RegularExpressions;

namespace CloudBackup.Infrastructure.Logging;

/// <summary>
/// Remove padrões comuns de senha antes de gravar ou imprimir um log.
/// </summary>
internal static partial class LogSanitizer
{
    public static string Sanitize(string? message)
    {
        if (string.IsNullOrEmpty(message))
            return string.Empty;

        try
        {
            return SecretPattern().Replace(message, "$1=[redigido]");
        }
        catch (RegexMatchTimeoutException)
        {
            return "[mensagem omitida por segurança]";
        }
    }

    [GeneratedRegex(
        "(?i)(password|pwd|senha)\\s*[:=]\\s*\\S+",
        RegexOptions.CultureInvariant,
        matchTimeoutMilliseconds: 1000)]
    private static partial Regex SecretPattern();
}
