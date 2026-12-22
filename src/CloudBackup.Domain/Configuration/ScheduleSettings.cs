using System.Globalization;
using System.Text.RegularExpressions;
using CloudBackup.Domain.Enums;
using CloudBackup.Domain.Scheduling;

namespace CloudBackup.Domain.Configuration;

/// <summary>
/// Preferência de agendamento gravada no config.json e aplicada no sistema operacional.
/// </summary>
public sealed class ScheduleSettings
{
    private static readonly Regex TimePattern = new(
        @"^([01]?\d|2[0-3]):([0-5]\d)$",
        RegexOptions.CultureInvariant,
        TimeSpan.FromSeconds(1));

    /// <summary>Liga ou desliga a tarefa registrada no sistema.</summary>
    public bool Enabled { get; set; }

    /// <summary>Frequência escolhida pelo operador.</summary>
    public ScheduleFrequency Frequency { get; set; } = ScheduleFrequency.Daily;

    /// <summary>Horário local de 24 horas, no formato HH:mm. Usado em diário e semanal.</summary>
    public string TimeOfDay { get; set; } = "02:00";

    /// <summary>Dias da semana para a frequência semanal.</summary>
    public List<DayOfWeek> DaysOfWeek { get; set; } = [DayOfWeek.Monday];

    /// <summary>Intervalo em horas para a frequência horária. De 1 a 23.</summary>
    public int IntervalHours { get; set; } = 6;

    /// <summary>Expressão cron de cinco campos para a frequência personalizada.</summary>
    public string CustomCronExpression { get; set; } = string.Empty;

    /// <summary>
    /// Campo antigo que guardava horário ou cron no mesmo texto.
    /// Continua no JSON para não perder o valor de arquivos já criados.
    /// </summary>
    public string CronOrTimeExpression { get; set; } = "02:00";

    /// <summary>
    /// Completa campos novos a partir do formato antigo e normaliza o horário.
    /// </summary>
    public void Normalize()
    {
        TimeOfDay ??= string.Empty;
        CustomCronExpression ??= string.Empty;
        CronOrTimeExpression ??= string.Empty;
        DaysOfWeek ??= [];

        if (TryNormalizeTime(CronOrTimeExpression, out var legacyTime)
            && (string.IsNullOrWhiteSpace(TimeOfDay) || (TimeOfDay == "02:00" && legacyTime != "02:00")))
        {
            TimeOfDay = legacyTime;
        }

        if (Frequency == ScheduleFrequency.CustomCron
            && string.IsNullOrWhiteSpace(CustomCronExpression)
            && ScheduleExpression.IsFiveFieldCron(CronOrTimeExpression))
        {
            CustomCronExpression = CronOrTimeExpression.Trim();
        }
        else if (Frequency == ScheduleFrequency.CustomCron
            && string.IsNullOrWhiteSpace(CustomCronExpression)
            && TryNormalizeTime(CronOrTimeExpression, out var legacyCustomTime))
        {
            Frequency = ScheduleFrequency.Daily;
            TimeOfDay = legacyCustomTime;
        }

        if (TryNormalizeTime(TimeOfDay, out var normalizedTime))
            TimeOfDay = normalizedTime;
        else if (string.IsNullOrWhiteSpace(TimeOfDay))
            TimeOfDay = "02:00";

        DaysOfWeek = DaysOfWeek.Distinct().ToList();
        CronOrTimeExpression = Frequency == ScheduleFrequency.CustomCron
            ? CustomCronExpression
            : TimeOfDay;
    }

    /// <summary>Regras do agendamento antes de gravar o JSON ou registrar no sistema.</summary>
    public IReadOnlyList<string> Validate()
    {
        var errors = new List<string>();
        if (!Enum.IsDefined(Frequency))
        {
            errors.Add("A frequência do agendamento é inválida.");
            return errors;
        }

        switch (Frequency)
        {
            case ScheduleFrequency.Daily:
            case ScheduleFrequency.Weekly:
                if (!TryNormalizeTime(TimeOfDay, out _))
                    errors.Add("Informe o horário no formato HH:mm, por exemplo 02:00.");
                if (Frequency == ScheduleFrequency.Weekly && (DaysOfWeek is null || DaysOfWeek.Count == 0))
                    errors.Add("Escolha ao menos um dia da semana.");
                if (DaysOfWeek is not null && DaysOfWeek.Any(day => !Enum.IsDefined(day)))
                    errors.Add("Há um dia da semana inválido no agendamento.");
                break;
            case ScheduleFrequency.Hourly:
                if (IntervalHours is < 1 or > 23)
                    errors.Add("O intervalo horário precisa ficar entre 1 e 23 horas.");
                break;
            case ScheduleFrequency.CustomCron:
                if (!ScheduleExpression.IsFiveFieldCron(CustomCronExpression))
                    errors.Add("A expressão cron personalizada precisa ter cinco campos, sem caracteres de comando.");
                break;
        }

        return errors;
    }

    /// <summary>Maior espera normal entre duas execuções, em horas. Zero sem agendamento ou com cron próprio.</summary>
    public int LongestGapHours()
    {
        if (!Enabled)
            return 0;

        switch (Frequency)
        {
            case ScheduleFrequency.Daily:
                return 24;
            case ScheduleFrequency.Hourly:
                return Math.Clamp(IntervalHours, 1, 24);
            case ScheduleFrequency.Weekly:
                var days = (DaysOfWeek ?? []).Select(day => (int)day).Distinct().Order().ToList();
                if (days.Count == 0)
                    return 0;

                var longest = days[0] + 7 - days[^1];
                for (var index = 1; index < days.Count; index++)
                    longest = Math.Max(longest, days[index] - days[index - 1]);
                return longest * 24;
            default:
                return 0;
        }
    }

    /// <summary>Aceita HH:mm ou H:mm e devolve HH:mm.</summary>
    public static bool TryNormalizeTime(string? value, out string normalized)
    {
        normalized = string.Empty;
        if (string.IsNullOrWhiteSpace(value))
            return false;

        var match = TimePattern.Match(value.Trim());
        if (!match.Success)
            return false;

        var hour = int.Parse(match.Groups[1].Value, CultureInfo.InvariantCulture);
        var minute = int.Parse(match.Groups[2].Value, CultureInfo.InvariantCulture);
        normalized = hour.ToString("00", CultureInfo.InvariantCulture) + ":" + minute.ToString("00", CultureInfo.InvariantCulture);
        return true;
    }
}
