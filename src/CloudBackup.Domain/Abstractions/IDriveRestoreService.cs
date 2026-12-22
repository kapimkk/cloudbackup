using CloudBackup.Domain.Monitoring;

namespace CloudBackup.Domain.Abstractions;

/// <summary>Arquivo de backup guardado na pasta do Drive.</summary>
/// <param name="Folder">Caminho da subpasta dentro da pasta de destino ("" quando está na raiz).</param>
public sealed record RemoteBackupFile(string Id, string Name, long? Size, DateTimeOffset? CreatedTime, string? Md5 = null, string Folder = "")
{
    /// <summary>Tarefa que gerou o arquivo ("" em arquivos que não são do CloudBackup).</summary>
    public string JobId { get; init; } = string.Empty;

    /// <summary>Nome da tarefa.</summary>
    public string JobName { get; init; } = string.Empty;

    /// <summary>Computador que enviou.</summary>
    public string Machine { get; init; } = string.Empty;

    /// <summary>Instalação que enviou ("" em versões antigas).</summary>
    public string InstallationId { get; init; } = string.Empty;

    /// <summary>Marca de backup de banco.</summary>
    public const string DatabaseKind = "banco";

    /// <summary>Marca de backup de arquivos.</summary>
    public const string FilesKind = "arquivos";

    /// <summary>Tipo do conteúdo ("" em versões antigas).</summary>
    public string Kind { get; init; } = string.Empty;

    /// <summary>De quantas em quantas horas o agendamento daquela máquina roda (0 = sem agendamento conhecido).</summary>
    public int ExpectedEveryHours { get; init; }
}

/// <summary>
/// Lista e baixa os backups da pasta de destino, para restaurar.
/// </summary>
public interface IDriveRestoreService
{
    /// <summary>Arquivos da pasta de envio (com subpastas) e da raiz do destino, do mais novo para o mais antigo.</summary>
    Task<IReadOnlyList<RemoteBackupFile>> ListBackupsAsync(CancellationToken cancellationToken = default);

    /// <summary>Espaço usado e limite da conta. Nulo quando o Drive não informa.</summary>
    Task<DriveQuota?> GetQuotaAsync(CancellationToken cancellationToken = default) => Task.FromResult<DriveQuota?>(null);

    /// <summary>Existe no Drive ao menos um arquivo enviado por esta tarefa.</summary>
    Task<bool> HasJobBackupAsync(string jobId, CancellationToken cancellationToken = default);

    /// <summary>Baixa o arquivo para o caminho informado. Não sobrescreve um arquivo pela metade.</summary>
    Task DownloadAsync(
        RemoteBackupFile file,
        string destinationPath,
        IProgress<double>? progress = null,
        CancellationToken cancellationToken = default);
}
