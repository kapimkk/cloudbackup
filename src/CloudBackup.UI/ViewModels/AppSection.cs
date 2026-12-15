namespace CloudBackup.UI.ViewModels;

/// <summary>
/// Seções do painel.
/// </summary>
public enum AppSection
{
    /// <summary>Caminhos e PostgreSQL local.</summary>
    Settings = 0,

    /// <summary>Tarefas de backup.</summary>
    Jobs = 1,

    /// <summary>Google Drive.</summary>
    GoogleDrive = 2,

    /// <summary>Agendamento do sistema.</summary>
    Schedule = 3,

    /// <summary>Modelos de banco e log.</summary>
    Logs = 4
}
