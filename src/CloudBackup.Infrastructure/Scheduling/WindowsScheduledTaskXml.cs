using System.Globalization;
using System.Xml.Linq;
using CloudBackup.Domain.Configuration;
using CloudBackup.Domain.Enums;
using CloudBackup.Domain.Exceptions;
using CloudBackup.Domain.Scheduling;

namespace CloudBackup.Infrastructure.Scheduling;

/// <summary>
/// XML do Agendador de Tarefas do Windows, com pasta de trabalho e execução atrasada.
/// </summary>
public static class WindowsScheduledTaskXml
{
    private static readonly XNamespace Namespace = "http://schemas.microsoft.com/windows/2004/02/mit/task";

    /// <summary>Gera o documento importado por <c>schtasks /Create /XML</c>.</summary>
    public static XDocument Create(ScheduleSettings settings, PortableLaunchCommand launch, string userId, string? description = null, bool highestPrivileges = false)
    {
        ArgumentNullException.ThrowIfNull(settings);
        ArgumentNullException.ThrowIfNull(launch);
        if (string.IsNullOrWhiteSpace(userId))
            throw new BackupExecutionException("Não foi possível identificar o usuário atual para o agendamento.");

        var task = new XElement(Namespace + "Task",
            new XAttribute("version", "1.2"),
            new XElement(Namespace + "RegistrationInfo",
                new XElement(Namespace + "Description", description ?? "Backup portátil do CloudBackup. Executa --run na pasta do aplicativo.")),
            new XElement(Namespace + "Principals",
                new XElement(Namespace + "Principal",
                    new XAttribute("id", "Author"),
                    new XElement(Namespace + "UserId", userId),
                    new XElement(Namespace + "LogonType", "InteractiveToken"),
                    new XElement(Namespace + "RunLevel", highestPrivileges ? "HighestAvailable" : "LeastPrivilege"))),
            new XElement(Namespace + "Settings",
                new XElement(Namespace + "Enabled", settings.Enabled),
                new XElement(Namespace + "Hidden", true),
                new XElement(Namespace + "StartWhenAvailable", true),
                new XElement(Namespace + "WakeToRun", true),
                new XElement(Namespace + "MultipleInstancesPolicy", "IgnoreNew"),
                new XElement(Namespace + "DisallowStartIfOnBatteries", false),
                new XElement(Namespace + "StopIfGoingOnBatteries", false),
                new XElement(Namespace + "AllowHardTerminate", true),
                new XElement(Namespace + "ExecutionTimeLimit", "PT12H")),
            new XElement(Namespace + "Triggers", CreateTrigger(settings)),
            new XElement(Namespace + "Actions",
                new XAttribute("Context", "Author"),
                new XElement(Namespace + "Exec",
                    new XElement(Namespace + "Command", launch.FileName),
                    new XElement(Namespace + "Arguments", launch.WindowsArguments()),
                    new XElement(Namespace + "WorkingDirectory", launch.WorkingDirectory))));

        return new XDocument(new XDeclaration("1.0", "UTF-16", null), task);
    }

    /// <summary>Executável e argumentos lidos de um XML exportado pelo schtasks.</summary>
    public readonly record struct ScheduledCommand(string? FileName, string? Arguments);

    /// <summary>Estado da tarefa lido de um XML exportado pelo schtasks.</summary>
    /// <param name="Enabled">A tarefa está ligada (ausente no XML = ligada, que é o padrão do Windows).</param>
    /// <param name="WakesComputer">A tarefa acorda o computador (<c>WakeToRun</c>), gravado desde a versão 1.4.3.</param>
    public readonly record struct ScheduledState(bool Enabled, bool WakesComputer);

    /// <summary>Lê se a tarefa está ligada e se acorda o computador.</summary>
    public static ScheduledState ReadState(string xml)
    {
        if (string.IsNullOrWhiteSpace(xml))
            return new ScheduledState(true, false);

        var start = xml.IndexOf('<');
        if (start < 0)
            return new ScheduledState(true, false);

        var document = XDocument.Parse(xml[start..].TrimStart('\uFEFF'));
        var settings = document.Descendants().FirstOrDefault(element => element.Name.LocalName == "Settings");
        var enabled = settings?.Elements().FirstOrDefault(element => element.Name.LocalName == "Enabled")?.Value?.Trim();
        var wake = settings?.Elements().FirstOrDefault(element => element.Name.LocalName == "WakeToRun")?.Value?.Trim();
        return new ScheduledState(
            !string.Equals(enabled, "false", StringComparison.OrdinalIgnoreCase),
            string.Equals(wake, "true", StringComparison.OrdinalIgnoreCase));
    }

    /// <summary>Lê o bloco Exec de um XML exportado pelo schtasks.</summary>
    public static ScheduledCommand ReadExecution(string xml)
    {
        if (string.IsNullOrWhiteSpace(xml))
            return new ScheduledCommand(null, null);

        var start = xml.IndexOf('<');
        if (start < 0)
            return new ScheduledCommand(null, null);

        var document = XDocument.Parse(xml[start..].TrimStart('\uFEFF'));
        var command = document.Descendants().FirstOrDefault(element => element.Name.LocalName == "Command")?.Value?.Trim();
        var arguments = document.Descendants().FirstOrDefault(element => element.Name.LocalName == "Arguments")?.Value?.Trim();
        return new ScheduledCommand(
            string.IsNullOrWhiteSpace(command) ? null : command,
            string.IsNullOrWhiteSpace(arguments) ? null : arguments);
    }

