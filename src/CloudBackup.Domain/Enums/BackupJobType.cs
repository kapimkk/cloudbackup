namespace CloudBackup.Domain.Enums;

/// <summary>
/// Origem do backup de uma tarefa.
/// </summary>
public enum BackupJobType
{
    /// <summary>Arquivos e pastas locais.</summary>
    FilesAndFolders = 0,

    /// <summary>Banco de dados acessado por um comando de dump.</summary>
    Database = 1
}
