using CloudBackup.Infrastructure.Portability;

namespace CloudBackup.Infrastructure.Security;

/// <summary>
/// Cifra os arquivos sensíveis que ainda estão em texto (tokens/ e credentials/) depois que o cofre é
/// criado ou aberto. As senhas do config.json são cifradas pelo serviço de configuração na próxima leitura.
/// </summary>
public static class VaultMigration
{
    /// <summary>Cifra o que falta e devolve quantos arquivos foram cifrados agora.</summary>
    public static int EncryptPortableSecrets(PortablePaths paths, SecretVault vault)
    {
        ArgumentNullException.ThrowIfNull(paths);
        ArgumentNullException.ThrowIfNull(vault);
        if (!vault.IsUnlocked)
            return 0;

        var count = 0;
        foreach (var directory in new[] { paths.TokensDirectory, paths.CredentialsDirectory })
        {
            if (!Directory.Exists(directory))
                continue;

            foreach (var file in Directory.EnumerateFiles(directory, "*", SearchOption.AllDirectories))
            {
                var name = Path.GetFileName(file);
                if (IsVaultInfrastructure(name))
                    continue;

                if (SecureFile.EncryptInPlace(file, vault))
                    count++;
            }
        }

        return count;
    }

    /// <summary>Arquivos do próprio cofre, que não são cifrados por ele.</summary>
    public static bool IsVaultInfrastructure(string fileName) =>
        fileName.Equals(SecretVault.FileName, StringComparison.OrdinalIgnoreCase)
        || fileName.EndsWith(".tmp", StringComparison.OrdinalIgnoreCase)
        || fileName.Equals("senhas.key", StringComparison.OrdinalIgnoreCase);

    /// <summary>
    /// Apaga os dados que dependiam do cofre esquecido: tokens, credenciais cifradas e a chave antiga das senhas.
    /// Arquivos em texto (ainda não cifrados) ficam.
    /// </summary>
    public static int DeleteEncryptedSecrets(PortablePaths paths)
    {
        ArgumentNullException.ThrowIfNull(paths);
        var count = 0;
        foreach (var directory in new[] { paths.TokensDirectory, paths.CredentialsDirectory })
        {
            if (!Directory.Exists(directory))
                continue;

            foreach (var file in Directory.EnumerateFiles(directory, "*", SearchOption.AllDirectories))
            {
                if (IsVaultInfrastructure(Path.GetFileName(file)) || !SecureFile.IsEncrypted(file))
                    continue;

                File.Delete(file);
                count++;
            }
        }

        return count;
    }
}
