using CloudBackup.Domain.Enums;

namespace CloudBackup.Domain.Configuration;

/// <summary>
/// Uma tarefa de backup configurável.
/// </summary>
public sealed class BackupJob
{
    /// <summary>Identificador estável usado por <c>--job</c>.</summary>
    public string Id { get; set; } = string.Empty;

    /// <summary>Nome apresentado ao operador.</summary>
    public string Name { get; set; } = string.Empty;

    /// <summary>Quando falso, a execução sem <c>--job</c> ignora a tarefa.</summary>
    public bool IsEnabled { get; set; }

    /// <summary>Arquivos ou banco de dados.</summary>
    public BackupJobType Type { get; set; } = BackupJobType.FilesAndFolders;

    /// <summary>Pastas ou arquivos de origem. Um item por caminho.</summary>
    public List<string> SourcePaths { get; set; } = [];

    /// <summary>Obrigatório quando <see cref="Type"/> é <see cref="BackupJobType.Database"/>.</summary>
    public DatabaseConfig? DatabaseConfig { get; set; }

    /// <summary>
    /// Quando verdadeiro, o dump de banco é embrulhado em ZIP.
    /// Tarefas de arquivos e pastas são sempre compactadas.
    /// </summary>
    public bool CompressToZip { get; set; } = true;

    /// <summary>Quantidade de backups anteriores a manter no Google Drive.</summary>
    public int RetentionCount { get; set; } = 7;

    /// <summary>
    /// Quando verdadeiro, o arquivo em staging permanece depois de um envio confirmado.
    /// O padrão é falso, para a pasta portátil não encher o disco.
    /// </summary>
    public bool KeepLocalCopy { get; set; }

    /// <summary>Coloca senha no ZIP (AES-256) antes do envio. O arquivo sempre vai como ZIP quando ligado.</summary>
    public bool EncryptZip { get; set; }

    /// <summary>Senha do ZIP. No config.json fica cifrada, como as senhas de banco.</summary>
    public string ZipPassword { get; set; } = string.Empty;
}
