using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using CloudBackup.Domain.Abstractions;
using CloudBackup.Domain.Backups;
using CloudBackup.Domain.Configuration;
using CloudBackup.Domain.Dispatch;
using CloudBackup.Domain.Enums;
using CloudBackup.Domain.Exceptions;
using CloudBackup.Infrastructure.Backup;
using CloudBackup.Infrastructure.Database;
using CloudBackup.Infrastructure.Portability;
using CloudBackup.Infrastructure.Serialization;

namespace CloudBackup.Infrastructure.Dispatch;

/// <summary>
/// Cria a pasta backup na raiz, guarda o que falta enviar e o que já foi para o Drive.
/// </summary>
public sealed class DriveDeskService(
    PortablePaths paths,
    IConfigService configService,
    ICompressionService compression,
    ICloudStorageService cloud,
    IDatabaseDiscoveryService discovery,
    IEnumerable<IBackupStrategy> strategies,
    IBackupWorkspace workspace,
    ILoggerService logger,
    IDriveRestoreService? remote = null,
    IArchiveProtector? protector = null) : IDriveDeskService
{
    /// <inheritdoc />
    public async Task<DriveDeskBoard> LoadBoardAsync(CancellationToken cancellationToken = default)
    {
        EnsureFolders();
        var ledger = await ReadLedgerAsync(cancellationToken).ConfigureAwait(false);
        var pending = new List<DriveDeskEntry>();
        var updated = new List<DriveDeskEntry>();
        foreach (var item in ledger.Items)
        {
            var when = item.UploadedAt?.ToLocalTime().ToString("dd/MM/yyyy HH:mm", CultureInfo.CurrentCulture) ?? "ainda não enviado";
            var entry = new DriveDeskEntry(item.Name, item.Kind + " · " + when + " · " + item.Detail);
            if (item.Uploaded)
                updated.Add(entry);
            else
                pending.Add(entry);
        }

        foreach (var file in Directory.EnumerateFiles(paths.PendingDirectory))
        {
            var name = Path.GetFileName(file);
            if (ledger.Items.Any(item => string.Equals(item.LocalFile, file, StringComparison.OrdinalIgnoreCase)))
                continue;

            pending.Add(new DriveDeskEntry(name, "Arquivo na pasta backup/pendentes"));
        }

        return new DriveDeskBoard(pending, updated);
    }

    /// <inheritdoc />
    public async Task<DriveDeskResult> SendPathsAsync(IReadOnlyList<string> pathsToSend, string? zipPassword = null, CancellationToken cancellationToken = default)
    {
        var pathsReady = pathsToSend
            .Where(path => !string.IsNullOrWhiteSpace(path))
            .Select(path => Path.GetFullPath(path.Trim()))
            .Distinct(OperatingSystem.IsWindows() ? StringComparer.OrdinalIgnoreCase : StringComparer.Ordinal)
            .ToList();
        if (pathsReady.Count == 0)
            throw new BackupExecutionException("Escolha ao menos uma pasta ou um arquivo.");

        foreach (var path in pathsReady)
        {
            if (!File.Exists(path) && !Directory.Exists(path))
                throw new BackupExecutionException("Não encontrei: " + path);
        }

        CheckZipPassword(zipPassword);
        EnsureFolders();
        var fingerprint = Fingerprint(pathsReady) + (string.IsNullOrEmpty(zipPassword) ? string.Empty : "senha\n");
        var key = "paths-" + ShortHash(string.Join("\n", pathsReady));
        var ledger = await ReadLedgerAsync(cancellationToken).ConfigureAwait(false);
        var current = ledger.Items.FirstOrDefault(item => item.Key == key);
        if (current is { Uploaded: true } && current.Fingerprint == fingerprint
            && await StillOnDriveAsync(key, cancellationToken).ConfigureAwait(false))
        {
            return new DriveDeskResult(false, "Esta seleção já está atualizada no Drive (conferido agora).");
        }

        var name = pathsReady.Count == 1 ? Path.GetFileName(pathsReady[0].TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar)) : "Selecao";
        if (string.IsNullOrWhiteSpace(name))
            name = "Selecao";

        var zip = Path.Combine(paths.PendingDirectory, ArtifactNames.Create(name, DateTimeOffset.Now, ".zip"));
        await compression.CompressAsync(pathsReady, zip, progress: null, cancellationToken).ConfigureAwait(false);
        zip = await ProtectAsync(zip, zipPassword, cancellationToken).ConfigureAwait(false);
        var job = DeskJob(key, name, BackupJobType.FilesAndFolders);
        await UploadAndStoreAsync(ledger, key, name, "Arquivo ou pasta", string.Join("; ", pathsReady), fingerprint, zip, job, cancellationToken)
            .ConfigureAwait(false);
        return new DriveDeskResult(true, "Enviado para o Drive: " + name + ".");
    }

    /// <summary>
    /// Confere no Drive se a cópia registrada ainda existe. Se foi apagada lá, envia de novo.
    /// Sem como conferir, considera que não existe: é melhor enviar duas vezes que nenhuma.
    /// </summary>
    private async Task<bool> StillOnDriveAsync(string key, CancellationToken cancellationToken)
    {
        if (remote is null)
            return false;

        try
        {
            var exists = await remote.HasJobBackupAsync(key, cancellationToken).ConfigureAwait(false);
            if (!exists)
            {
                await logger.LogWarningAsync("A cópia registrada desta seleção não está mais no Drive. Enviando de novo.", cancellationToken)
                    .ConfigureAwait(false);
            }

            return exists;
        }
        catch (Exception exception) when (exception is not OperationCanceledException)
        {
            return false;
        }
    }

    /// <inheritdoc />
    public async Task<DriveDeskResult> SendLocalPostgresAsync(string? zipPassword = null, CancellationToken cancellationToken = default)
    {
        CheckZipPassword(zipPassword);
        var config = await configService.LoadAsync(cancellationToken).ConfigureAwait(false);
        config.Workspace.Normalize();
        var database = new DatabaseConfig
        {
            EngineKey = "postgres",
            Host = config.Workspace.PostgresHost,
            Port = config.Workspace.PostgresPort,
            Username = config.Workspace.PostgresUsername,
            Password = config.Workspace.PostgresPassword,
            BackupAllDatabases = true
        };
        var names = await discovery.FetchAvailableDatabasesAsync(database, cancellationToken).ConfigureAwait(false);
        if (names.Count == 0)
            throw new BackupExecutionException("O PostgreSQL local não devolveu bancos de usuário. Confira host, porta, usuário e senha.");

        var fingerprint = config.Workspace.PostgresHost + "|" + config.Workspace.PostgresPort.ToString(CultureInfo.InvariantCulture)
            + "|" + string.Join(",", names) + "|" + DateTimeOffset.UtcNow.ToString("yyyyMMddHHmmss", CultureInfo.InvariantCulture);
        const string key = "postgres-local";
        EnsureFolders();
        var ledger = await ReadLedgerAsync(cancellationToken).ConfigureAwait(false);
        var strategy = strategies.OfType<DatabaseBackupStrategy>().FirstOrDefault()
            ?? throw new BackupExecutionException("O gerador de dump do PostgreSQL não está disponível.");
        var job = DeskJob(key, "PostgreSQL local", BackupJobType.Database);
        job.CompressToZip = true;
        job.DatabaseConfig = database;
        var work = workspace.CreateJobWorkingDirectory(key);
        try
        {
            var prepared = await strategy.PrepareSourceArtifactAsync(job, work, cancellationToken).ConfigureAwait(false);
            // A senha entra ainda na pasta de trabalho: em backup/pendentes só aparece o ZIP já protegido.
            var ready = await ProtectAsync(prepared.Path, zipPassword, cancellationToken).ConfigureAwait(false);
            var destination = Path.Combine(paths.PendingDirectory, Path.GetFileName(ready));
            if (File.Exists(destination))
                File.Delete(destination);
            File.Move(ready, destination);
            await UploadAndStoreAsync(ledger, key, "PostgreSQL local", "PostgreSQL", string.Join(", ", names), fingerprint, destination, job, cancellationToken)
                .ConfigureAwait(false);
            var message = string.IsNullOrWhiteSpace(prepared.Warning)
                ? "Dump do PostgreSQL enviado para o Drive (" + names.Count.ToString(CultureInfo.InvariantCulture) + " banco(s))."
                : "Dump do PostgreSQL enviado para o Drive. " + prepared.Warning;
            return new DriveDeskResult(true, message);
        }
        finally
        {
            await workspace.DeleteWorkingDirectoryAsync(work, CancellationToken.None).ConfigureAwait(false);
        }
    }

    /// <inheritdoc />
    public async Task<DriveDeskResult> SendPendingAsync(CancellationToken cancellationToken = default)
    {
        EnsureFolders();
        var ledger = await ReadLedgerAsync(cancellationToken).ConfigureAwait(false);
        var files = Directory.EnumerateFiles(paths.PendingDirectory).OrderBy(path => path, StringComparer.OrdinalIgnoreCase).ToList();
        if (files.Count == 0)
            return new DriveDeskResult(false, "Não há arquivo pendente em backup/pendentes.");

        var sent = 0;
        foreach (var file in files)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var entry = ledger.Items.FirstOrDefault(item => SameFile(item.LocalFile, file));
            var key = string.IsNullOrWhiteSpace(entry?.Key) ? "arquivo-" + ShortHash(file) : entry!.Key;
            var name = string.IsNullOrWhiteSpace(entry?.Name) ? Path.GetFileNameWithoutExtension(file) : entry!.Name;
            var kind = string.IsNullOrWhiteSpace(entry?.Kind) ? "Pendente" : entry!.Kind;
            var detail = string.IsNullOrWhiteSpace(entry?.Detail) ? file : entry!.Detail;
            var fingerprint = string.IsNullOrWhiteSpace(entry?.Fingerprint) ? file : entry!.Fingerprint;
            var job = DeskJob(key, name, kind == "PostgreSQL" ? BackupJobType.Database : BackupJobType.FilesAndFolders);
            await UploadAndStoreAsync(ledger, key, name, kind, detail, fingerprint, file, job, cancellationToken).ConfigureAwait(false);
            sent++;
        }

        return new DriveDeskResult(true, sent.ToString(CultureInfo.InvariantCulture) + " arquivo(s) pendente(s) enviado(s) para o Drive.");
    }

    private async Task UploadAndStoreAsync(
        TransferLedger ledger,
        string key,
        string name,
        string kind,
        string detail,
        string fingerprint,
        string localFile,
        BackupJob job,
        CancellationToken cancellationToken)
    {
        var entry = ledger.Items.FirstOrDefault(item => item.Key == key);
        if (entry is null)
        {
            entry = new TransferEntry { Key = key };
            ledger.Items.Add(entry);
        }

        entry.Name = name;
        entry.Kind = kind;
        entry.Detail = detail;
        entry.Fingerprint = fingerprint;
        entry.Uploaded = false;
        entry.LocalFile = localFile;
        await WriteLedgerAsync(ledger, cancellationToken).ConfigureAwait(false);

        await cloud.UploadAsync(localFile, job, cancellationToken).ConfigureAwait(false);
        try
        {
            await cloud.ApplyRetentionPolicyAsync(job, cancellationToken).ConfigureAwait(false);
        }
        catch (Exception exception) when (exception is not OperationCanceledException)
        {
            await logger.LogWarningAsync(
                    "O arquivo foi enviado, mas a retenção de '" + name + "' falhou. " + exception.Message,
                    cancellationToken)
                .ConfigureAwait(false);
        }

        var sent = Path.Combine(paths.SentDirectory, Path.GetFileName(localFile));
        if (File.Exists(sent))
            File.Delete(sent);
        File.Move(localFile, sent);

        entry.Uploaded = true;
        entry.UploadedAt = DateTimeOffset.Now;
        entry.LocalFile = sent;
        await WriteLedgerAsync(ledger, cancellationToken).ConfigureAwait(false);
        await logger.LogInformationAsync("Enviado ao Drive: " + name + ".", cancellationToken).ConfigureAwait(false);
    }

    private static void CheckZipPassword(string? password)
    {
        if (!string.IsNullOrEmpty(password) && ZipPasswordRules.Validate(password) is { Length: > 0 } problem)
            throw new BackupExecutionException(problem);
    }

    private Task<string> ProtectAsync(string path, string? password, CancellationToken cancellationToken)
    {
        if (string.IsNullOrEmpty(password))
            return Task.FromResult(path);

        return protector?.ProtectAsync(path, password, cancellationToken)
            ?? throw new BackupExecutionException("A senha no ZIP não está disponível. Nada foi enviado sem proteção.");
    }

    private static bool SameFile(string left, string right)
    {
        if (string.IsNullOrWhiteSpace(left) || string.IsNullOrWhiteSpace(right))
            return false;

        return string.Equals(Path.GetFullPath(left), Path.GetFullPath(right), StringComparison.OrdinalIgnoreCase);
    }

    private static BackupJob DeskJob(string id, string name, BackupJobType type)
    {
        return new BackupJob
        {
            Id = id,
            Name = name,
            IsEnabled = true,
            Type = type,
            CompressToZip = true,
            RetentionCount = 7,
            KeepLocalCopy = true
        };
    }

    private void EnsureFolders()
    {
        Directory.CreateDirectory(paths.PendingDirectory);
        Directory.CreateDirectory(paths.SentDirectory);
    }

    private async Task<TransferLedger> ReadLedgerAsync(CancellationToken cancellationToken)
    {
        if (!File.Exists(paths.TransferLedgerFilePath))
            return new TransferLedger();

        var ledger = await JsonFileStore.ReadAsync<TransferLedger>(paths.TransferLedgerFilePath, cancellationToken).ConfigureAwait(false);
        ledger.Items ??= [];
        return ledger;
    }

    private Task WriteLedgerAsync(TransferLedger ledger, CancellationToken cancellationToken)
    {
        return JsonFileStore.WriteAtomicAsync(paths.TransferLedgerFilePath, ledger, cancellationToken);
    }

    private static string Fingerprint(IReadOnlyList<string> sources)
    {
        var builder = new StringBuilder();
        foreach (var source in sources)
        {
            if (File.Exists(source))
            {
                var info = new FileInfo(source);
                builder.Append("F|").Append(info.FullName).Append('|').Append(info.Length).Append('|').Append(info.LastWriteTimeUtc.Ticks).Append('\n');
                continue;
            }

            long count = 0;
            long bytes = 0;
            long newest = 0;
            foreach (var file in Directory.EnumerateFiles(source, "*", SearchOption.AllDirectories))
            {
                try
                {
                    var info = new FileInfo(file);
                    count++;
                    bytes += info.Length;
                    if (info.LastWriteTimeUtc.Ticks > newest)
                        newest = info.LastWriteTimeUtc.Ticks;
                }
                catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
                {
                }
            }

            builder.Append("D|").Append(Path.GetFullPath(source)).Append('|').Append(count).Append('|').Append(bytes).Append('|').Append(newest).Append('\n');
        }

        return builder.ToString();
    }

    private static string ShortHash(string text)
    {
        var bytes = SHA256.HashData(Encoding.UTF8.GetBytes(text));
        return Convert.ToHexString(bytes)[..12].ToLowerInvariant();
    }

    private sealed class TransferLedger
    {
        public List<TransferEntry> Items { get; set; } = [];
    }

    private sealed class TransferEntry
    {
        public string Key { get; set; } = string.Empty;
        public string Name { get; set; } = string.Empty;
        public string Kind { get; set; } = string.Empty;
        public string Detail { get; set; } = string.Empty;
        public string Fingerprint { get; set; } = string.Empty;
        public bool Uploaded { get; set; }
        public DateTimeOffset? UploadedAt { get; set; }
        public string LocalFile { get; set; } = string.Empty;
    }
}
