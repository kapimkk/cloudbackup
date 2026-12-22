using CloudBackup.Domain.Abstractions;
using CloudBackup.Domain.Exceptions;
using CloudBackup.Domain.Monitoring;

namespace CloudBackup.Infrastructure.Compression;

/// <summary>Troca o artefato aberto por um ZIP com senha e confere o resultado antes de seguir.</summary>
public sealed class ArchiveProtector(ILoggerService logger) : IArchiveProtector
{
    /// <inheritdoc />
    public async Task<string> ProtectAsync(string filePath, string password, CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrEmpty(password))
            throw new BackupExecutionException("A senha do ZIP está vazia. Nada foi enviado sem proteção.");

        var final = Path.ChangeExtension(filePath, ".zip");
        if (!string.Equals(final, filePath, StringComparison.OrdinalIgnoreCase) && File.Exists(final))
            final = Path.Combine(Path.GetDirectoryName(filePath)!, Path.GetFileName(filePath) + ".zip");

        var temporary = final + ".cifrando";
        try
        {
            await Task.Run(() =>
            {
                File.Delete(temporary);
                EncryptedZip.Create(filePath, temporary, password, cancellationToken);
                if (EncryptedZip.Verify(temporary, password, cancellationToken) == 0)
                    throw new BackupExecutionException("O ZIP com senha ficou vazio.");
            }, cancellationToken).ConfigureAwait(false);

            File.Delete(filePath);
            File.Move(temporary, final, overwrite: true);
        }
        catch (Exception exception)
        {
            // Se não deu para proteger, a versão aberta também não fica para trás.
            TryDelete(temporary);
            TryDelete(filePath);
            if (exception is OperationCanceledException or BackupExecutionException)
                throw;

            throw new BackupExecutionException("Não foi possível colocar senha no ZIP: " + exception.Message, exception);
        }

        await logger.LogInformationAsync(
                $"ZIP protegido com senha (AES-256) e conferido: {Path.GetFileName(final)} ({UsageText.Bytes(new FileInfo(final).Length)}).",
                cancellationToken)
            .ConfigureAwait(false);
        return final;
    }

    private static void TryDelete(string path)
    {
        try
        {
            File.Delete(path);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
        }
    }
}
