using System.Text.Json;
using CloudBackup.Domain.Abstractions;
using CloudBackup.Domain.Monitoring;
using CloudBackup.Infrastructure.Portability;

namespace CloudBackup.Infrastructure.Monitoring;

/// <summary>Histórico em <c>logs/historico-backups.json</c>, com as execuções mais recentes.</summary>
public sealed class BackupHistoryStore(PortablePaths paths) : IBackupHistoryStore
{
    /// <summary>Nome do arquivo dentro de <c>logs/</c>.</summary>
    public const string FileName = "historico-backups.json";

    /// <summary>Quantidade de execuções guardadas.</summary>
    public const int MaxEntries = 500;

    private static readonly JsonSerializerOptions Options = new(JsonSerializerDefaults.Web) { WriteIndented = true };

    private string FilePath => Path.Combine(paths.LogsDirectory, FileName);

    /// <inheritdoc />
    public async Task AppendAsync(BackupHistoryEntry entry, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(entry);
        try
        {
            Directory.CreateDirectory(paths.LogsDirectory);
            await using var stream = await OpenExclusiveAsync(cancellationToken).ConfigureAwait(false);
            var entries = await ParseAsync(stream, cancellationToken).ConfigureAwait(false);
            entries.Insert(0, entry);
            if (entries.Count > MaxEntries)
                entries.RemoveRange(MaxEntries, entries.Count - MaxEntries);

            stream.SetLength(0);
            await JsonSerializer.SerializeAsync(stream, entries, Options, cancellationToken).ConfigureAwait(false);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            // O histórico é só informativo; o backup continua.
        }
    }

    /// <inheritdoc />
    public async Task<IReadOnlyList<BackupHistoryEntry>> ReadAsync(CancellationToken cancellationToken = default)
    {
        try
        {
            if (!File.Exists(FilePath))
                return [];

            await using var stream = new FileStream(FilePath, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            return await ParseAsync(stream, cancellationToken).ConfigureAwait(false);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            return [];
        }
    }

    /// <summary>A janela e o backup agendado podem gravar ao mesmo tempo: um espera o outro.</summary>
    private async Task<FileStream> OpenExclusiveAsync(CancellationToken cancellationToken)
    {
        for (var attempt = 1; ; attempt++)
        {
            try
            {
                return new FileStream(FilePath, FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None);
            }
            catch (IOException) when (attempt < 20)
            {
                await Task.Delay(50, cancellationToken).ConfigureAwait(false);
            }
        }
    }

    private static async Task<List<BackupHistoryEntry>> ParseAsync(Stream stream, CancellationToken cancellationToken)
    {
        if (stream.Length == 0)
            return [];

        try
        {
            return await JsonSerializer.DeserializeAsync<List<BackupHistoryEntry>>(stream, Options, cancellationToken).ConfigureAwait(false) ?? [];
        }
        catch (JsonException)
        {
            return [];
        }
    }
}
