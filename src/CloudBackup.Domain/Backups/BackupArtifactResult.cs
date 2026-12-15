namespace CloudBackup.Domain.Backups;

/// <summary>
/// Resultado de uma tarefa depois da cópia local.
/// Não carrega senha nem linha de comando.
/// </summary>
public sealed record BackupArtifactResult(
    bool Success,
    string JobId,
    string JobName,
    string? FinalFilePath,
    long FileSizeBytes,
    TimeSpan Duration,
    string? ErrorMessage)
{
    /// <summary>Cria um resultado com artefato gravado em staging.</summary>
    public static BackupArtifactResult Ok(
        string jobId,
        string jobName,
        string finalFilePath,
        long fileSizeBytes,
        TimeSpan duration)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(finalFilePath);
        return new BackupArtifactResult(true, jobId, jobName, finalFilePath, fileSizeBytes, duration, null);
    }

    /// <summary>Cria um resultado de falha sem artefato final.</summary>
    public static BackupArtifactResult Fail(string jobId, string jobName, TimeSpan duration, string errorMessage)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(errorMessage);
        return new BackupArtifactResult(false, jobId, jobName, null, 0, duration, errorMessage);
    }
}
