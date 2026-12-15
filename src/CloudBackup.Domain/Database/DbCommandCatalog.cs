namespace CloudBackup.Domain.Database;

/// <summary>
/// Catálogo gravado em <c>db_commands.json</c>.
/// </summary>
public sealed class DbCommandCatalog
{
    /// <summary>Comando padrão do PostgreSQL. A senha vai em PGPASSWORD.</summary>
    public const string PostgresCommand =
        "pg_dump -h {host} -p {port} -U {user} -F c -b -v -f \"{output}\" {database}";

    /// <summary>
    /// Comando padrão do MySQL. A senha vai em MYSQL_PWD, fora da lista de processos.
    /// </summary>
    public const string MySqlCommand =
        "mysqldump -h {host} -P {port} -u {user} {database} --result-file=\"{output}\"";

    /// <summary>Lista os bancos de usuário do PostgreSQL. A senha vai em PGPASSWORD.</summary>
    public const string PostgresDiscoveryCommand =
        "psql -h {host} -p {port} -U {user} -d postgres -Atc \"SELECT datname FROM pg_database WHERE datistemplate = false AND datname <> 'postgres' ORDER BY datname;\"";

    /// <summary>Lista os bancos do MySQL. A senha vai em MYSQL_PWD. Os esquemas de sistema são filtrados depois.</summary>
    public const string MySqlDiscoveryCommand =
        "mysql -h {host} -P {port} -u {user} -N -B -e \"SHOW DATABASES;\"";

    /// <summary>Versão de esquema compreendida por esta fase.</summary>
    public const int CurrentSchemaVersion = 1;

    /// <summary>Versão gravada no arquivo.</summary>
    public int SchemaVersion { get; set; } = CurrentSchemaVersion;

    /// <summary>Modelos disponíveis.</summary>
    public List<DbCommandTemplate> Commands { get; set; } = [];

    /// <summary>
    /// Catálogo criado na primeira execução, com PostgreSQL e MySQL.
    /// </summary>
    public static DbCommandCatalog CreateDefault()
    {
        return new DbCommandCatalog
        {
            SchemaVersion = CurrentSchemaVersion,
            Commands =
            [
                new DbCommandTemplate
                {
                    EngineKey = "postgres",
                    DisplayName = "PostgreSQL",
                    CommandTemplate = PostgresCommand,
                    DiscoveryCommandTemplate = PostgresDiscoveryCommand,
                    DefaultExtension = ".dump",
                    IncludesPasswordInArguments = false,
                    Description = "Dump customizado do PostgreSQL. A senha deve ir em PGPASSWORD, não na linha de comando.",
                    EnvironmentVariables =
                    [
                        new CommandEnvironmentVariable
                        {
                            Name = "PGPASSWORD",
                            ValueTemplate = "{password}",
                            Description = "Evita expor a senha nos argumentos do processo."
                        }
                    ],
                    Placeholders = CreatePlaceholders()
                },
                new DbCommandTemplate
                {
                    EngineKey = "mysql",
                    DisplayName = "MySQL / MariaDB",
                    CommandTemplate = MySqlCommand,
                    DiscoveryCommandTemplate = MySqlDiscoveryCommand,
                    DefaultExtension = ".sql",
                    IncludesPasswordInArguments = false,
                    Description = "Dump lógico do MySQL. A senha deve ir em MYSQL_PWD, não na linha de comando.",
                    EnvironmentVariables =
                    [
                        new CommandEnvironmentVariable
                        {
                            Name = "MYSQL_PWD",
                            ValueTemplate = "{password}",
                            Description = "Evita expor a senha nos argumentos do processo."
                        }
                    ],
                    Placeholders = CreatePlaceholders()
                }
            ]
        };
    }

