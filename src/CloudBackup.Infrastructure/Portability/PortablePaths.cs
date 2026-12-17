namespace CloudBackup.Infrastructure.Portability;

/// <summary>
/// Caminhos ancorados na pasta do executável.
/// Nada é gravado em AppData, ProgramData ou /etc.
/// Na publicação de arquivo único, a raiz é a pasta do executável
/// (<see cref="Environment.ProcessPath"/>), não a pasta temporária das bibliotecas nativas.
/// Em <c>dotnet run</c>, continua sendo <see cref="AppContext.BaseDirectory"/>.
/// </summary>
public sealed class PortablePaths
{
    /// <summary>Nome de config.json.</summary>
    public const string ConfigFileName = "config.json";

    /// <summary>Nome de db_commands.json.</summary>
    public const string DbCommandsFileName = "db_commands.json";

    /// <summary>Pasta de logs, relativa à raiz portátil.</summary>
    public const string LogsDirectoryName = "logs";

    /// <summary>Arquivo estável que recebe as mesmas linhas do log diário.</summary>
    public const string StableLogFileName = "backup.log";

    /// <summary>Pasta temporária de cada execução.</summary>
    public const string TempDirectoryName = "temp";

    /// <summary>Pasta dos artefatos finais até o envio.</summary>
    public const string StagingDirectoryName = "staging";

    /// <summary>Pasta dos tokens OAuth, ao lado do executável.</summary>
    public const string TokensDirectoryName = "tokens";

    /// <summary>Pasta das credenciais copiadas para junto do executável.</summary>
    public const string CredentialsDirectoryName = "credentials";

    /// <summary>Pasta de backup na raiz, com o que falta enviar e o que já foi.</summary>
    public const string BackupDirectoryName = "backup";

    /// <summary>Nome do controle de envio.</summary>
    public const string TransferLedgerFileName = "ledger.json";

    /// <summary>
    /// Resolve a pasta portátil do processo atual.
    /// O host <c>dotnet</c> e o <c>testhost</c> usam <see cref="AppContext.BaseDirectory"/>.
    /// </summary>
    public PortablePaths()
        : this(ResolveRoot(Environment.ProcessPath, AppContext.BaseDirectory))
    {
    }

    /// <summary>Versão testável de <see cref="PortablePaths()"/>.</summary>
    public static string ResolveRoot(string? processPath, string baseDirectory)
    {
        if (string.IsNullOrWhiteSpace(baseDirectory))
            throw new ArgumentException("A pasta base do aplicativo é obrigatória.", nameof(baseDirectory));

        if (IsApplicationExecutable(processPath))
        {
            var directory = Path.GetDirectoryName(processPath);
            if (!string.IsNullOrWhiteSpace(directory))
                return Path.GetFullPath(directory);
        }

        return Path.GetFullPath(baseDirectory);
    }

    /// <summary>
    /// Usa uma raiz explícita. Os testes passam um diretório temporário.
    /// </summary>
    public PortablePaths(string rootDirectory)
    {
        if (string.IsNullOrWhiteSpace(rootDirectory))
            throw new ArgumentException("A pasta raiz portátil é obrigatória.", nameof(rootDirectory));

        RootDirectory = Path.GetFullPath(rootDirectory);
    }

    /// <summary>Pasta raiz portátil.</summary>
    public string RootDirectory { get; }

    /// <summary>Caminho absoluto de config.json.</summary>
    public string ConfigFilePath => Path.Combine(RootDirectory, ConfigFileName);

    /// <summary>Caminho absoluto de db_commands.json.</summary>
    public string DbCommandsFilePath => Path.Combine(RootDirectory, DbCommandsFileName);

    /// <summary>Pasta logs.</summary>
    public string LogsDirectory => Path.Combine(RootDirectory, LogsDirectoryName);

    /// <summary>Caminho absoluto de logs/backup.log.</summary>
    public string StableLogFilePath => Path.Combine(LogsDirectory, StableLogFileName);

    /// <summary>Pasta temp na raiz portátil.</summary>
    public string TempDirectory => Path.Combine(RootDirectory, TempDirectoryName);

    /// <summary>Pasta staging na raiz portátil.</summary>
    public string StagingDirectory => Path.Combine(RootDirectory, StagingDirectoryName);

    /// <summary>Pasta tokens na raiz portátil.</summary>
    public string TokensDirectory => Path.Combine(RootDirectory, TokensDirectoryName);

    /// <summary>Pasta credentials na raiz portátil.</summary>
    public string CredentialsDirectory => Path.Combine(RootDirectory, CredentialsDirectoryName);

    /// <summary>Pasta backup na raiz portátil.</summary>
    public string BackupDirectory => Path.Combine(RootDirectory, BackupDirectoryName);

    /// <summary>Arquivos ainda não confirmados no Drive.</summary>
    public string PendingDirectory => Path.Combine(BackupDirectory, "pendentes");

    /// <summary>Arquivos já enviados.</summary>
    public string SentDirectory => Path.Combine(BackupDirectory, "enviados");

    /// <summary>Controle do que está pendente e do que já foi enviado.</summary>
    public string TransferLedgerFilePath => Path.Combine(BackupDirectory, TransferLedgerFileName);

    /// <summary>JSON da conta de serviço gerado pela tela.</summary>
    public string ServiceAccountFilePath => Path.Combine(CredentialsDirectory, "chaves.json");

    /// <summary>Chave que cifra as senhas do config.json para levarem junto com a pasta.</summary>
    public string PasswordKeyFilePath => Path.Combine(CredentialsDirectory, "senhas.key");

    private static bool IsApplicationExecutable(string? processPath)
    {
        if (string.IsNullOrWhiteSpace(processPath))
            return false;

        var name = Path.GetFileName(processPath);
        return !name.Equals("dotnet", StringComparison.OrdinalIgnoreCase)
            && !name.Equals("dotnet.exe", StringComparison.OrdinalIgnoreCase)
            && !name.Equals("testhost", StringComparison.OrdinalIgnoreCase)
            && !name.Equals("testhost.exe", StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>
    /// Caminho do arquivo diário <c>backup-YYYY-MM-DD.log</c> para o instante informado.
    /// </summary>
    public string GetDailyLogFilePath(DateTimeOffset timestamp)
    {
        var day = timestamp.ToString("yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture);
        return Path.Combine(LogsDirectory, "backup-" + day + ".log");
    }
}
