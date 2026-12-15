namespace CloudBackup.Domain.Processes;

/// <summary>
/// Encerramento de um processo externo.
/// Cancelamento do chamador sai como <see cref="OperationCanceledException"/>, não como este resultado.
/// </summary>
public sealed class ProcessResult
{
    /// <summary>Código devolvido pelo processo. Zero é sucesso.</summary>
    public int ExitCode { get; init; }

    /// <summary>Verdadeiro quando o tempo máximo estourou e o processo foi encerrado.</summary>
    public bool TimedOut { get; init; }

    /// <summary>Saída padrão acumulada, inclusive linhas em branco.</summary>
    public string StandardOutput { get; init; } = string.Empty;

    /// <summary>Erro padrão acumulado.</summary>
    public string StandardError { get; init; } = string.Empty;

    /// <summary>Cria um resultado de término normal.</summary>
    public static ProcessResult Completed(int exitCode, string standardOutput = "", string standardError = "")
        => new()
        {
            ExitCode = exitCode,
            StandardOutput = standardOutput ?? string.Empty,
            StandardError = standardError ?? string.Empty
        };

    /// <summary>Cria um resultado de tempo esgotado.</summary>
    public static ProcessResult Timeout(string standardOutput = "", string standardError = "")
        => new()
        {
            ExitCode = -1,
            TimedOut = true,
            StandardOutput = standardOutput ?? string.Empty,
            StandardError = standardError ?? string.Empty
        };
}
