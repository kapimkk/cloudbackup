using System.Text.Json;
using CloudBackup.Domain.Abstractions;
using CloudBackup.Domain.Scheduling;
using CloudBackup.Infrastructure.Portability;

namespace CloudBackup.Infrastructure.Scheduling;

/// <summary>
/// Grava a última execução automática em <c>logs/ultima-execucao-automatica.json</c>.
/// Falhas de leitura ou gravação nunca interrompem o backup.
/// </summary>
public sealed class ScheduledRunJournal(PortablePaths paths) : IScheduledRunJournal
{
    /// <summary>Nome do arquivo dentro de <c>logs/</c>.</summary>
    public const string FileName = "ultima-execucao-automatica.json";

    private static readonly JsonSerializerOptions Options = new(JsonSerializerDefaults.Web) { WriteIndented = true };

    private DateTimeOffset? _started;

    private string FilePath => Path.Combine(paths.LogsDirectory, FileName);

    /// <inheritdoc />
    public async Task<ScheduledRunRecord?> ReadAsync(CancellationToken cancellationToken = default)
    {
        try
        {
            if (!File.Exists(FilePath))
                return null;

            await using var stream = new FileStream(FilePath, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            return await JsonSerializer.DeserializeAsync<ScheduledRunRecord>(stream, Options, cancellationToken).ConfigureAwait(false);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or JsonException or NotSupportedException)
        {
            return null;
        }
    }

    /// <inheritdoc />
    public Task StartAsync(CancellationToken cancellationToken = default)
    {
        _started = DateTimeOffset.Now;
        return WriteAsync(new ScheduledRunRecord(_started.Value, null, null, "Backup em andamento."), cancellationToken);
    }

    /// <inheritdoc />
    public Task FinishAsync(bool succeeded, string message, CancellationToken cancellationToken = default)
    {
        var started = _started ?? DateTimeOffset.Now;
        return WriteAsync(new ScheduledRunRecord(started, DateTimeOffset.Now, succeeded, message ?? string.Empty), cancellationToken);
    }

    private async Task WriteAsync(ScheduledRunRecord record, CancellationToken cancellationToken)
    {
        try
        {
            Directory.CreateDirectory(paths.LogsDirectory);
            var temporary = FilePath + ".tmp";
            await File.WriteAllTextAsync(temporary, JsonSerializer.Serialize(record, Options), cancellationToken).ConfigureAwait(false);
            File.Move(temporary, FilePath, overwrite: true);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            // O registro é só informativo; o backup continua.
        }
    }
}
