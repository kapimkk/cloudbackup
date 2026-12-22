namespace CloudBackup.Domain.Abstractions;

/// <summary>Coloca senha no artefato antes do envio.</summary>
public interface IArchiveProtector
{
    /// <summary>
    /// Troca o arquivo por um ZIP com senha (AES-256) na mesma pasta e apaga o original aberto.
    /// O ZIP novo é relido por inteiro com a senha antes de substituir o original.
    /// </summary>
    /// <returns>Caminho do ZIP com senha.</returns>
    Task<string> ProtectAsync(string filePath, string password, CancellationToken cancellationToken = default);
}
