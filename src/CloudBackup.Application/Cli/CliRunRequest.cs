namespace CloudBackup.Application.Cli;

/// <summary>
/// Interpreta os argumentos do executável único.
/// Sem argumentos, a aplicação abre a interface. Com <c>--run</c>, permanece headless.
/// </summary>
public sealed class CliRunRequest
{
    private CliRunRequest(bool isHeadless, string? jobId, bool showHelp, string? error, bool isCleanLogs = false)
    {
        IsCleanLogs = isCleanLogs;
        IsHeadless = isHeadless;
        JobId = jobId;
        ShowHelp = showHelp;
        Error = error;
    }

    /// <summary>Verdadeiro quando a execução deve ser headless.</summary>
    public bool IsHeadless { get; }

    /// <summary>Executa a limpeza de logs configurada, sem janela.</summary>
    public bool IsCleanLogs { get; }

    /// <summary>Identificador pedido em <c>--job</c>, ou nulo.</summary>
    public string? JobId { get; }

    /// <summary>Verdadeiro quando o operador pediu a ajuda.</summary>
    public bool ShowHelp { get; }

    /// <summary>Mensagem de erro de linha de comando, ou nulo.</summary>
    public string? Error { get; }

    /// <summary>Verdadeiro quando os argumentos são inválidos.</summary>
    public bool HasError => !string.IsNullOrEmpty(Error);

    /// <summary>Texto de uso exibido no console.</summary>
    public static string Usage { get; } =
        """
        CloudBackup Portable

        Uso:
          CloudBackup                  Abre a interface gráfica
          CloudBackup --run            Dispara o backup headless das tarefas habilitadas
          CloudBackup --run --job <id> Dispara somente a tarefa informada
          CloudBackup --clean-logs     Executa a limpeza de logs configurada
          CloudBackup --help           Mostra esta ajuda

        Códigos de saída:
          0  sucesso
          1  erro
        """;

    /// <summary>
    /// Lê os argumentos. Não acessa arquivos nem inicializa a interface.
    /// </summary>
    public static CliRunRequest Parse(string[] args)
    {
        ArgumentNullException.ThrowIfNull(args);

        var isHeadless = false;
        var cleanLogs = false;
        var showHelp = false;
        var jobSpecified = false;
        string? jobId = null;

        for (var index = 0; index < args.Length; index++)
        {
            var arg = args[index];
            if (string.IsNullOrWhiteSpace(arg))
                continue;

            if (Is(arg, "--help") || Is(arg, "-h") || Is(arg, "/?"))
            {
                showHelp = true;
                continue;
            }

            if (Is(arg, "--clean-logs"))
            {
                cleanLogs = true;
                continue;
            }

            if (Is(arg, "--run"))
            {
                isHeadless = true;
                continue;
            }

            if (arg.StartsWith("--job=", StringComparison.OrdinalIgnoreCase))
            {
                jobSpecified = true;
                jobId = arg["--job=".Length..];
                continue;
            }

            if (Is(arg, "--job"))
            {
                jobSpecified = true;
                if (index + 1 >= args.Length || args[index + 1].StartsWith('-'))
                {
                    return Invalid(
                        "Informe o identificador depois de --job. Exemplo: --run --job 00000000-0000-0000-0000-000000000001");
                }

                jobId = args[++index];
                continue;
            }

            return Invalid($"Argumento não reconhecido: '{arg}'.");
        }

        if (jobSpecified && string.IsNullOrWhiteSpace(jobId))
            return Invalid("O identificador da tarefa não pode ser vazio.");

        if (jobSpecified && !isHeadless)
            return Invalid("A opção --job só pode ser usada junto com --run.");

        if (cleanLogs && (isHeadless || jobSpecified))
            return Invalid("A opção --clean-logs não pode ser usada junto com --run ou --job.");

        if (showHelp)
            return new CliRunRequest(isHeadless: false, jobId: null, showHelp: true, error: null);

        if (cleanLogs)
            return new CliRunRequest(isHeadless: true, jobId: null, showHelp: false, error: null, isCleanLogs: true);

        return new CliRunRequest(isHeadless, jobSpecified ? jobId!.Trim() : null, showHelp: false, error: null);
    }

    private static CliRunRequest Invalid(string error)
    {
        return new CliRunRequest(isHeadless: false, jobId: null, showHelp: false, error: error);
    }

    private static bool Is(string value, string expected)
    {
        return string.Equals(value, expected, StringComparison.OrdinalIgnoreCase);
    }
}
