using CloudBackup.Domain.Configuration;

namespace CloudBackup.Domain.Abstractions;

/// <summary>
/// Envia artefatos ao Google Drive e aplica a retenção da tarefa.
/// </summary>
public interface ICloudStorageService
{
    /// <summary>
    /// Envia o artefato local já fechado.
    /// <paramref name="progress"/> vai de 0 a 1 quando informado.
    /// </summary>
    Task UploadAsync(
        string localFilePath,
        BackupJob job,
        CancellationToken cancellationToken = default,
        IProgress<double>? progress = null);

    /// <summary>
    /// Apaga no Drive os backups da tarefa que passaram de <see cref="BackupJob.RetentionCount"/>.
    /// </summary>
    Task ApplyRetentionPolicyAsync(BackupJob job, CancellationToken cancellationToken = default);

    /// <summary>
    /// Confere as credenciais gravadas e o acesso de escrita à pasta de destino.
    /// </summary>
    Task<(bool IsValid, string AccountEmail, string ErrorMessage)> TestConnectionAsync(
        CancellationToken cancellationToken = default);

    /// <summary>
    /// Autoriza a conta configurada. No OAuth da interface, pode abrir o navegador.
    /// </summary>
    Task<(bool Success, string Message)> AuthorizeAccountAsync(CancellationToken cancellationToken = default);

    /// <summary>
    /// Esquece a conta Google autorizada neste computador (apaga o token OAuth da pasta tokens),
    /// para a próxima autorização perguntar qual conta usar.
    /// </summary>
    Task<(bool Success, string Message)> SignOutAsync(CancellationToken cancellationToken = default) =>
        Task.FromResult((false, "Este destino não tem conta para desconectar."));
}
