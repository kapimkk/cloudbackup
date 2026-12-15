using System.Globalization;
using System.Text;

namespace CloudBackup.Infrastructure.Logging;

/// <summary>
/// Formata uma linha de log com data local e fuso.
/// </summary>
internal static class LogEntryFormatter
{
    public static string Format(string level, string message, Exception? exception)
    {
        var builder = new StringBuilder();
        builder.Append(DateTimeOffset.Now.ToString("yyyy-MM-dd'T'HH:mm:ss.fffzzz", CultureInfo.InvariantCulture));
        builder.Append(" [");
        builder.Append(level);
        builder.Append("] ");
        builder.Append(Collapse(LogSanitizer.Sanitize(message)));

        if (exception is not null)
        {
            builder.AppendLine();
            builder.Append(LogSanitizer.Sanitize(exception.ToString()));
        }

        return builder.ToString();
    }

    private static string Collapse(string message)
    {
        return message.Replace("\r", " ", StringComparison.Ordinal)
            .Replace("\n", " ", StringComparison.Ordinal);
    }
}
