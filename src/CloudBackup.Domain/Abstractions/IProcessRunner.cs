using CloudBackup.Domain.Processes;

namespace CloudBackup.Domain.Abstractions;

/// <summary>
/// Executa um processo externo com ambiente, cancelamento e tempo máximo.
/// A saída padrão e o erro padrão são lidos de forma assíncrona para não encher o buffer.
/// </summary>
public interface IProcessRunner
{
    /// <summary>
    /// Inicia o processo e espera o fim, o cancelamento ou o tempo máximo.
    /// </summary>
    Task<ProcessResult> RunAsync(ProcessExecution execution, CancellationToken cancellationToken = default);
}