    private static XElement CreateTrigger(ScheduleSettings settings)
    {
        return settings.Frequency switch
        {
            ScheduleFrequency.Daily => DailyOrWeekly(settings, weekly: false),
            ScheduleFrequency.Weekly => DailyOrWeekly(settings, weekly: true),
            ScheduleFrequency.Hourly => Hourly(settings.IntervalHours),
            ScheduleFrequency.CustomCron => FromCron(settings.CustomCronExpression),
            _ => throw new BackupExecutionException("A frequência do agendamento não pode ser registrada no Windows.")
        };
    }

    private static XElement DailyOrWeekly(ScheduleSettings settings, bool weekly)
    {
        var trigger = new XElement(Namespace + "CalendarTrigger",
            new XElement(Namespace + "StartBoundary", StartOfToday(settings.TimeOfDay)),
            new XElement(Namespace + "Enabled", true));

        if (!weekly)
        {
            trigger.Add(new XElement(Namespace + "ScheduleByDay",
                new XElement(Namespace + "DaysInterval", 1)));
            return trigger;
        }

        var days = new XElement(Namespace + "DaysOfWeek");
        foreach (var day in settings.DaysOfWeek.Distinct().OrderBy(day => day))
            days.Add(new XElement(Namespace + day.ToString()));

        trigger.Add(new XElement(Namespace + "ScheduleByWeek",
            days,
            new XElement(Namespace + "WeeksInterval", 1)));
        return trigger;
    }

    private static XElement Hourly(int intervalHours)
    {
        return new XElement(Namespace + "CalendarTrigger",
            new XElement(Namespace + "StartBoundary", DateTime.Today.ToString("yyyy-MM-dd'T'00:00:00", CultureInfo.InvariantCulture)),
            new XElement(Namespace + "Enabled", true),
            new XElement(Namespace + "ScheduleByDay",
                new XElement(Namespace + "DaysInterval", 1)),
            new XElement(Namespace + "Repetition",
                new XElement(Namespace + "Interval", "PT" + intervalHours.ToString(CultureInfo.InvariantCulture) + "H"),
                new XElement(Namespace + "Duration", "P1D"),
                new XElement(Namespace + "StopAtDurationEnd", false)));
    }

    private static XElement FromCron(string expression)
    {
        var fields = expression.Trim().Split(' ', StringSplitOptions.RemoveEmptyEntries);
        if (fields.Length == 5 && fields[2] == "*" && fields[3] == "*" && fields[4] == "*" && IsNumber(fields[0]) && IsNumber(fields[1]))
        {
            return DailyOrWeekly(new ScheduleSettings
            {
                TimeOfDay = int.Parse(fields[1], CultureInfo.InvariantCulture).ToString("00", CultureInfo.InvariantCulture)
                    + ":"
                    + int.Parse(fields[0], CultureInfo.InvariantCulture).ToString("00", CultureInfo.InvariantCulture),
                DaysOfWeek = []
            }, weekly: false);
        }

        if (fields.Length == 5 && fields[2] == "*" && fields[3] == "*" && fields[0] == "0" && fields[1].StartsWith("*/", StringComparison.Ordinal)
            && int.TryParse(fields[1][2..], NumberStyles.None, CultureInfo.InvariantCulture, out var hours)
            && hours is >= 1 and <= 23)
        {
            return Hourly(hours);
        }

        if (fields.Length == 5 && fields[2] == "*" && fields[3] == "*" && IsNumber(fields[0]) && IsNumber(fields[1]) && IsDayList(fields[4]))
        {
            var days = fields[4].Split(',', StringSplitOptions.RemoveEmptyEntries)
                .Select(value => (DayOfWeek)int.Parse(value, CultureInfo.InvariantCulture))
                .ToList();
            return DailyOrWeekly(new ScheduleSettings
            {
                TimeOfDay = int.Parse(fields[1], CultureInfo.InvariantCulture).ToString("00", CultureInfo.InvariantCulture)
                    + ":"
                    + int.Parse(fields[0], CultureInfo.InvariantCulture).ToString("00", CultureInfo.InvariantCulture),
                DaysOfWeek = days
            }, weekly: true);
        }

        throw new BackupExecutionException(
            "O Windows não mapeia essa expressão cron. Use diário, semanal, horário, ou uma expressão simples como '0 2 * * *', '0 2 * * 1,5' ou '0 */6 * * *'.");
    }

    private static string StartOfToday(string timeOfDay)
    {
        return DateTime.Today.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture) + "T" + timeOfDay + ":00";
    }

    private static bool IsNumber(string field) => int.TryParse(field, NumberStyles.None, CultureInfo.InvariantCulture, out _);

    private static bool IsDayList(string field)
    {
        var parts = field.Split(',', StringSplitOptions.RemoveEmptyEntries);
        return parts.Length > 0 && parts.All(part => int.TryParse(part, NumberStyles.None, CultureInfo.InvariantCulture, out var day) && day is >= 0 and <= 6);
    }
}
