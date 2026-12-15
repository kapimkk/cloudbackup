namespace CloudBackup.Domain.Enums;

/// <summary>
/// Frequência do agendamento automático.
/// </summary>
public enum ScheduleFrequency
{
    /// <summary>Uma vez por dia, no horário indicado.</summary>
    Daily = 0,

    /// <summary>Nos dias da semana indicados, no horário indicado.</summary>
    Weekly = 1,

    /// <summary>A cada N horas.</summary>
    Hourly = 2,

    /// <summary>Expressão cron de cinco campos, informada pelo operador.</summary>
    CustomCron = 3
}
