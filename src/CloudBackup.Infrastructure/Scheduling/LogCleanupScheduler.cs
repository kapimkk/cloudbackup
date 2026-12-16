using CloudBackup.Domain.Abstractions;
using CloudBackup.Domain.Configuration;
using CloudBackup.Domain.Scheduling;

namespace CloudBackup.Infrastructure.Scheduling;

/// <summary>
/// Agendador da limpeza de logs: a mesma mecânica do backup, com outro nome de tarefa e outro argumento.
/// </summary>
public sealed class LogCleanupScheduler(ITaskSchedulerService inner) : ILogCleanupScheduler
{
    /// <inheritdoc />
    public Task<ScheduleStatusInfo> GetStatusAsync(CancellationToken cancellationToken = default) =>
        inner.GetStatusAsync(cancellationToken);

    /// <inheritdoc />
    public Task RegisterOrUpdateScheduleAsync(ScheduleSettings settings, CancellationToken cancellationToken = default) =>
        inner.RegisterOrUpdateScheduleAsync(settings, cancellationToken);

    /// <inheritdoc />
    public Task UnregisterScheduleAsync(CancellationToken cancellationToken = default) =>
        inner.UnregisterScheduleAsync(cancellationToken);
}
