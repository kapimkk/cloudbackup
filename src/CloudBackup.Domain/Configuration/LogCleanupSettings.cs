namespace CloudBackup.Domain.Configuration;

/// <summary>
/// Regras de limpeza de logs e o horário em que rodam sozinhas.
/// </summary>
public sealed class LogCleanupSettings
{
    /// <summary>Quando a limpeza automática roda.</summary>
    public ScheduleSettings Schedule { get; set; } = new() { Frequency = Enums.ScheduleFrequency.Daily, TimeOfDay = "03:00", CronOrTimeExpression = "03:00" };

    /// <summary>Pastas e formatos a limpar.</summary>
    public List<LogCleanupRule> Rules { get; set; } = [];

    /// <summary>Ajusta valores nulos.</summary>
    public void Normalize()
    {
        Schedule ??= new ScheduleSettings();
        Schedule.Normalize();
        Rules = Rules?.Where(rule => rule is not null).ToList() ?? [];
        foreach (var rule in Rules)
            rule.Normalize();
    }

    /// <summary>Erros das regras e do horário.</summary>
    public IReadOnlyList<string> Validate()
    {
        var errors = new List<string>();
        errors.AddRange((Schedule ?? new ScheduleSettings()).Validate().Select(error => "Limpeza de logs: " + error));
        var ids = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var rule in Rules ?? [])
        {
            if (!ids.Add(rule.Id))
                errors.Add($"O identificador de regra de limpeza '{rule.Id}' está duplicado.");
            errors.AddRange(rule.Validate());
        }

        return errors;
    }
}
