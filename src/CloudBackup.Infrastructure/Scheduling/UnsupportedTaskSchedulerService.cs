using CloudBackup.Domain.Abstractions;
using CloudBackup.Domain.Configuration;
using CloudBackup.Domain.Exceptions;
using CloudBackup.Domain.Scheduling;

namespace CloudBackup.Infrastructure.Scheduling;

/// <summary>
/// Resposta segura em sistemas sem schtasks nem crontab, como o macOS.
/// </summary>
public sealed class UnsupportedTaskSchedulerService : ITaskSchedulerService
{
    /// <inheritdoc />
    public Task<ScheduleStatusInfo> GetStatusAsync(CancellationToken cancellationToken = default)
    {
        return Task.FromResult(ScheduleStatusInfo.Unsupported());
    }

    /// <inheritdoc />
    public Task RegisterOrUpdateScheduleAsync(ScheduleSettings settings, CancellationToken cancellationToken = default)
    {
        throw new BackupExecutionException(
            "Este sistema operacional não tem agendador suportado. O CloudBackup registra tarefas no Windows e no Linux.");
    }

    /// <inheritdoc />
    public Task UnregisterScheduleAsync(CancellationToken cancellationToken = default)
    {
        throw new BackupExecutionException(
            "Este sistema operacional não tem agendador suportado. Não há tarefa do CloudBackup para remover.");
    }
}
