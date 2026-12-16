using CloudBackup.Domain.Abstractions;
using CloudBackup.Infrastructure.Portability;

namespace CloudBackup.Infrastructure.Scheduling;

/// <summary>
/// Escolhe schtasks, crontab ou o aviso de sistema sem suporte.
/// </summary>
public static class TaskSchedulerServiceFactory
{
    /// <summary>Cria o serviço do sistema em que o processo está rodando.</summary>
    public static ITaskSchedulerService Create(IProcessRunner processRunner, PortablePaths paths, ILoggerService logger, ScheduleProfile? profile = null)
    {
        ArgumentNullException.ThrowIfNull(processRunner);
        ArgumentNullException.ThrowIfNull(paths);
        ArgumentNullException.ThrowIfNull(logger);

        if (OperatingSystem.IsWindows())
            return new WindowsTaskSchedulerService(processRunner, paths, logger, profile);

        if (OperatingSystem.IsLinux())
            return new LinuxCrontabService(processRunner, paths, logger, profile);

        return new UnsupportedTaskSchedulerService();
    }
}
