using System.Text;
using CloudBackup.Domain.Abstractions;
using CloudBackup.Infrastructure.Portability;

namespace CloudBackup.Infrastructure.Logging;

/// <summary>
/// Logger de arquivo com exclusão mútua.
/// Cada evento é acrescentado ao arquivo do dia e a logs/backup.log.
/// </summary>
public sealed class FileLoggerService : ILoggerService, IDisposable
{
    private readonly PortablePaths _paths;
    private readonly SemaphoreSlim _gate = new(1, 1);
    private int _disposed;

    /// <summary>Cria o logger para a raiz portátil informada.</summary>
    public FileLoggerService(PortablePaths paths)
    {
        ArgumentNullException.ThrowIfNull(paths);
        _paths = paths;
    }

    /// <inheritdoc />
    public string DailyLogFilePath => _paths.GetDailyLogFilePath(DateTimeOffset.Now);

    /// <inheritdoc />
    public string StableLogFilePath => _paths.StableLogFilePath;

    /// <inheritdoc />
    public Task LogInformationAsync(string message, CancellationToken cancellationToken = default)
    {
        return WriteAsync("INF", message, null, cancellationToken);
    }

    /// <inheritdoc />
    public Task LogWarningAsync(string message, CancellationToken cancellationToken = default)
    {
        return WriteAsync("WRN", message, null, cancellationToken);
    }

    /// <inheritdoc />
    public Task LogErrorAsync(string message, Exception? exception = null, CancellationToken cancellationToken = default)
    {
        return WriteAsync("ERR", message, exception, cancellationToken);
    }

    /// <summary>Libera o semáforo do logger.</summary>
    public void Dispose()
    {
        if (Interlocked.Exchange(ref _disposed, 1) == 1)
            return;

        _gate.Dispose();
    }

    private async Task WriteAsync(string level, string message, Exception? exception, CancellationToken cancellationToken)
    {
        ObjectDisposedException.ThrowIf(_disposed == 1, this);

        var payload = LogEntryFormatter.Format(level, message, exception) + Environment.NewLine;
        var timestamp = DateTimeOffset.Now;
        var bytes = Encoding.UTF8.GetBytes(payload);

        await _gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            Directory.CreateDirectory(_paths.LogsDirectory);
            await AppendAsync(_paths.GetDailyLogFilePath(timestamp), bytes, cancellationToken).ConfigureAwait(false);
            await AppendAsync(_paths.StableLogFilePath, bytes, cancellationToken).ConfigureAwait(false);
        }
        finally
        {
            _gate.Release();
        }
    }

    private static async Task AppendAsync(string path, byte[] bytes, CancellationToken cancellationToken)
    {
        await using var stream = new FileStream(
            path,
            FileMode.Append,
            FileAccess.Write,
            FileShare.Read,
            bufferSize: 4096,
            FileOptions.Asynchronous | FileOptions.WriteThrough);

        await stream.WriteAsync(bytes, cancellationToken).ConfigureAwait(false);
        await stream.FlushAsync(cancellationToken).ConfigureAwait(false);
    }
}
