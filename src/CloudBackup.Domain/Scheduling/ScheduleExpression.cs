using System.Globalization;
using System.Text.RegularExpressions;
using CloudBackup.Domain.Configuration;
using CloudBackup.Domain.Enums;

namespace CloudBackup.Domain.Scheduling;

/// <summary>
/// Traduz <see cref="ScheduleSettings"/> para cron de cinco campos e para um texto curto.
/// </summary>
public static partial class ScheduleExpression
{
    /// <summary>Confere se o texto é um cron de cinco campos, sem metacaracteres de shell.</summary>
    public static bool IsFiveFieldCron(string? expression)
    {
        if (string.IsNullOrWhiteSpace(expression))
            return false;

        var fields = expression.Trim().Split(' ', StringSplitOptions.RemoveEmptyEntries);
        if (fields.Length != 5)
            return false;

        return fields.All(field => FieldPattern().IsMatch(field));
    }

    /// <summary>Monta o cron de cinco campos. Exige uma configuração já válida.</summary>
    public static string ToCron(ScheduleSettings settings)
    {
        ArgumentNullException.ThrowIfNull(settings);
        var errors = settings.Validate();
        if (errors.Count > 0)
            throw new InvalidOperationException(string.Join(' ', errors));

        return settings.Frequency switch
        {
            ScheduleFrequency.Daily => $"{Minute(settings)} {Hour(settings)} * * *",
            ScheduleFrequency.Weekly => $"{Minute(settings)} {Hour(settings)} * * {Days(settings)}",
            ScheduleFrequency.Hourly => $"0 */{settings.IntervalHours.ToString(CultureInfo.InvariantCulture)} * * *",
            ScheduleFrequency.CustomCron => string.Join(
                ' ',
                settings.CustomCronExpression.Trim().Split(' ', StringSplitOptions.RemoveEmptyEntries)),
            _ => throw new InvalidOperationException("A frequência do agendamento é inválida.")
        };
    }

    /// <summary>Texto curto para a interface. Não lança se a configuração ainda está incompleta.</summary>
    public static string Describe(ScheduleSettings settings)
    {
        ArgumentNullException.ThrowIfNull(settings);
        if (settings.Validate().Count > 0)
            return "Agendamento incompleto.";

        return settings.Frequency switch
        {
            ScheduleFrequency.Daily => $"Todos os dias às {settings.TimeOfDay}.",
            ScheduleFrequency.Weekly => $"Às {settings.TimeOfDay}, {JoinDays(settings.DaysOfWeek)}.",
            ScheduleFrequency.Hourly => settings.IntervalHours == 1
                ? "A cada hora."
                : $"A cada {settings.IntervalHours.ToString(CultureInfo.InvariantCulture)} horas.",
            ScheduleFrequency.CustomCron => $"Expressão cron: {settings.CustomCronExpression.Trim()}.",
            _ => "Agendamento incompleto."
        };
    }

    private static string Minute(ScheduleSettings settings) => Clock(settings)[3..];

    private static string Hour(ScheduleSettings settings)
    {
        return int.Parse(Clock(settings)[..2], CultureInfo.InvariantCulture).ToString(CultureInfo.InvariantCulture);
    }

    private static string Clock(ScheduleSettings settings)
    {
        if (!ScheduleSettings.TryNormalizeTime(settings.TimeOfDay, out var time))
            throw new InvalidOperationException("Informe o horário no formato HH:mm, por exemplo 02:00.");

        return time;
    }

    private static string Days(ScheduleSettings settings)
    {
        return string.Join(',', settings.DaysOfWeek.Distinct().OrderBy(day => day).Select(day => ((int)day).ToString(CultureInfo.InvariantCulture)));
    }

    private static string JoinDays(IEnumerable<DayOfWeek> days)
    {
        var names = days.Distinct().OrderBy(day => day).Select(PortugueseDay).ToList();
        if (names.Count == 0)
            return "sem dias";

        if (names.Count == 1)
            return "em " + names[0];

        return "em " + string.Join(", ", names.Take(names.Count - 1)) + " e " + names[^1];
    }

    private static string PortugueseDay(DayOfWeek day) => day switch
    {
        DayOfWeek.Sunday => "domingo",
        DayOfWeek.Monday => "segunda",
        DayOfWeek.Tuesday => "terça",
        DayOfWeek.Wednesday => "quarta",
        DayOfWeek.Thursday => "quinta",
        DayOfWeek.Friday => "sexta",
        DayOfWeek.Saturday => "sábado",
        _ => day.ToString()
    };

    [GeneratedRegex(@"^(\*|\*/[1-9][0-9]?|[0-9]{1,2}(?:-[0-9]{1,2})?(?:,[0-9]{1,2}(?:-[0-9]{1,2})?)*)$", RegexOptions.CultureInvariant, 1000)]
    private static partial Regex FieldPattern();
}
