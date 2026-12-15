using System.Globalization;
using CloudBackup.Domain.Abstractions;
using CloudBackup.Domain.Configuration;
using CloudBackup.Domain.Exceptions;
using CloudBackup.Domain.Processes;
using CloudBackup.Infrastructure.Processes;

namespace CloudBackup.Infrastructure.Database;

/// <summary>
/// Descobre bancos com psql ou mysql, sem colocar a senha na linha de comando.
/// </summary>
public sealed class DatabaseDiscoveryService(
    IDbCommandTemplateProvider templateProvider,
    IProcessRunner processRunner) : IDatabaseDiscoveryService
{
    private static readonly TimeSpan DiscoveryTimeout = TimeSpan.FromSeconds(45);

    private static readonly string[] MySqlSystemDatabases =
        ["information_schema", "performance_schema", "mysql", "sys"];

    private static readonly string[] PostgresSystemDatabases =
        ["postgres", "template0", "template1"];

    /// <inheritdoc />
    public async Task<IReadOnlyList<string>> FetchAvailableDatabasesAsync(
        DatabaseConfig config,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(config);
        config.Normalize();
        Validate(config);

        var template = await templateProvider.GetByEngineKeyAsync(config.EngineKey, cancellationToken).ConfigureAwait(false)
            ?? throw new BackupExecutionException(
                $"Não há modelo para o motor '{config.EngineKey}' em db_commands.json.");

        if (string.IsNullOrWhiteSpace(template.DiscoveryCommandTemplate))
        {
            throw new BackupExecutionException(
                $"O modelo '{template.EngineKey}' não tem comando de descoberta em db_commands.json.");
        }

        var values = ConnectionValues(config);
        var command = PlaceholderInterpolator.Apply(template.DiscoveryCommandTemplate, values, escapeForCommandLine: true);
        if (IsMySql(config.EngineKey))
            command = StripInlineMysqlPassword(command);

        var environment = BuildEnvironment(template, values, config);
        var parsed = CommandLineParser.Parse(command);
        parsed = parsed with { FileName = DatabaseToolLocator.ResolveExecutable(parsed.FileName) };

        ProcessResult result;
        try
        {
            result = await processRunner.RunAsync(new ProcessExecution
            {
                FileName = parsed.FileName,
                Arguments = parsed.Arguments,
                EnvironmentVariables = environment,
                LogCapturedOutput = false,
                Timeout = DiscoveryTimeout
            }, cancellationToken).ConfigureAwait(false);
        }
        catch (BackupExecutionException exception)
        {
            throw new BackupExecutionException(
                $"Não foi possível listar os bancos com '{parsed.FileName}'. Confira se o programa está no PATH e se o host, a porta e o usuário estão corretos.",
                exception);
        }

        if (result.TimedOut)
        {
            throw new BackupExecutionException(
                $"'{parsed.FileName}' não respondeu a tempo ao listar os bancos. Confira host, porta e se o servidor está acessível.");
        }

        if (result.ExitCode != 0)
        {
            var detail = FirstSafeLine(result.StandardError, result.StandardOutput, config.Password);
            throw new BackupExecutionException(
                string.IsNullOrWhiteSpace(detail)
                    ? $"'{parsed.FileName}' não listou os bancos (código {result.ExitCode.ToString(CultureInfo.InvariantCulture)}). Confira host, porta, usuário e senha."
                    : $"'{parsed.FileName}' não listou os bancos. {detail}");
        }

        return ParseNames(result.StandardOutput, config.EngineKey);
    }

    private static void Validate(DatabaseConfig config)
    {
        if (string.IsNullOrWhiteSpace(config.EngineKey))
            throw new BackupExecutionException("Escolha o motor do banco antes de carregar a lista.");

        if (string.IsNullOrWhiteSpace(config.Host))
            throw new BackupExecutionException("Informe o host antes de carregar a lista de bancos.");

        if (config.Port is < 1 or > 65535)
            throw new BackupExecutionException("A porta do banco precisa estar entre 1 e 65535.");

        if (string.IsNullOrWhiteSpace(config.Username))
            throw new BackupExecutionException("Informe o usuário antes de carregar a lista de bancos.");
    }

    private static Dictionary<string, string> ConnectionValues(DatabaseConfig config)
    {
        return new Dictionary<string, string>(StringComparer.Ordinal)
        {
            ["{host}"] = config.Host.Trim(),
            ["{port}"] = config.Port.ToString(CultureInfo.InvariantCulture),
            ["{user}"] = config.Username.Trim(),
            ["{password}"] = config.Password ?? string.Empty,
            ["{database}"] = string.Empty,
            ["{output}"] = string.Empty
        };
    }

    private static Dictionary<string, string> BuildEnvironment(
        CloudBackup.Domain.Database.DbCommandTemplate template,
        IReadOnlyDictionary<string, string> values,
        DatabaseConfig config)
    {
        var environment = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var variable in template.EnvironmentVariables ?? [])
        {
            if (variable is null || string.IsNullOrWhiteSpace(variable.Name))
                continue;

            environment[variable.Name.Trim()] = PlaceholderInterpolator.Apply(
                variable.ValueTemplate ?? string.Empty,
                values,
                escapeForCommandLine: false);
        }

        if (IsMySql(config.EngineKey))
            environment["MYSQL_PWD"] = config.Password ?? string.Empty;
        else if (IsPostgres(config.EngineKey) && !environment.ContainsKey("PGPASSWORD"))
            environment["PGPASSWORD"] = config.Password ?? string.Empty;

        return environment;
    }

    private static IReadOnlyList<string> ParseNames(string standardOutput, string engineKey)
    {
        var blocked = IsMySql(engineKey) ? MySqlSystemDatabases : IsPostgres(engineKey) ? PostgresSystemDatabases : [];
        var names = new List<string>();
        var text = (standardOutput ?? string.Empty).Replace("\r\n", "\n", StringComparison.Ordinal).Replace('\r', '\n');
        foreach (var raw in text.Split('\n'))
        {
            var name = raw.Trim();
            if (name.Length == 0)
                continue;

            if (blocked.Any(system => system.Equals(name, StringComparison.OrdinalIgnoreCase)))
                continue;

            if (names.Any(existing => existing.Equals(name, StringComparison.OrdinalIgnoreCase)))
                continue;

            names.Add(name);
        }

        names.Sort(StringComparer.OrdinalIgnoreCase);
        return names;
    }

    private static string FirstSafeLine(string error, string output, string? password)
    {
        var text = string.IsNullOrWhiteSpace(error) ? output : error;
        var line = text.Split(['\r', '\n'], StringSplitOptions.RemoveEmptyEntries).FirstOrDefault()?.Trim() ?? string.Empty;
        if (line.Length == 0)
            return string.Empty;

        if (!string.IsNullOrEmpty(password))
            line = line.Replace(password, "[redigido]", StringComparison.Ordinal);

        return line.Length > 300 ? line[..300] : line;
    }

    private static string StripInlineMysqlPassword(string command)
    {
        return System.Text.RegularExpressions.Regex.Replace(
            command,
            "\\s-p\"[^\"]*\"|\\s-p'[^']*'",
            string.Empty);
    }

    private static bool IsMySql(string engineKey)
    {
        return engineKey.Equals("mysql", StringComparison.OrdinalIgnoreCase)
            || engineKey.Equals("mariadb", StringComparison.OrdinalIgnoreCase);
    }

    private static bool IsPostgres(string engineKey)
    {
        return engineKey.Equals("postgres", StringComparison.OrdinalIgnoreCase)
            || engineKey.Equals("postgresql", StringComparison.OrdinalIgnoreCase);
    }
}