    /// <summary>
    /// Completa coleções nulas depois da leitura. Não grava o arquivo.
    /// </summary>
    public void Normalize()
    {
        if (SchemaVersion == 0)
            SchemaVersion = CurrentSchemaVersion;

        Commands = Commands?.Where(command => command is not null).ToList() ?? [];
        foreach (var command in Commands)
        {
            command.EngineKey ??= string.Empty;
            command.DisplayName ??= string.Empty;
            command.CommandTemplate ??= string.Empty;
            command.DiscoveryCommandTemplate ??= string.Empty;
            command.DefaultExtension ??= string.Empty;
            command.Description ??= string.Empty;
            command.EnvironmentVariables = command.EnvironmentVariables?
                .Where(variable => variable is not null)
                .ToList() ?? [];
            command.Placeholders = command.Placeholders?
                .Where(placeholder => placeholder is not null)
                .ToList() ?? [];

            foreach (var variable in command.EnvironmentVariables)
            {
                variable.Name ??= string.Empty;
                variable.ValueTemplate ??= string.Empty;
                variable.Description ??= string.Empty;
            }
        }
    }

    /// <summary>
    /// Regras para aceitar um catálogo lido do disco.
    /// </summary>
    public IReadOnlyList<string> Validate()
    {
        var errors = new List<string>();

        if (SchemaVersion <= 0)
            errors.Add("A versão do esquema dos modelos de banco deve ser maior que zero.");

        if (SchemaVersion > CurrentSchemaVersion)
        {
            errors.Add(
                $"A versão do esquema dos modelos ({SchemaVersion}) é mais nova do que esta aplicação suporta ({CurrentSchemaVersion}).");
        }

        if (Commands is null)
        {
            errors.Add("A lista de modelos de banco é obrigatória.");
            return errors;
        }

        var keys = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var command in Commands)
        {
            if (command is null)
            {
                errors.Add("A lista de modelos contém um item nulo.");
                continue;
            }

            if (string.IsNullOrWhiteSpace(command.EngineKey))
            {
                errors.Add("Todo modelo de banco precisa de uma chave (engineKey).");
            }
            else if (!keys.Add(command.EngineKey.Trim()))
            {
                errors.Add($"A chave de motor '{command.EngineKey}' está duplicada.");
            }

            if (string.IsNullOrWhiteSpace(command.CommandTemplate))
                errors.Add($"O modelo '{command.EngineKey}' precisa de um comando.");

            if (string.IsNullOrWhiteSpace(command.DefaultExtension) || !command.DefaultExtension.StartsWith('.'))
                errors.Add($"O modelo '{command.EngineKey}' precisa de uma extensão padrão iniciada por ponto.");

            foreach (var variable in command.EnvironmentVariables ?? [])
            {
                if (variable is null || string.IsNullOrWhiteSpace(variable.Name))
                    errors.Add($"O modelo '{command.EngineKey}' tem uma variável de ambiente sem nome.");
            }
        }

        return errors;
    }

    /// <summary>
    /// Preenche o comando de descoberta dos motores conhecidos quando o arquivo antigo não tem o campo.
    /// Não altera o comando de dump já gravado.
    /// </summary>
    public bool MergeMissingDiscoveryTemplates()
    {
        var defaults = CreateDefault().Commands;
        var changed = false;
        foreach (var command in Commands)
        {
            if (command is null || !string.IsNullOrWhiteSpace(command.DiscoveryCommandTemplate))
                continue;

            var fallback = defaults.FirstOrDefault(candidate =>
                string.Equals(candidate.EngineKey, command.EngineKey?.Trim(), StringComparison.OrdinalIgnoreCase));
            if (fallback is null || string.IsNullOrWhiteSpace(fallback.DiscoveryCommandTemplate))
                continue;

            command.DiscoveryCommandTemplate = fallback.DiscoveryCommandTemplate;
            changed = true;
        }

        return changed;
    }

    private static List<string> CreatePlaceholders()
    {
        return ["{host}", "{port}", "{user}", "{password}", "{database}", "{output}"];
    }
}
