using CloudBackup.Domain.Abstractions;
using CloudBackup.Domain.Exceptions;

namespace CloudBackup.Infrastructure.Compression;

/// <summary>Acha a senha de um ZIP: a digitada ou uma das salvas nos backups deste computador.</summary>
public sealed class ZipPasswordBook(IConfigService configService)
{
    /// <summary>Senha que abre o ZIP; nulo quando ele não tem senha.</summary>
    public async Task<string?> ResolveAsync(string zipPath, string? typed, CancellationToken cancellationToken = default)
    {
        if (!await Task.Run(() => EncryptedZip.IsEncrypted(zipPath), cancellationToken).ConfigureAwait(false))
            return null;

        var config = await configService.LoadAsync(cancellationToken).ConfigureAwait(false);
        var candidates = new[] { typed ?? string.Empty }
            .Concat(config.BackupJobs.Select(job => job.ZipPassword))
            .Where(password => !string.IsNullOrEmpty(password))
            .Distinct(StringComparer.Ordinal);
        foreach (var candidate in candidates)
        {
            if (await Task.Run(() => EncryptedZip.PasswordOpens(zipPath, candidate), cancellationToken).ConfigureAwait(false))
                return candidate;
        }

        throw new ZipPasswordException(string.IsNullOrEmpty(typed)
            ? "Este ZIP tem senha e nenhuma das senhas salvas nos backups abriu. Digite a senha do ZIP."
            : "A senha do ZIP não confere.");
    }
}
