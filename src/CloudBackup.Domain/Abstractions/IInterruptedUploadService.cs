namespace CloudBackup.Domain.Abstractions;

/// <summary>Termina envios que pararam no meio (queda de internet, computador desligado).</summary>
public interface IInterruptedUploadService
{
    /// <summary>Continua de onde parou cada envio de backup interrompido. Devolve quantos foram concluídos.</summary>
    Task<int> ResumeInterruptedAsync(CancellationToken cancellationToken = default);
}
