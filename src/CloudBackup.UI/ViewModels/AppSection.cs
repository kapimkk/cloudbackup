namespace CloudBackup.UI.ViewModels;

/// <summary>
/// Seções do painel.
/// </summary>
public enum AppSection
{
    /// <summary>Envio direto ao Drive.</summary>
    Send = 0,

    /// <summary>Caminhos e PostgreSQL local.</summary>
    Settings = 1,

    /// <summary>Tarefas de backup.</summary>
    Jobs = 2,

    /// <summary>Google Drive.</summary>
    GoogleDrive = 3,

    /// <summary>Agendamento do sistema.</summary>
    Schedule = 4,

    /// <summary>Modelos de banco e log.</summary>
    Logs = 5,

    /// <summary>Tela inicial com os passos.</summary>
    Home = 6,

    /// <summary>Baixar backups do Drive.</summary>
    Restore = 7,

    /// <summary>Limpeza de logs.</summary>
    LogCleanup = 8,

    /// <summary>Ajuda passo a passo.</summary>
    Help = 9,

    /// <summary>Atualizar o programa.</summary>
    Update = 10,

    /// <summary>Restaurar um backup num banco PostgreSQL.</summary>
    DbRestore = 11,

    /// <summary>Situação das máquinas que mandam backup para a pasta.</summary>
    Machines = 12
}
