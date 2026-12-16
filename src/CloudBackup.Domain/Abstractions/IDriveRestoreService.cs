namespace CloudBackup.Domain.Abstractions;

/// <summary>Arquivo de backup guardado na pasta do Drive.</summary>
/// <param name="Folder">Caminho da subpasta dentro da pasta de destino ("" quando está na raiz).</param>
public sealed record RemoteBackupFile(string Id, string Name, long? Size, DateTimeOffset? CreatedTime, string? Md5 = null, string Folder = "");

/// <summary>
/// Lista e baixa os backups da pasta de destino, para restaurar.
/// </summary>
public interface IDriveRestoreService
{
    /// <summary>Arquivos da pasta de envio (com subpastas) e da raiz do destino, do mais novo para o mais antigo.</summary>
    Task<IReadOnlyList<RemoteBackupFile>> ListBackupsAsync(CancellationToken cancellationToken = default);

    /// <summary>Baixa o arquivo para o caminho informado. Não sobrescreve um arquivo pela metade.</summary>
    /// <summary>Existe no Drive ao menos um arquivo enviado por esta tarefa.</summary>
    Task<bool> HasJobBackupAsync(string jobId, CancellationToken cancellationToken = default);

    Task DownloadAsync(
        RemoteBackupFile file,
        string destinationPath,
        IProgress<double>? progress = null,
        CancellationToken cancellationToken = default);
}
