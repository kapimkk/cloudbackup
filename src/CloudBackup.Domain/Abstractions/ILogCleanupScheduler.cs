namespace CloudBackup.Domain.Abstractions;

/// <summary>
/// Registro da limpeza de logs no agendador do sistema, separado do backup.
/// </summary>
public interface ILogCleanupScheduler : ITaskSchedulerService
{
}
