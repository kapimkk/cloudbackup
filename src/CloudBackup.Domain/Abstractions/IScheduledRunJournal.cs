using CloudBackup.Domain.Scheduling;

namespace CloudBackup.Domain.Abstractions;

/// <summary>
/// Guarda a última execução automática na pasta portátil, para a tela mostrar se o Agendador rodou o backup.
/// </summary>
public interface IScheduledRunJournal
{
    /// <summary>Lê a última execução, ou nulo se nunca houve.</summary>
    Task<ScheduledRunRecord?> ReadAsync(CancellationToken cancellationToken = default);

    /// <summary>Grava o início de uma execução.</summary>
    Task StartAsync(CancellationToken cancellationToken = default);

    /// <summary>Grava o fim da execução iniciada.</summary>
    Task FinishAsync(bool succeeded, string message, CancellationToken cancellationToken = default);
}
