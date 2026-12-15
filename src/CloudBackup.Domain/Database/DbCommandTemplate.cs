namespace CloudBackup.Domain.Database;

/// <summary>
/// Modelo de linha de comando para descarregar um banco.
/// O texto do comando fica em db_commands.json. A execução troca os marcadores na hora do backup.
/// </summary>
public sealed class DbCommandTemplate
{
    /// <summary>Chave estável. Exemplo: postgres.</summary>
    public string EngineKey { get; set; } = string.Empty;

    /// <summary>Nome apresentado na interface.</summary>
    public string DisplayName { get; set; } = string.Empty;

    /// <summary>
    /// Comando com marcadores <c>{host}</c>, <c>{port}</c>, <c>{user}</c>,
    /// <c>{password}</c>, <c>{database}</c> e <c>{output}</c>.
    /// </summary>
    public string CommandTemplate { get; set; } = string.Empty;

    /// <summary>Extensão sugerida do arquivo gerado, incluindo o ponto.</summary>
    public string DefaultExtension { get; set; } = string.Empty;

    /// <summary>
    /// Comando que lista os bancos do servidor. Usa os mesmos marcadores de conexão.
    /// Vazio quando o motor ainda não tem descoberta.
    /// </summary>
    public string DiscoveryCommandTemplate { get; set; } = string.Empty;

    /// <summary>
    /// Verdadeiro quando o comando coloca a senha nos argumentos do processo.
    /// </summary>
    public bool IncludesPasswordInArguments { get; set; }

    /// <summary>Texto de apoio para o operador.</summary>
    public string Description { get; set; } = string.Empty;

    /// <summary>Variáveis de ambiente que acompanham o comando.</summary>
    public List<CommandEnvironmentVariable> EnvironmentVariables { get; set; } = [];

    /// <summary>Marcadores aceitos pelo modelo.</summary>
    public List<string> Placeholders { get; set; } = [];
}
