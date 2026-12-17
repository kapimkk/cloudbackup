using CloudBackup.Domain.Exceptions;

namespace CloudBackup.Infrastructure.GoogleDrive;

/// <summary>
/// Copia uma credencial para a pasta portátil e devolve o caminho gravado no config.json.
/// </summary>
public static class PortableCredentialImport
{
    /// <summary>Nome da pasta de credenciais, ao lado do executável.</summary>
    public const string DirectoryName = "credentials";

    /// <summary>
    /// Copia o JSON para <c>credentials/</c> e devolve o caminho relativo à raiz portátil.
    /// </summary>
    public static string CopyIntoPortableFolder(string rootDirectory, string sourceFile)
    {
        if (string.IsNullOrWhiteSpace(rootDirectory))
            throw new BackupExecutionException("A pasta portátil da aplicação não foi informada.");

        if (string.IsNullOrWhiteSpace(sourceFile) || !File.Exists(sourceFile))
            throw new BackupExecutionException("O arquivo de credenciais não foi encontrado.");

        if (!string.Equals(Path.GetExtension(sourceFile), ".json", StringComparison.OrdinalIgnoreCase))
            throw new BackupExecutionException("O arquivo de credenciais precisa ser um JSON.");

        var root = Path.GetFullPath(rootDirectory);
        var directory = Path.Combine(root, DirectoryName);
        Directory.CreateDirectory(directory);

        var destination = Path.Combine(directory, Path.GetFileName(sourceFile));
        var sourceFull = Path.GetFullPath(sourceFile);
        var destinationFull = Path.GetFullPath(destination);
        if (!SamePath(sourceFull, destinationFull))
            File.Copy(sourceFull, destinationFull, overwrite: true);

        // Dentro da pasta portátil a credencial fica cifrada pelo cofre (o original escolhido não é alterado).
        if (CloudBackup.Infrastructure.Security.SecretVault.Current is { IsUnlocked: true } vault)
            CloudBackup.Infrastructure.Security.SecureFile.EncryptInPlace(destinationFull, vault);

        return ToConfiguredPath(root, destinationFull);
    }

    /// <summary>
    /// Usa caminho relativo quando o arquivo já está na pasta portátil.
    /// Fora dela, devolve o caminho absoluto.
    /// </summary>
    public static string ToConfiguredPath(string rootDirectory, string absolutePath)
    {
        var root = Path.GetFullPath(rootDirectory);
        var full = Path.GetFullPath(absolutePath);
        var relative = Path.GetRelativePath(root, full);
        if (relative.StartsWith("..", StringComparison.Ordinal) || Path.IsPathRooted(relative))
            return full;

        return relative.Replace(Path.DirectorySeparatorChar, '/').Replace(Path.AltDirectorySeparatorChar, '/');
    }

    private static bool SamePath(string left, string right)
    {
        var comparison = OperatingSystem.IsWindows()
            ? StringComparison.OrdinalIgnoreCase
            : StringComparison.Ordinal;
        return string.Equals(left, right, comparison);
    }
}
