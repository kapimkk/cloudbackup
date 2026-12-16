namespace CloudBackup.Application.Dtos;

/// <summary>Documento de configuração transportado para a interface.</summary>
public sealed class AppConfigDto
{
    /// <summary>Versão do esquema.</summary>
    public int SchemaVersion { get; set; } = 1;

    /// <summary>Google Drive.</summary>
    public GoogleDriveSettingsDto GoogleDrive { get; set; } = new();

    /// <summary>Agendamento.</summary>
    public ScheduleSettingsDto Schedule { get; set; } = new();

    /// <summary>Caminhos e PostgreSQL local.</summary>
    public WorkspaceSettingsDto Workspace { get; set; } = new();

    /// <summary>Tarefas.</summary>
    public List<BackupJobDto> BackupJobs { get; set; } = [];

    /// <summary>Avisos ao fim das execuções automáticas.</summary>
    public NotificationSettingsDto Notifications { get; set; } = new();

    /// <summary>Limpeza automática de logs.</summary>
    public LogCleanupSettingsDto LogCleanup { get; set; } = new();
}
