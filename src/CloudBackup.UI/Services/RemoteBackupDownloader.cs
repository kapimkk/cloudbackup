using CloudBackup.Domain.Abstractions;
using CloudBackup.Infrastructure.GoogleDrive;

namespace CloudBackup.UI.Services;

/// <summary>Baixa um backup do Drive sem repetir o download de um arquivo que já está igual no computador.</summary>
public static class RemoteBackupDownloader
{
    /// <summary>O arquivo local já é o mesmo do Drive (tamanho e MD5).</summary>
    public static async Task<bool> IsSameAsync(RemoteBackupFile file, string path, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(file);
        if (string.IsNullOrEmpty(file.Md5) || !File.Exists(path) || (file.Size is long size && new FileInfo(path).Length != size))
            return false;

        try
        {
            var md5 = await GoogleDriveStorageService.ComputeMd5Async(path, cancellationToken);
            return string.Equals(md5, file.Md5, StringComparison.OrdinalIgnoreCase);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            return false;
        }
    }

    /// <summary>Caminho livre para o backup: o mesmo nome vindo de duas máquinas não se mistura.</summary>
    public static async Task<(string Path, bool AlreadyThere)> ChooseTargetAsync(RemoteBackupFile file, string folder, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(file);
        var name = SafeName(file.Name);
        foreach (var candidate in new[] { Path.Combine(folder, name), Path.Combine(folder, SafeName(file.Id), name) })
        {
            if (await IsSameAsync(file, candidate, cancellationToken))
                return (candidate, true);
            if (!File.Exists(candidate))
                return (candidate, false);
        }

        return (Path.Combine(folder, Guid.NewGuid().ToString("N")[..8], name), false);
    }

    /// <summary>Nome de arquivo válido neste sistema.</summary>
    public static string SafeName(string name)
    {
        var invalid = Path.GetInvalidFileNameChars();
        var clean = new string(name.Select(character => invalid.Contains(character) ? '_' : character).ToArray()).Trim();
        return clean.Length == 0 || clean.All(character => character == '.') ? "backup" : clean;
    }
}
