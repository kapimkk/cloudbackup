using System.Globalization;
using CloudBackup.Domain.Abstractions;
using CloudBackup.Domain.Backups;
using CloudBackup.Domain.Configuration;
using CloudBackup.Domain.Enums;
using CloudBackup.Domain.Exceptions;

namespace CloudBackup.Infrastructure.Backup;

/// <summary>
/// Confere os caminhos de arquivos e pastas e grava um manifesto na pasta de trabalho.
/// O ZIP lê os arquivos originais, sem copiá-los antes.
/// </summary>
public sealed class FilesBackupStrategy(ILoggerService logger) : IBackupStrategy
{
    /// <inheritdoc />
    public BackupJobType SupportedType => BackupJobType.FilesAndFolders;

    /// <inheritdoc />
    public async Task<PreparedArtifact> PrepareSourceArtifactAsync(
        BackupJob job,
        string workingDirectory,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(job);
        if (string.IsNullOrWhiteSpace(workingDirectory))
            throw new BackupExecutionException("A pasta de trabalho da tarefa de arquivos é obrigatória.");

        var resolved = new List<string>();
        foreach (var source in job.SourcePaths ?? [])
        {
            if (string.IsNullOrWhiteSpace(source))
                continue;

            var full = Path.GetFullPath(source.Trim());
            if (!File.Exists(full) && !Directory.Exists(full))
                throw new BackupExecutionException($"Caminho de origem inexistente na tarefa '{job.Name}': {full}");

            resolved.Add(full);
        }

        if (resolved.Count == 0)
            throw new BackupExecutionException($"A tarefa '{job.Name}' não tem caminhos de origem.");

        Directory.CreateDirectory(workingDirectory);
        var manifest = Path.Combine(workingDirectory, "sources.manifest");
        await File.WriteAllLinesAsync(manifest, resolved, cancellationToken).ConfigureAwait(false);
        await logger.LogInformationAsync(
                $"Tarefa '{job.Name}': {resolved.Count.ToString(CultureInfo.InvariantCulture)} caminho(s) de origem verificado(s).",
                cancellationToken)
            .ConfigureAwait(false);
        return PreparedArtifact.Ready(manifest);
    }
}
