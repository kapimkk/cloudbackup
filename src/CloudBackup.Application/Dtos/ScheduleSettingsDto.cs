using CloudBackup.Domain.Enums;

namespace CloudBackup.Application.Dtos;

/// <summary>Agendamento transportado para a interface.</summary>
public sealed class ScheduleSettingsDto
{
    /// <summary>Indica se o agendamento está ligado.</summary>
    public bool Enabled { get; set; }

    /// <summary>Frequência escolhida.</summary>
    public ScheduleFrequency Frequency { get; set; } = ScheduleFrequency.Daily;

    /// <summary>Horário local HH:mm.</summary>
    public string TimeOfDay { get; set; } = "02:00";

    /// <summary>Dias da semana quando a frequência é semanal.</summary>
    public List<DayOfWeek> DaysOfWeek { get; set; } = [DayOfWeek.Monday];

    /// <summary>Intervalo em horas quando a frequência é horária.</summary>
    public int IntervalHours { get; set; } = 6;

    /// <summary>Cron de cinco campos quando a frequência é personalizada.</summary>
    public string CustomCronExpression { get; set; } = string.Empty;

    /// <summary>Campo antigo, ainda gravado para não perder o valor de arquivos existentes.</summary>
    public string CronOrTimeExpression { get; set; } = "02:00";
}
