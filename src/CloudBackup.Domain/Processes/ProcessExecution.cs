namespace CloudBackup.Domain.Processes;

/// <summary>
/// Pedido para executar um processo externo sem passar pelo shell.
/// </summary>
public sealed class ProcessExecution
{
    /// <summary>Executável. Pode ser um nome no PATH ou um caminho com espaços, já sem aspas.</summary>
    public required string FileName { get; init; }

    /// <summary>Argumentos no formato de linha de comando. Pode ser vazio.</summary>
    public string Arguments { get; init; } = string.Empty;

    /// <summary>Pasta de trabalho do processo. Nula usa a pasta do processo atual.</summary>
    public string? WorkingDirectory { get; init; }

    /// <summary>
    /// Variáveis acrescentadas ao ambiente herdado.
    /// Os valores não devem ser registrados em log.
    /// </summary>
    public IReadOnlyDictionary<string, string> EnvironmentVariables { get; init; }
        = new Dictionary<string, string>(StringComparer.Ordinal);

    /// <summary>Tempo máximo. Nulo espera até o cancelamento ou o fim do processo.</summary>
    public TimeSpan? Timeout { get; init; }

    /// <summary>
    /// Argumentos já separados. Quando informado, substitui <see cref="Arguments"/>
    /// e evita quebrar caminhos com espaço.
    /// </summary>
    public IReadOnlyList<string>? ArgumentList { get; init; }

    /// <summary>Codificação da saída padrão. Nula usa UTF-8.</summary>
    public System.Text.Encoding? StandardOutputEncoding { get; init; }

    /// <summary>Codificação do erro padrão. Nula usa UTF-8.</summary>
    public System.Text.Encoding? StandardErrorEncoding { get; init; }

    /// <summary>
    /// Quando falso, stdout e stderr continuam no resultado, mas não são copiados linha a linha para o log.
    /// </summary>
    public bool LogCapturedOutput { get; init; } = true;
}
