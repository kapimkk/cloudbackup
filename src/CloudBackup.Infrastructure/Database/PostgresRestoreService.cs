using System.Globalization;
using System.IO.Compression;
using System.Text;
using CloudBackup.Domain.Abstractions;
using CloudBackup.Domain.Database;
using CloudBackup.Domain.Exceptions;
using CloudBackup.Domain.Processes;
using CloudBackup.Infrastructure.Compression;
using CloudBackup.Infrastructure.Portability;

namespace CloudBackup.Infrastructure.Database;

/// <summary>
/// Restaura backups do PostgreSQL com as ferramentas oficiais: <c>pg_restore</c> para dumps customizados
/// ou tar e <c>psql -v ON_ERROR_STOP=1</c> para SQL em texto. Banco novo é criado com
/// <c>CREATE DATABASE ... TEMPLATE template0</c> (como recomenda a documentação do pg_restore).
/// A senha vai em PGPASSWORD e os argumentos vão separados, sem passar por shell.
/// </summary>
public sealed class PostgresRestoreService(
    IProcessRunner processRunner,
    ILoggerService logger,
    PortablePaths paths,
    IConfigService configService) : IDatabaseRestoreService
{
    private static readonly string[] DumpExtensions = [".dump", ".backup", ".bak", ".tar", ".sql", ".pgdump"];
    private static readonly TimeSpan QuickTimeout = TimeSpan.FromSeconds(45);

    /// <summary>Pasta das cópias feitas antes de restaurar por cima de um banco.</summary>
    public string SafetyDirectory => Path.Combine(paths.BackupDirectory, "antes-de-restaurar");

    /// <inheritdoc />
    public DumpInspection Inspect(string path)
    {
        if (string.IsNullOrWhiteSpace(path) || !File.Exists(path))
            return new DumpInspection(DumpFormat.Unknown, [], "Arquivo não encontrado.");

        if (Path.GetExtension(path).Equals(".zip", StringComparison.OrdinalIgnoreCase))
        {
            try
            {
                var needsPassword = EncryptedZip.IsEncrypted(path);
                using var archive = ZipFile.OpenRead(path);
                var entries = archive.Entries
                    .Where(entry => entry.Length > 0 && DumpExtensions.Contains(Path.GetExtension(entry.Name), StringComparer.OrdinalIgnoreCase))
                    .Select(entry => entry.FullName)
                    .OrderBy(name => name, StringComparer.OrdinalIgnoreCase)
                    .ToList();
                return entries.Count == 0
                    ? new DumpInspection(DumpFormat.Unknown, [], "O ZIP não tem nenhum backup de banco (.dump, .backup, .tar ou .sql).")
                    : new DumpInspection(DumpFormat.Zip, entries,
                        (entries.Count == 1 ? "ZIP com 1 backup de banco." : $"ZIP com {entries.Count} backups de banco: escolha qual restaurar.")
                        + (needsPassword ? " Protegido com senha: as senhas salvas nos backups são tentadas sozinhas." : string.Empty),
                        needsPassword);
            }
            catch (InvalidDataException)
            {
                return new DumpInspection(DumpFormat.Unknown, [], "O ZIP está danificado.");
            }
        }

        var format = Detect(path);
        return new DumpInspection(format, [], Describe(format));
    }

    /// <summary>Reconhece o formato pelo conteúdo (não pela extensão).</summary>
    public static DumpFormat Detect(string path)
    {
        var head = new byte[512];
        int read;
        using (var stream = File.OpenRead(path))
            read = stream.ReadAtLeast(head, head.Length, throwOnEndOfStream: false);

        if (read >= 5 && Encoding.ASCII.GetString(head, 0, 5) == "PGDMP")
            return DumpFormat.PostgresCustom;

        if (read >= 262 && Encoding.ASCII.GetString(head, 257, 5) == "ustar")
            return DumpFormat.PostgresTar;

        if (read >= 2 && head[0] == 0x1F && head[1] == 0x8B)
            return DumpFormat.Unknown;

        var text = Encoding.UTF8.GetString(head, 0, read);
        var binary = head.Take(read).Count(value => value == 0) > 0;
        if (!binary && (text.Contains("PostgreSQL database dump", StringComparison.OrdinalIgnoreCase)
                        || Path.GetExtension(path).Equals(".sql", StringComparison.OrdinalIgnoreCase)))
        {
            return DumpFormat.PlainSql;
        }

        return DumpFormat.Unknown;
    }

    private static string Describe(DumpFormat format) => format switch
    {
        DumpFormat.PostgresCustom => "Backup customizado do PostgreSQL (pg_dump -F c): restaurado com pg_restore.",
        DumpFormat.PostgresTar => "Backup tar do PostgreSQL (pg_dump -F t): restaurado com pg_restore.",
        DumpFormat.PlainSql => "Script SQL em texto: restaurado com psql, parando no primeiro erro.",
        _ => "Formato não reconhecido. Use um backup do pg_dump (.dump, .backup, .tar ou .sql) ou o ZIP gerado pelo CloudBackup. Arquivos .gz precisam ser descompactados antes."
    };

    /// <inheritdoc />
    public async Task<IReadOnlyList<string>> ListDatabasesAsync(PostgresConnection connection, CancellationToken cancellationToken = default)
    {
        ValidateConnection(connection);
        var tools = await ToolsAsync(cancellationToken).ConfigureAwait(false);
        var result = await RunAsync(tools.Psql, connection,
            [.. Connect(connection, "postgres"), "-X", "-A", "-t", "-c",
                "SELECT datname FROM pg_database WHERE datistemplate = false AND datname <> 'postgres' ORDER BY datname;"],
            QuickTimeout, logOutput: false, cancellationToken).ConfigureAwait(false);
        if (result.ExitCode != 0 || result.TimedOut)
            throw new BackupExecutionException("Não foi possível conectar ao PostgreSQL. " + Detail(result, connection.Password, "Confira host, porta, usuário e senha."));

        return result.StandardOutput
            .Split(['\r', '\n'], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .Distinct(StringComparer.Ordinal)
            .ToList();
    }

    /// <inheritdoc />
    public async Task<DatabaseRestoreResult> RestoreAsync(
        DatabaseRestoreRequest request,
        IProgress<string>? progress = null,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        string? extractedDirectory = null;
        var created = false;
        var database = request.TargetDatabase?.Trim() ?? string.Empty;
        try
        {
            ValidateConnection(request.Connection);
            var nameProblem = DatabaseNames.Validate(database);
            if (nameProblem.Length > 0)
                return new DatabaseRestoreResult(false, nameProblem);

            if (!File.Exists(request.DumpPath))
                return new DatabaseRestoreResult(false, "O arquivo de backup não foi encontrado.");

            var tools = await ToolsAsync(cancellationToken).ConfigureAwait(false);
            var dumpPath = request.DumpPath;
            var inspection = Inspect(dumpPath);
            if (inspection.Format == DumpFormat.Zip)
            {
                var entry = request.ArchiveEntry ?? (inspection.Entries.Count == 1 ? inspection.Entries[0] : null);
                if (entry is null || !inspection.Entries.Contains(entry, StringComparer.Ordinal))
                    return new DatabaseRestoreResult(false, "Escolha qual backup de dentro do ZIP restaurar.");

                progress?.Report("Extraindo " + Path.GetFileName(entry) + " do ZIP...");
                var password = inspection.NeedsPassword
                    ? await new ZipPasswordBook(configService).ResolveAsync(request.DumpPath, request.ArchivePassword, cancellationToken).ConfigureAwait(false)
                    : null;
                (extractedDirectory, dumpPath) = ExtractEntry(request.DumpPath, entry, password, cancellationToken);
            }

            var format = Detect(dumpPath);
            if (format == DumpFormat.Unknown)
                return new DatabaseRestoreResult(false, Describe(format));

            if (format != DumpFormat.PlainSql && tools.PgRestore is null)
                return new DatabaseRestoreResult(false, "pg_restore não foi encontrado. Instale o PostgreSQL (ou só as ferramentas de cliente) ou informe a pasta do pg_dump em Configurações.");

            var connection = request.Connection;
            progress?.Report("Conectando ao PostgreSQL...");
            var exists = await DatabaseExistsAsync(tools.Psql, connection, database, cancellationToken).ConfigureAwait(false);
            if (request.CreateDatabase && exists)
                return new DatabaseRestoreResult(false, $"O banco '{database}' já existe. Escolha Banco existente para restaurar nele, ou dê outro nome.");
            if (!request.CreateDatabase && !exists)
                return new DatabaseRestoreResult(false, $"O banco '{database}' não existe nesse servidor. Escolha Criar banco novo.");

            string? safetyPath = null;
            if (!request.CreateDatabase && request.SafetyBackup)
            {
                if (tools.PgDump is null)
                    return new DatabaseRestoreResult(false, "pg_dump não foi encontrado para fazer a cópia de segurança. Informe-o em Configurações ou desmarque a cópia de segurança.");

                progress?.Report($"Guardando uma cópia do banco '{database}' antes de restaurar...");
                Directory.CreateDirectory(SafetyDirectory);
                safetyPath = Path.Combine(SafetyDirectory,
                    database + "_" + DateTime.Now.ToString("yyyyMMdd-HHmmss", CultureInfo.InvariantCulture) + ".dump");
                var dump = await RunAsync(tools.PgDump, connection,
                    [.. Connect(connection, database), "-F", "c", "-f", safetyPath],
                    timeout: null, logOutput: true, cancellationToken).ConfigureAwait(false);
                if (dump.ExitCode != 0)
                {
                    TryDelete(safetyPath);
                    return new DatabaseRestoreResult(false,
                        "A cópia de segurança do banco atual falhou, então nada foi alterado. " + Detail(dump, connection.Password, string.Empty));
                }
            }

            if (request.CreateDatabase)
            {
                progress?.Report($"Criando o banco '{database}'...");
                var create = await RunAsync(tools.Psql, connection,
                    [.. Connect(connection, "postgres"), "-X", "-v", "ON_ERROR_STOP=1", "-c",
                        "CREATE DATABASE " + DatabaseNames.Quote(database) + " TEMPLATE template0;"],
                    QuickTimeout, logOutput: true, cancellationToken).ConfigureAwait(false);
                if (create.ExitCode != 0)
                {
                    return new DatabaseRestoreResult(false,
                        $"Não foi possível criar o banco '{database}'. " + Detail(create, connection.Password, "Confira se o usuário pode criar bancos (CREATEDB)."));
                }

                created = true;
            }

            progress?.Report($"Restaurando em '{database}'... (pode demorar em bancos grandes)");
            await logger.LogInformationAsync(
                    $"Restauração iniciada: {Path.GetFileName(request.DumpPath)} → banco '{database}' ({(request.CreateDatabase ? "novo" : "existente")}).",
                    cancellationToken)
                .ConfigureAwait(false);
            var restore = format == DumpFormat.PlainSql
                ? await RunAsync(tools.Psql, connection, PlainArguments(request, connection, database, dumpPath), null, true, cancellationToken).ConfigureAwait(false)
                : await RunAsync(tools.PgRestore!, connection, RestoreArguments(request, connection, database, dumpPath), null, true, cancellationToken).ConfigureAwait(false);

            if (restore.ExitCode != 0)
            {
                var message = $"A restauração em '{database}' falhou. " + Detail(restore, connection.Password, string.Empty);
                if (request.SingleTransaction)
                    message += " Como era tudo ou nada, nenhuma alteração ficou no banco.";
                if (created)
                    message += await DropCreatedAsync(tools.Psql, connection, database).ConfigureAwait(false);
                if (safetyPath is not null)
                    message += " A cópia do banco de antes está em " + safetyPath + ".";

                await logger.LogErrorAsync(message, cancellationToken: CancellationToken.None).ConfigureAwait(false);
                return new DatabaseRestoreResult(false, message, safetyPath);
            }

            var success = $"Banco '{database}' restaurado de {Path.GetFileName(request.DumpPath)}.";
            if (safetyPath is not null)
                success += " A cópia de antes ficou em " + safetyPath + ".";
            if (!string.IsNullOrWhiteSpace(restore.StandardError) && format != DumpFormat.PlainSql && !request.SingleTransaction)
                success += " Houve avisos: veja Registros.";

            await logger.LogInformationAsync(success, cancellationToken).ConfigureAwait(false);
            return new DatabaseRestoreResult(true, success, safetyPath);
        }
        catch (OperationCanceledException)
        {
            var message = "Restauração cancelada.";
            if (created)
                message += await DropCreatedAsync(ToolsOrNull()?.Psql, request.Connection, database).ConfigureAwait(false);
            await logger.LogWarningAsync(message, CancellationToken.None).ConfigureAwait(false);
            return new DatabaseRestoreResult(false, message);
        }
        catch (BackupExecutionException exception)
        {
            await logger.LogErrorAsync("Restauração de banco: " + exception.Message, cancellationToken: CancellationToken.None).ConfigureAwait(false);
            return new DatabaseRestoreResult(false, exception.Message);
        }
        finally
        {
            if (extractedDirectory is not null)
                TryDeleteDirectory(extractedDirectory);
        }
    }

    private static List<string> RestoreArguments(DatabaseRestoreRequest request, PostgresConnection connection, string database, string dumpPath)
    {
        var arguments = Connect(connection, database);
        if (!request.CreateDatabase && request.CleanExisting)
        {
            arguments.Add("--clean");
            arguments.Add("--if-exists");
        }

        if (request.SkipOwnership)
        {
            arguments.Add("--no-owner");
            arguments.Add("--no-acl");
        }

        arguments.Add(request.SingleTransaction ? "--single-transaction" : "--exit-on-error");
        arguments.Add(dumpPath);
        return arguments;
    }

    private static List<string> PlainArguments(DatabaseRestoreRequest request, PostgresConnection connection, string database, string dumpPath)
    {
        var arguments = Connect(connection, database);
        arguments.AddRange(["-X", "-q", "-v", "ON_ERROR_STOP=1"]);
        if (request.SingleTransaction)
            arguments.Add("--single-transaction");
        arguments.AddRange(["-f", dumpPath]);
        return arguments;
    }

    private static List<string> Connect(PostgresConnection connection, string database) =>
    [
        "-h", connection.Host.Trim(),
        "-p", connection.Port.ToString(CultureInfo.InvariantCulture),
        "-U", connection.Username.Trim(),
        "-d", database,
        "-w"
    ];

    private async Task<bool> DatabaseExistsAsync(string psql, PostgresConnection connection, string database, CancellationToken cancellationToken)
    {
        // O nome já passou por DatabaseNames.Validate (sem aspas): seguro dentro de aspas simples.
        var result = await RunAsync(psql, connection,
            [.. Connect(connection, "postgres"), "-X", "-A", "-t", "-c",
                "SELECT 1 FROM pg_database WHERE datname = '" + database + "';"],
            QuickTimeout, logOutput: false, cancellationToken).ConfigureAwait(false);
        if (result.ExitCode != 0 || result.TimedOut)
            throw new BackupExecutionException("Não foi possível conectar ao PostgreSQL. " + Detail(result, connection.Password, "Confira host, porta, usuário e senha."));

        return result.StandardOutput.Trim() == "1";
    }

    private async Task<string> DropCreatedAsync(string? psql, PostgresConnection connection, string database)
    {
        if (psql is null)
            return string.Empty;

        try
        {
            var drop = await RunAsync(psql, connection,
                [.. Connect(connection, "postgres"), "-X", "-c", "DROP DATABASE IF EXISTS " + DatabaseNames.Quote(database) + ";"],
                QuickTimeout, logOutput: true, CancellationToken.None).ConfigureAwait(false);
            return drop.ExitCode == 0
                ? $" O banco '{database}', criado agora, foi removido."
                : $" O banco '{database}' foi criado agora e ficou incompleto: apague-o no pgAdmin.";
        }
        catch (BackupExecutionException)
        {
            return $" O banco '{database}' foi criado agora e ficou incompleto: apague-o no pgAdmin.";
        }
    }

    private async Task<ProcessResult> RunAsync(
        string executable,
        PostgresConnection connection,
        IReadOnlyList<string> arguments,
        TimeSpan? timeout,
        bool logOutput,
        CancellationToken cancellationToken)
    {
        var environment = new Dictionary<string, string>(StringComparer.Ordinal)
        {
            ["PGPASSWORD"] = connection.Password ?? string.Empty,
            ["PGCONNECT_TIMEOUT"] = "15"
        };

        var result = await processRunner.RunAsync(new ProcessExecution
        {
            FileName = executable,
            ArgumentList = arguments,
            EnvironmentVariables = environment,
            Timeout = timeout,
            LogCapturedOutput = logOutput
        }, cancellationToken).ConfigureAwait(false);
        cancellationToken.ThrowIfCancellationRequested();
        return result;
    }

    private sealed record Tools(string Psql, string? PgRestore, string? PgDump);

    private Tools? ToolsOrNull()
    {
        var located = DatabaseToolLocator.Locate();
        return located.PsqlPath is null ? null : new Tools(located.PsqlPath, located.PgRestorePath, located.PgDumpPath);
    }

    private async Task<Tools> ToolsAsync(CancellationToken cancellationToken)
    {
        var workspace = (await configService.LoadAsync(cancellationToken).ConfigureAwait(false)).Workspace;
        var located = DatabaseToolLocator.Locate();
        var psql = Existing(workspace.PsqlPath) ?? located.PsqlPath;
        var pgDump = Existing(workspace.PgDumpPath) ?? located.PgDumpPath;
        var restoreName = OperatingSystem.IsWindows() ? "pg_restore.exe" : "pg_restore";
        var pgRestore = new[] { pgDump, psql }
            .Select(tool => tool is null ? null : Path.GetDirectoryName(tool))
            .Where(directory => !string.IsNullOrEmpty(directory))
            .Select(directory => Path.Combine(directory!, restoreName))
            .FirstOrDefault(File.Exists) ?? located.PgRestorePath;

        if (psql is null)
            throw new BackupExecutionException("psql não foi encontrado. Instale o PostgreSQL (ou só as ferramentas de cliente) ou informe o caminho do psql em Configurações.");

        return new Tools(psql, pgRestore, pgDump);
    }

    private static string? Existing(string? configured)
    {
        if (string.IsNullOrWhiteSpace(configured))
            return null;

        var trimmed = configured.Trim().Trim('"');
        return Path.IsPathRooted(trimmed) && File.Exists(trimmed) ? trimmed : null;
    }

    private static void ValidateConnection(PostgresConnection connection)
    {
        ArgumentNullException.ThrowIfNull(connection);
        if (string.IsNullOrWhiteSpace(connection.Host))
            throw new BackupExecutionException("Informe o host do PostgreSQL.");
        if (connection.Port is < 1 or > 65535)
            throw new BackupExecutionException("A porta do PostgreSQL precisa estar entre 1 e 65535.");
        if (string.IsNullOrWhiteSpace(connection.Username))
            throw new BackupExecutionException("Informe o usuário do PostgreSQL.");
        if (connection.Host.StartsWith('-') || connection.Username.StartsWith('-'))
            throw new BackupExecutionException("Host e usuário não podem começar com '-'.");
    }

    private (string Directory, string File) ExtractEntry(string zipPath, string entryName, string? password, CancellationToken cancellationToken)
    {
        var directory = Path.Combine(paths.TempDirectory, "restauracao-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(directory);
        // Nome escolhido aqui, nunca o caminho de dentro do ZIP (evita gravar fora da pasta).
        var target = Path.Combine(directory, "backup" + Path.GetExtension(entryName).ToLowerInvariant());
        try
        {
            if (password is not null)
            {
                EncryptedZip.ExtractEntry(zipPath, entryName, target, password, cancellationToken);
                return (directory, target);
            }

            using var archive = ZipFile.OpenRead(zipPath);
            var entry = archive.GetEntry(entryName) ?? throw new BackupExecutionException("O backup escolhido não está mais no ZIP.");
            entry.ExtractToFile(target, overwrite: true);
            return (directory, target);
        }
        catch (Exception exception)
        {
            TryDeleteDirectory(directory);
            if (exception is InvalidDataException or IOException)
                throw new BackupExecutionException("Não foi possível extrair o backup do ZIP: " + exception.Message, exception);
            throw;
        }
    }

    /// <summary>Linha de erro mais útil, sem a senha.</summary>
    public static string Detail(ProcessResult result, string? password, string fallback)
    {
        ArgumentNullException.ThrowIfNull(result);
        if (result.TimedOut)
            return "O PostgreSQL não respondeu a tempo. " + fallback;

        var lines = (result.StandardError + "\n" + result.StandardOutput)
            .Split(['\r', '\n'], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        var line = lines.FirstOrDefault(text =>
                       text.Contains("FATAL", StringComparison.OrdinalIgnoreCase)
                       || text.Contains("ERRO", StringComparison.OrdinalIgnoreCase)
                       || text.Contains("ERROR", StringComparison.OrdinalIgnoreCase))
                   ?? lines.LastOrDefault()
                   ?? string.Empty;
        if (!string.IsNullOrEmpty(password))
            line = line.Replace(password, "[redigido]", StringComparison.Ordinal);
        if (line.Length > 400)
            line = line[..400] + "...";

        var hint = line.Contains("unsupported version", StringComparison.OrdinalIgnoreCase)
                   || line.Contains("versão não suportada", StringComparison.OrdinalIgnoreCase)
            ? " O backup foi feito por um PostgreSQL mais novo: use o pg_restore da mesma versão ou mais nova."
            : string.Empty;
        return (line.Length == 0 ? fallback : line + hint).Trim();
    }

    private static void TryDelete(string path)
    {
        try
        {
            if (File.Exists(path))
                File.Delete(path);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
        }
    }

    private static void TryDeleteDirectory(string path)
    {
        try
        {
            if (Directory.Exists(path))
                Directory.Delete(path, recursive: true);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
        }
    }
}
