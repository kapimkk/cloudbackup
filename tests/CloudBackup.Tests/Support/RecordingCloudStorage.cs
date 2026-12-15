using CloudBackup.Domain.Abstractions;
using CloudBackup.Domain.Configuration;

namespace CloudBackup.Tests.Support;

internal sealed class RecordingCloudStorage : ICloudStorageService
{
    public List<string> Uploads { get; } = [];

    public int RetentionCalls { get; private set; }

    public Exception? UploadError { get; set; }

    public Exception? RetentionError { get; set; }

    public Task UploadAsync(
        string localFilePath,
        BackupJob job,
        CancellationToken cancellationToken = default,
        IProgress<double>? progress = null)
    {
        ArgumentNullException.ThrowIfNull(job);
        if (UploadError is not null)
            throw UploadError;

        Uploads.Add(localFilePath);
        progress?.Report(1);
        return Task.CompletedTask;
    }

    public Task ApplyRetentionPolicyAsync(BackupJob job, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(job);
        RetentionCalls++;
        if (RetentionError is not null)
            throw RetentionError;

        return Task.CompletedTask;
    }

    public Task<(bool IsValid, string AccountEmail, string ErrorMessage)> TestConnectionAsync(
        CancellationToken cancellationToken = default)
        => Task.FromResult((true, "conta@example.com", string.Empty));

    public Task<(bool Success, string Message)> AuthorizeAccountAsync(CancellationToken cancellationToken = default)
        => Task.FromResult((true, "autorizado"));
}
