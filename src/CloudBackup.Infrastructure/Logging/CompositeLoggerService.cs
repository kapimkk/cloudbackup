using CloudBackup.Domain.Abstractions;

namespace CloudBackup.Infrastructure.Logging;

/// <summary>
/// Encaminha cada evento para vários loggers, na ordem informada.
/// </summary>
public sealed class CompositeLoggerService : ILoggerService
{
    private readonly IReadOnlyList<ILoggerService> _loggers;

    /// <summary>Cria o composto. A lista não pode ser vazia.</summary>
    public CompositeLoggerService(params ILoggerService[] loggers)
    {
        ArgumentNullException.ThrowIfNull(loggers);
        if (loggers.Length == 0)
            throw new ArgumentException("Informe ao menos um logger.", nameof(loggers));

        _loggers = loggers;
    }

    /// <inheritdoc />
    public string DailyLogFilePath => FirstPath(logger => logger.DailyLogFilePath);

    /// <inheritdoc />
    public string StableLogFilePath => FirstPath(logger => logger.StableLogFilePath);

    /// <inheritdoc />
    public async Task LogInformationAsync(string message, CancellationToken cancellationToken = default)
    {
        foreach (var logger in _loggers)
            await logger.LogInformationAsync(message, cancellationToken).ConfigureAwait(false);
    }

    /// <inheritdoc />
    public async Task LogWarningAsync(string message, CancellationToken cancellationToken = default)
    {
        foreach (var logger in _loggers)
            await logger.LogWarningAsync(message, cancellationToken).ConfigureAwait(false);
    }

    /// <inheritdoc />
    public async Task LogErrorAsync(string message, Exception? exception = null, CancellationToken cancellationToken = default)
    {
        foreach (var logger in _loggers)
            await logger.LogErrorAsync(message, exception, cancellationToken).ConfigureAwait(false);
    }

    private string FirstPath(Func<ILoggerService, string> selector)
    {
        foreach (var logger in _loggers)
        {
            var path = selector(logger);
            if (!string.IsNullOrWhiteSpace(path))
                return path;
        }

        return string.Empty;
    }
}
