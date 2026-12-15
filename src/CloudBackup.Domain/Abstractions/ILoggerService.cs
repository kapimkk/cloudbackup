namespace CloudBackup.Domain.Abstractions;

/// <summary>
/// Registro de diagnóstico em arquivo, seguro para chamadas concorrentes.
/// Cada linha vai para <c>logs/backup-YYYY-MM-DD.log</c> e também para <c>logs/backup.log</c>,
/// ambos dentro da pasta portátil da aplicação.
/// </summary>
public interface ILoggerService
{
    /// <summary>Arquivo diário <c>logs/backup-YYYY-MM-DD.log</c>.</summary>
    string DailyLogFilePath { get; }

    /// <summary>Arquivo estável <c>logs/backup.log</c>, com as mesmas linhas.</summary>
    string StableLogFilePath { get; }

    /// <summary>Registra um evento informativo.</summary>
    Task LogInformationAsync(string message, CancellationToken cancellationToken = default);

    /// <summary>Registra um aviso que não interrompe a execução.</summary>
    Task LogWarningAsync(string message, CancellationToken cancellationToken = default);

    /// <summary>Registra uma falha. A exceção, quando houver, entra no mesmo evento.</summary>
    Task LogErrorAsync(string message, Exception? exception = null, CancellationToken cancellationToken = default);
}
