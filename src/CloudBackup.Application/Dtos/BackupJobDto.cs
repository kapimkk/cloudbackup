using CloudBackup.Domain.Enums;

namespace CloudBackup.Application.Dtos;

/// <summary>Tarefa de backup transportada para a interface.</summary>
public sealed class BackupJobDto
{
    /// <summary>Identificador estável.</summary>
    public string Id { get; set; } = string.Empty;

    /// <summary>Nome da tarefa.</summary>
    public string Name { get; set; } = string.Empty;

    /// <summary>Indica se entra na execução sem <c>--job</c>.</summary>
    public bool IsEnabled { get; set; }

    /// <summary>Tipo da origem.</summary>
    public BackupJobType Type { get; set; } = BackupJobType.FilesAndFolders;

    /// <summary>Caminhos de origem.</summary>
    public List<string> SourcePaths { get; set; } = [];

    /// <summary>Configuração de banco, quando o tipo for banco.</summary>
    public DatabaseConfigDto? DatabaseConfig { get; set; }

    /// <summary>Preferência de compactação.</summary>
    public bool CompressToZip { get; set; } = true;

    /// <summary>Quantidade de backups a manter no Drive.</summary>
    public int RetentionCount { get; set; } = 7;

    /// <summary>Mantém o arquivo local depois do envio confirmado.</summary>
    public bool KeepLocalCopy { get; set; }

    /// <summary>Coloca senha no ZIP antes do envio.</summary>
    public bool EncryptZip { get; set; }

    /// <summary>Senha do ZIP.</summary>
    public string ZipPassword { get; set; } = string.Empty;
}
