using System.Globalization;
using CloudBackup.Domain.Abstractions;
using CloudBackup.Domain.Backups;
using CloudBackup.Domain.Exceptions;
using CloudBackup.Infrastructure.Portability;

namespace CloudBackup.Infrastructure.Backup;

/// <summary>
/// Cria <c>temp</c> e <c>staging</c> na raiz portátil da aplicação.
/// </summary>
public sealed class PortableBackupWorkspace(PortablePaths paths) : IBackupWorkspace
{
    /// <inheritdoc />
    public string StagingDirectory => paths.StagingDirectory;

    /// <inheritdoc />
    public string CreateJobWorkingDirectory(string jobId)
    {
        var folderName = ArtifactNames.Sanitize(jobId)
            + "_"
            + DateTimeOffset.Now.ToString("yyyyMMdd_HHmmss_fff", CultureInfo.InvariantCulture);
        var path = Path.Combine(paths.TempDirectory, folderName);
        Directory.CreateDirectory(path);
        return path;
    }

    /// <inheritdoc />
    public string ReserveStagingPath(string fileName)
    {
        if (string.IsNullOrWhiteSpace(fileName))
            throw new BackupExecutionException("O nome do artefato é obrigatório.");

        Directory.CreateDirectory(paths.StagingDirectory);
        var safeName = Path.GetFileName(fileName);
        var candidate = Path.Combine(paths.StagingDirectory, safeName);
        if (!File.Exists(candidate))
            return candidate;

        var name = Path.GetFileNameWithoutExtension(safeName);
        var extension = Path.GetExtension(safeName);
        for (var index = 2; index < 1000; index++)
        {
            candidate = Path.Combine(
                paths.StagingDirectory,
                name + "_" + index.ToString(CultureInfo.InvariantCulture) + extension);
            if (!File.Exists(candidate))
                return candidate;
        }

        throw new BackupExecutionException("Não há nome livre na pasta staging.");
    }

    /// <inheritdoc />
    public void MoveFileTo(string sourceFile, string destinationPath)
    {
        var directory = Path.GetDirectoryName(destinationPath);
        if (!string.IsNullOrEmpty(directory))
            Directory.CreateDirectory(directory);

        try
        {
            File.Move(sourceFile, destinationPath);
        }
        catch (IOException)
        {
            File.Copy(sourceFile, destinationPath, overwrite: false);
            File.Delete(sourceFile);
        }
    }

    /// <inheritdoc />
    public async Task DeleteWorkingDirectoryAsync(string workingDirectory, CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(workingDirectory) || !Directory.Exists(workingDirectory))
            return;

        var full = Path.GetFullPath(workingDirectory);
        var tempRoot = Path.GetFullPath(paths.TempDirectory);
        if (!IsInside(tempRoot, full))
            throw new BackupExecutionException("A limpeza recusou um caminho fora da pasta temp.");

        for (var attempt = 0; attempt < 3; attempt++)
        {
            try
            {
                Directory.Delete(full, recursive: true);
                return;
            }
            catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
            {
                if (attempt == 2)
                    return;

                await Task.Delay(100, cancellationToken).ConfigureAwait(false);
            }
        }
    }

    private static bool IsInside(string parent, string child)
    {
        var comparison = OperatingSystem.IsWindows() ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal;
        var prefix = parent.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar) + Path.DirectorySeparatorChar;
        return child.StartsWith(prefix, comparison);
    }
}
