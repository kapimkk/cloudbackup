using CloudBackup.Domain.Exceptions;

namespace CloudBackup.Infrastructure.GoogleDrive;

/// <summary>
/// Resolve caminhos de credenciais relativos à pasta do executável ou absolutos.
/// </summary>
public static class PortableCredentialPath
{
    /// <summary>Devolve o caminho absoluto do arquivo de credenciais.</summary>
    public static string Resolve(string rootDirectory, string configuredPath)
    {
        if (string.IsNullOrWhiteSpace(rootDirectory))
            throw new BackupExecutionException("A pasta portátil da aplicação não foi informada.");

        if (string.IsNullOrWhiteSpace(configuredPath))
            throw new BackupExecutionException("O caminho do arquivo de credenciais do Google Drive não foi informado.");

        var trimmed = configuredPath.Trim().Trim('"');
        var absolute = Path.IsPathRooted(trimmed)
            ? trimmed
            : Path.Combine(rootDirectory, trimmed);
        return Path.GetFullPath(absolute);
    }
}
