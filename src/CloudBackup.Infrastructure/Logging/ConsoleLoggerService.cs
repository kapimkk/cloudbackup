using CloudBackup.Domain.Abstractions;

namespace CloudBackup.Infrastructure.Logging;

/// <summary>
/// Espelha o log no console. Falhas de console não impedem o log em arquivo,
/// porque este serviço só é chamado depois do arquivo quando os dois estão compostos.
/// </summary>
public sealed class ConsoleLoggerService : ILoggerService
{
    /// <inheritdoc />
    public string DailyLogFilePath => string.Empty;

    /// <inheritdoc />
    public string StableLogFilePath => string.Empty;

    /// <inheritdoc />
    public Task LogInformationAsync(string message, CancellationToken cancellationToken = default)
    {
        Write("INF", message, null, error: false);
        return Task.CompletedTask;
    }

    /// <inheritdoc />
    public Task LogWarningAsync(string message, CancellationToken cancellationToken = default)
    {
        Write("WRN", message, null, error: false);
        return Task.CompletedTask;
    }

    /// <inheritdoc />
    public Task LogErrorAsync(string message, Exception? exception = null, CancellationToken cancellationToken = default)
    {
        Write("ERR", message, exception, error: true);
        return Task.CompletedTask;
    }

    private static void Write(string level, string message, Exception? exception, bool error)
    {
        try
        {
            var line = LogEntryFormatter.Format(level, message, exception);
            if (error)
                Console.Error.WriteLine(line);
            else
                Console.WriteLine(line);
        }
        catch (Exception writeException) when (writeException is IOException or InvalidOperationException)
        {
            // Sem console anexado o arquivo continua sendo a fonte do diagnóstico.
        }
    }
}
