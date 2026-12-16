namespace CloudBackup.Domain.Abstractions;

/// <summary>Resultado da conferência do nome da pasta de envio no Drive.</summary>
/// <param name="Exists">Já existe uma pasta com esse nome dentro da pasta de destino.</param>
/// <param name="FolderId">ID da pasta encontrada (a mais antiga, se houver várias).</param>
/// <param name="CreatedTime">Quando ela foi criada.</param>
/// <param name="SameNameCount">Quantas pastas têm esse nome.</param>
/// <param name="CreatedByCloudBackup">Foi criada pelo CloudBackup.</param>
public sealed record UploadFolderCheck(
    bool Exists,
    string? FolderId,
    DateTimeOffset? CreatedTime,
    int SameNameCount,
    bool CreatedByCloudBackup);

/// <summary>Confere e cria a pasta de envio dentro da pasta de destino configurada.</summary>
public interface IDriveUploadFolderService
{
    /// <summary>Procura, dentro da pasta de destino gravada, uma pasta com esse nome.</summary>
    Task<UploadFolderCheck> CheckUploadFolderAsync(string folderName, CancellationToken cancellationToken = default);

    /// <summary>Cria a pasta de envio e devolve o ID.</summary>
    Task<string> CreateUploadFolderAsync(string folderName, CancellationToken cancellationToken = default);
}
