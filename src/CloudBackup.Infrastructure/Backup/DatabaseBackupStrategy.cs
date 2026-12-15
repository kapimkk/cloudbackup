using System.Globalization;
using System.Text.RegularExpressions;
using CloudBackup.Domain.Abstractions;
using CloudBackup.Domain.Backups;
using CloudBackup.Domain.Configuration;
using CloudBackup.Domain.Database;
using CloudBackup.Domain.Enums;
using CloudBackup.Domain.Exceptions;
using CloudBackup.Domain.Processes;
using CloudBackup.Infrastructure.Database;
using CloudBackup.Infrastructure.Processes;

namespace CloudBackup.Infrastructure.Backup;

/// <summary>
/// Gera o dump com o modelo de <c>db_commands.json</c> e variáveis de ambiente para a senha.
/// </summary>
public sealed class DatabaseBackupStrategy(
    IDbCommandTemplateProvider templateProvider,
    IProcessRunner processRunner,
    ILoggerService logger,
    IDatabaseDiscoveryService discovery,
    ICompressionService compression) : IBackupStrategy
{
    /// <summary>Tempo máximo de um dump. Cancela antes se o chamador cancelar.</summary>
    public static readonly TimeSpan DefaultTimeout = TimeSpan.FromHours(6);

    private static readonly Regex InlineMysqlPassword = new(
        "\\s-p\"[^\"]*\"|\\s-p'[^']*'",
        RegexOptions.CultureInvariant,
        TimeSpan.FromSeconds(1));

    /// <inheritdoc />
    public BackupJobType SupportedType => BackupJobType.Database;

    /// <inheritdoc />
    public async Task<PreparedArtifact> PrepareSourceArtifactAsync(
        BackupJob job,
        string workingDirectory,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(job);
        var database = job.DatabaseConfig
            ?? throw new BackupExecutionException($"A tarefa '{job.Name}' não tem configuração de banco.");

        Validate(job.Name, database);
        if (string.IsNullOrWhiteSpace(workingDirectory))
            throw new BackupExecutionException("A pasta de trabalho do dump é obrigatória.");

        var template = await templateProvider.GetByEngineKeyAsync(database.EngineKey, cancellationToken).ConfigureAwait(false)
            ?? throw new BackupExecutionException(
                $"Não há modelo de comando para o motor '{database.EngineKey}' em db_commands.json.");

        if (string.IsNullOrWhiteSpace(template.CommandTemplate))
            throw new BackupExecutionException($"O modelo '{template.EngineKey}' está sem comando.");

        var databases = await ResolveDatabasesAsync(job.Name, database, cancellationToken).ConfigureAwait(false);
        Directory.CreateDirectory(workingDirectory);
        var extension = string.IsNullOrWhiteSpace(template.DefaultExtension) ? ".bin" : template.DefaultExtension;
        var stamp = DateTimeOffset.Now;
        var dumps = new List<string>();
        var notices = new List<string>();

        foreach (var name in databases)
        {
            cancellationToken.ThrowIfCancellationRequested();
            try
            {
                dumps.Add(await DumpOneAsync(job, database, template, name, workingDirectory, extension, stamp, cancellationToken)
                    .ConfigureAwait(false));
            }
            catch (OperationCanceledException)
            {
                throw;
            }
            catch (Exception exception)
            {
                var detail = exception.Message;
                if (!string.IsNullOrEmpty(database.Password))
                    detail = detail.Replace(database.Password, "[redigido]", StringComparison.Ordinal);

                var notice = $"O banco '{name}' da tarefa '{job.Name}' não entrou no backup. Motivo: {detail}";
                notices.Add(notice);
                await logger.LogWarningAsync(notice, cancellationToken).ConfigureAwait(false);
            }
        }

        if (dumps.Count == 0)
        {
            var reason = notices.Count == 0
                ? $"A tarefa '{job.Name}' não gerou dump."
                : $"A tarefa '{job.Name}' não gerou dump. " + string.Join(" ", notices);
            throw new BackupExecutionException(reason);
        }

        var warning = notices.Count == 0 ? null : string.Join(" ", notices);
        if (dumps.Count == 1 && !job.CompressToZip)
            return new PreparedArtifact(dumps[0], warning);

        var zipPath = Path.Combine(workingDirectory, ArtifactNames.Create(job.Name, stamp, ".zip"));
        await logger.LogInformationAsync(
                $"Compactando {dumps.Count.ToString(CultureInfo.InvariantCulture)} dump(s) da tarefa '{job.Name}'.",
                cancellationToken)
            .ConfigureAwait(false);
        var archive = await compression.CompressAsync(dumps, zipPath, progress: null, cancellationToken).ConfigureAwait(false);
        return new PreparedArtifact(archive, warning);
    }

    private async Task<IReadOnlyList<string>> ResolveDatabasesAsync(
        string jobName,
        DatabaseConfig database,
        CancellationToken cancellationToken)
    {
        if (database.BackupAllDatabases)
        {
            var discovered = await discovery.FetchAvailableDatabasesAsync(database, cancellationToken).ConfigureAwait(false);
            if (discovered.Count == 0)
                throw new BackupExecutionException($"A tarefa '{jobName}' não encontrou bancos de usuário no servidor.");

            await logger.LogInformationAsync(
                    $"Tarefa '{jobName}': {discovered.Count.ToString(CultureInfo.InvariantCulture)} banco(s) descoberto(s).",
                    cancellationToken)
                .ConfigureAwait(false);
            return discovered;
        }

        if (database.SelectedDatabases.Count == 0)
            throw new BackupExecutionException($"A tarefa '{jobName}' não tem banco selecionado.");

        return database.SelectedDatabases;
    }

    private async Task<string> DumpOneAsync(
        BackupJob job,
        DatabaseConfig database,
        DbCommandTemplate template,
        string databaseName,
        string workingDirectory,
        string extension,
        DateTimeOffset stamp,
        CancellationToken cancellationToken)
    {
        var outputPath = Path.Combine(workingDirectory, ArtifactNames.Create(databaseName, stamp, extension));
        var values = new Dictionary<string, string>(StringComparer.Ordinal)
        {
            ["{host}"] = database.Host.Trim(),
            ["{port}"] = database.Port.ToString(CultureInfo.InvariantCulture),
            ["{user}"] = database.Username?.Trim() ?? string.Empty,
            ["{password}"] = database.Password ?? string.Empty,
            ["{database}"] = databaseName,
            ["{output}"] = outputPath
        };

        var command = PlaceholderInterpolator.Apply(template.CommandTemplate, values, escapeForCommandLine: true);
        if (!string.IsNullOrWhiteSpace(database.ExtraArgs))
            command += " " + database.ExtraArgs.Trim();

        var environment = BuildEnvironment(template, values);
        if (IsMySql(database.EngineKey))
        {
            environment["MYSQL_PWD"] = database.Password ?? string.Empty;
            command = StripInlineMysqlPassword(command);
        }
        else if (IsPostgres(database.EngineKey) && !environment.ContainsKey("PGPASSWORD"))
        {
            environment["PGPASSWORD"] = database.Password ?? string.Empty;
        }

        var parsed = CommandLineParser.Parse(command);
        parsed = parsed with { FileName = DatabaseToolLocator.ResolveExecutable(parsed.FileName) };
        await logger.LogInformationAsync(
                $"Dump '{template.EngineKey}' do banco '{databaseName}' na tarefa '{job.Name}' iniciado.",
                cancellationToken)
            .ConfigureAwait(false);

        var result = await processRunner.RunAsync(
                new ProcessExecution
                {
                    FileName = parsed.FileName,
                    Arguments = parsed.Arguments,
                    WorkingDirectory = workingDirectory,
                    EnvironmentVariables = environment,
                    LogCapturedOutput = false,
                    Timeout = DefaultTimeout
                },
                cancellationToken)
            .ConfigureAwait(false);

        if (result.TimedOut)
            throw new BackupExecutionException($"O processo {parsed.FileName} excedeu o tempo limite de dump.");

        if (result.ExitCode != 0)
        {
            throw new BackupExecutionException(
                $"O processo {parsed.FileName} encerrou com código {result.ExitCode.ToString(CultureInfo.InvariantCulture)}.");
        }

        if (!File.Exists(outputPath))
            throw new BackupExecutionException($"O arquivo de dump não foi gerado: {outputPath}");

        var length = new FileInfo(outputPath).Length;
        if (length <= 0)
            throw new BackupExecutionException($"O arquivo de dump foi gerado vazio: {outputPath}");

        await logger.LogInformationAsync(
                $"Dump concluído: {outputPath} ({length.ToString(CultureInfo.InvariantCulture)} bytes).",
                cancellationToken)
            .ConfigureAwait(false);
        return outputPath;
    }

    private static void Validate(string jobName, DatabaseConfig database)
    {
        if (string.IsNullOrWhiteSpace(database.EngineKey))
            throw new BackupExecutionException($"A tarefa '{jobName}' não informa o motor do banco.");

        if (string.IsNullOrWhiteSpace(database.Host))
            throw new BackupExecutionException($"A tarefa '{jobName}' não informa o host do banco.");

        database.Normalize();

        if (database.Port is < 1 or > 65535)
            throw new BackupExecutionException($"A tarefa '{jobName}' tem uma porta de banco inválida.");

        if (!database.BackupAllDatabases && database.SelectedDatabases.Count == 0)
            throw new BackupExecutionException($"A tarefa '{jobName}' não informa nenhum banco.");

        if (string.IsNullOrWhiteSpace(database.Username))
            throw new BackupExecutionException($"A tarefa '{jobName}' não informa o usuário do banco.");
    }

    private static Dictionary<string, string> BuildEnvironment(
        DbCommandTemplate template,
        IReadOnlyDictionary<string, string> values)
    {
        var environment = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var variable in template.EnvironmentVariables ?? [])
        {
            if (variable is null || string.IsNullOrWhiteSpace(variable.Name))
                continue;

            var value = PlaceholderInterpolator.Apply(variable.ValueTemplate ?? string.Empty, values, escapeForCommandLine: false);
            environment[variable.Name.Trim()] = value;
        }

        return environment;
    }

    private static string StripInlineMysqlPassword(string command)
    {
        try
        {
            return InlineMysqlPassword.Replace(command, string.Empty);
        }
        catch (RegexMatchTimeoutException)
        {
            throw new BackupExecutionException("Não foi possível montar o comando do MySQL com segurança.");
        }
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
