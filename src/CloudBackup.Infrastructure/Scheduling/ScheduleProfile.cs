namespace CloudBackup.Infrastructure.Scheduling;

/// <summary>
/// O que uma tarefa agendada executa e como ela é identificada no sistema.
/// </summary>
public sealed record ScheduleProfile(
    string WindowsTaskName,
    string LaunchArgument,
    string CronMarker,
    string Title,
    string Description)
{
    /// <summary>Backup automático (<c>--run</c>).</summary>
    public static ScheduleProfile Backup { get; } = new(
        @"\CloudBackupPortable\AutoBackup",
        "--run",
        CrontabDocument.Marker,
        "backup",
        "Backup portátil do CloudBackup. Executa --run na pasta do aplicativo.");

    /// <summary>Limpeza automática de logs (<c>--clean-logs</c>).</summary>
    public static ScheduleProfile LogCleanup { get; } = new(
        @"\CloudBackupPortable\LogCleanup",
        "--clean-logs",
        "# CloudBackupPortable_LogCleanupTask",
        "limpeza de logs",
        "Limpeza de logs do CloudBackup. Executa --clean-logs na pasta do aplicativo.");
}
