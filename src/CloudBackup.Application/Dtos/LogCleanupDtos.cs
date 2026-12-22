namespace CloudBackup.Application.Dtos;

/// <summary>Avisos ao fim das execuções automáticas.</summary>
public sealed class NotificationSettingsDto
{
    /// <summary>Avisa quando algo falha.</summary>
    public bool NotifyOnFailure { get; set; } = true;

    /// <summary>Avisa também no sucesso.</summary>
    public bool NotifyOnSuccess { get; set; }

    /// <summary>Avisa quando uma máquina da pasta para de mandar backup.</summary>
    public bool NotifyOnLateMachine { get; set; } = true;

    /// <summary>Dias sem backup para avisar (0 desliga).</summary>
    public int LateAfterDays { get; set; } = 2;

    /// <summary>Máquinas sem aviso.</summary>
    public List<string> IgnoredMachines { get; set; } = [];
}

/// <summary>Regras e horário da limpeza de logs.</summary>
public sealed class LogCleanupSettingsDto
{
    /// <summary>Horário da limpeza automática.</summary>
    public ScheduleSettingsDto Schedule { get; set; } = new() { TimeOfDay = "03:00", CronOrTimeExpression = "03:00" };

    /// <summary>Regras de limpeza.</summary>
    public List<LogCleanupRuleDto> Rules { get; set; } = [];
}

/// <summary>Uma pasta e os formatos a limpar.</summary>
public sealed class LogCleanupRuleDto
{
    /// <summary>Identificador.</summary>
    public string Id { get; set; } = Guid.NewGuid().ToString();

    /// <summary>Nome.</summary>
    public string Name { get; set; } = string.Empty;

    /// <summary>Ligada.</summary>
    public bool IsEnabled { get; set; } = true;

    /// <summary>Pasta.</summary>
    public string FolderPath { get; set; } = string.Empty;

    /// <summary>Formatos.</summary>
    public List<string> Extensions { get; set; } = [".log"];

    /// <summary>Idade mínima em dias.</summary>
    public int OlderThanDays { get; set; } = 30;

    /// <summary>Inclui subpastas.</summary>
    public bool IncludeSubfolders { get; set; } = true;

    /// <summary>Remove subpastas vazias.</summary>
    public bool DeleteEmptyFolders { get; set; }
}
