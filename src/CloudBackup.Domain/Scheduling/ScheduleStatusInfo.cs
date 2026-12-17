namespace CloudBackup.Domain.Scheduling;

/// <summary>
/// Estado do agendamento registrado no sistema operacional.
/// </summary>
/// <param name="IsEnabledInOs">A tarefa está ligada no sistema (uma tarefa desativada nunca roda).</param>
/// <param name="IsOutdated">A tarefa foi criada por uma versão antiga e precisa ser regravada (ex.: não acorda o computador).</param>
/// <param name="PowerWarning">Aviso sobre a energia do computador que pode impedir o horário, ou vazio.</param>
public sealed record ScheduleStatusInfo(
    bool IsRegisteredInOs,
    string PlatformName,
    string? RegisteredExecutablePath,
    bool PathMismatchWarning,
    string HumanReadableSummary,
    bool IsEnabledInOs = true,
    bool IsOutdated = false,
    string PowerWarning = "")
{
    /// <summary>Nome mostrado quando o sistema é o Windows.</summary>
    public const string WindowsPlatform = "Windows Task Scheduler";

    /// <summary>Nome mostrado quando o sistema é o Linux.</summary>
    public const string LinuxPlatform = "Linux Crontab";

    /// <summary>Nome mostrado quando não há agendador suportado.</summary>
    public const string UnsupportedPlatform = "Unsupported OS";

    /// <summary>Estado vazio de uma plataforma suportada.</summary>
    public static ScheduleStatusInfo NotRegistered(string platformName, string summary)
    {
        return new ScheduleStatusInfo(false, platformName, null, false, summary);
    }

    /// <summary>Estado para macOS e outros sistemas.</summary>
    public static ScheduleStatusInfo Unsupported()
    {
        return new ScheduleStatusInfo(
            false,
            UnsupportedPlatform,
            null,
            false,
            "Este sistema não oferece agendamento automático. Use Windows ou Linux.");
    }
}
