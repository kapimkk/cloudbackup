using CloudBackup.Domain.Abstractions;

namespace CloudBackup.Tests.Support;

internal sealed class RecordingLogger : ILoggerService
{
    public List<string> Information { get; } = [];

    public List<string> Warnings { get; } = [];

    public List<string> Errors { get; } = [];

    public string DailyLogFilePath => "daily.log";

    public string StableLogFilePath => "backup.log";

    public string AllText => string.Join('\n', Information.Concat(Warnings).Concat(Errors));

    public Task LogInformationAsync(string message, CancellationToken cancellationToken = default)
    {
        Information.Add(message);
        return Task.CompletedTask;
    }

    public Task LogWarningAsync(string message, CancellationToken cancellationToken = default)
    {
        Warnings.Add(message);
        return Task.CompletedTask;
    }

    public Task LogErrorAsync(string message, Exception? exception = null, CancellationToken cancellationToken = default)
    {
        Errors.Add(exception is null ? message : message + Environment.NewLine + exception);
        return Task.CompletedTask;
    }
}
