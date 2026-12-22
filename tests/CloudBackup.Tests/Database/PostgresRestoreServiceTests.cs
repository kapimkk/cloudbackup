using System.IO.Compression;
using System.Text;
using CloudBackup.Domain.Database;
using CloudBackup.Domain.Processes;
using CloudBackup.Infrastructure.Database;
using CloudBackup.Tests.Support;

namespace CloudBackup.Tests.Database;

public sealed class PostgresRestoreServiceTests : TempWorkspace
{
    private readonly ScriptedProcessRunner _runner = new();
    private readonly InMemoryConfigService _config = new();
    private readonly string _psql;
    private readonly string _pgDump;
    private readonly string _pgRestore;

    public PostgresRestoreServiceTests()
    {
        var bin = Path.Combine(Root, "pgbin");
        Directory.CreateDirectory(bin);
        var suffix = OperatingSystem.IsWindows() ? ".exe" : string.Empty;
        _psql = Path.Combine(bin, "psql" + suffix);
        _pgDump = Path.Combine(bin, "pg_dump" + suffix);
        _pgRestore = Path.Combine(bin, "pg_restore" + suffix);
        foreach (var tool in new[] { _psql, _pgDump, _pgRestore })
            File.WriteAllText(tool, "falso");
        _config.Config.Workspace.PsqlPath = _psql;
        _config.Config.Workspace.PgDumpPath = _pgDump;
    }

    private PostgresRestoreService Service() => new(_runner, new RecordingLogger(), Paths, _config);

    private static readonly PostgresConnection Server = new("localhost", 5432, "postgres", "S3gred0!");

    private string CustomDump(string name = "vendas.dump")
    {
        var path = Path.Combine(Root, name);
        File.WriteAllBytes(path, [.. Encoding.ASCII.GetBytes("PGDMP"), 1, 14, 0, 4, 8, 8, 1]);
        return path;
    }

    private void ExistingDatabases(params string[] names) =>
        _runner.Handle = execution =>
        {
            var sql = execution.ArgumentList!.LastOrDefault() ?? string.Empty;
            if (sql.StartsWith("SELECT 1 FROM pg_database", StringComparison.Ordinal))
                return ProcessResult.Completed(0, names.Any(name => sql.Contains("'" + name + "'", StringComparison.Ordinal)) ? "1\n" : string.Empty);
            return ProcessResult.Completed(0);
        };

    [Fact]
    public void Recognizes_custom_tar_plain_and_zip_files()
    {
        var service = Service();
        Assert.Equal(DumpFormat.PostgresCustom, service.Inspect(CustomDump()).Format);

        var tar = Path.Combine(Root, "b.tar");
        var bytes = new byte[600];
        Encoding.ASCII.GetBytes("ustar").CopyTo(bytes, 257);
        File.WriteAllBytes(tar, bytes);
        Assert.Equal(DumpFormat.PostgresTar, service.Inspect(tar).Format);

        var sql = Path.Combine(Root, "c.txt");
        File.WriteAllText(sql, "--\n-- PostgreSQL database dump\n--\nSET x = 1;");
        Assert.Equal(DumpFormat.PlainSql, service.Inspect(sql).Format);

        var zip = Path.Combine(Root, "tarefa.zip");
        using (var archive = ZipFile.Open(zip, ZipArchiveMode.Create))
        {
            archive.CreateEntryFromFile(CustomDump("a.dump"), "fto.dump");
            archive.CreateEntryFromFile(CustomDump("b.dump"), "imperial.dump");
            archive.CreateEntry("leia.txt");
        }

        var inspection = service.Inspect(zip);
        Assert.Equal(DumpFormat.Zip, inspection.Format);
        Assert.Equal(["fto.dump", "imperial.dump"], inspection.Entries);

        var random = Path.Combine(Root, "foto.jpg");
        File.WriteAllBytes(random, [0xFF, 0xD8, 0, 0, 1]);
        Assert.Equal(DumpFormat.Unknown, service.Inspect(random).Format);
    }

    [Fact]
    public async Task New_database_is_created_from_template0_and_restored_without_owner()
    {
        ExistingDatabases("outro");
        var result = await Service().RestoreAsync(new DatabaseRestoreRequest
        {
            Connection = Server,
            DumpPath = CustomDump(),
            TargetDatabase = "vendas_teste",
            CreateDatabase = true
        });

        Assert.True(result.Succeeded, result.Message);
        var create = _runner.Calls.Single(call => call.ArgumentList!.Any(arg => arg.StartsWith("CREATE DATABASE", StringComparison.Ordinal)));
        Assert.Contains("CREATE DATABASE \"vendas_teste\" TEMPLATE template0;", create.ArgumentList!);
        var restore = _runner.Calls.Single(call => call.FileName == _pgRestore);
        Assert.Contains("--no-owner", restore.ArgumentList!);
        Assert.Contains("--single-transaction", restore.ArgumentList!);
        Assert.DoesNotContain("--clean", restore.ArgumentList!);
        Assert.DoesNotContain(_runner.Calls, call => call.FileName == _pgDump);
        Assert.All(_runner.Calls, call =>
        {
            Assert.DoesNotContain(call.ArgumentList!, arg => arg.Contains("S3gred0!", StringComparison.Ordinal));
            Assert.Equal("S3gred0!", call.EnvironmentVariables["PGPASSWORD"]);
        });
    }

    [Fact]
    public async Task Existing_database_gets_a_safety_copy_first_and_is_cleaned()
    {
        ExistingDatabases("vendas");
        var result = await Service().RestoreAsync(new DatabaseRestoreRequest
        {
            Connection = Server,
            DumpPath = CustomDump(),
            TargetDatabase = "vendas"
        });

        Assert.True(result.Succeeded, result.Message);
        Assert.NotNull(result.SafetyBackupPath);
        var order = _runner.Calls.Select(call => Path.GetFileNameWithoutExtension(call.FileName)).ToList();
        Assert.True(order.IndexOf("pg_dump") < order.IndexOf("pg_restore"));
        var restore = _runner.Calls.Single(call => call.FileName == _pgRestore);
        Assert.Contains("--clean", restore.ArgumentList!);
        Assert.Contains("--if-exists", restore.ArgumentList!);
        Assert.DoesNotContain(_runner.Calls, call => call.ArgumentList!.Any(arg => arg.StartsWith("CREATE DATABASE", StringComparison.Ordinal)));
    }

    [Fact]
    public async Task Safety_copy_failure_stops_before_touching_the_database()
    {
        ExistingDatabases("vendas");
        var previous = _runner.Handle;
        _runner.Handle = execution => execution.FileName == _pgDump
            ? ProcessResult.Completed(1, string.Empty, "pg_dump: erro: permissão negada")
            : previous(execution);

        var result = await Service().RestoreAsync(new DatabaseRestoreRequest
        {
            Connection = Server,
            DumpPath = CustomDump(),
            TargetDatabase = "vendas"
        });

        Assert.False(result.Succeeded);
        Assert.Contains("nada foi alterado", result.Message, StringComparison.Ordinal);
        Assert.DoesNotContain(_runner.Calls, call => call.FileName == _pgRestore);
    }

    [Fact]
    public async Task Failed_restore_into_a_new_database_removes_it_and_hides_the_password()
    {
        ExistingDatabases();
        var previous = _runner.Handle;
        _runner.Handle = execution => execution.FileName == _pgRestore
            ? ProcessResult.Completed(1, string.Empty, "pg_restore: error: could not connect, password S3gred0! rejected")
            : previous(execution);

        var result = await Service().RestoreAsync(new DatabaseRestoreRequest
        {
            Connection = Server,
            DumpPath = CustomDump(),
            TargetDatabase = "novo",
            CreateDatabase = true
        });

        Assert.False(result.Succeeded);
        Assert.DoesNotContain("S3gred0!", result.Message, StringComparison.Ordinal);
        Assert.Contains("foi removido", result.Message, StringComparison.Ordinal);
        Assert.Contains(_runner.Calls, call => call.ArgumentList!.Contains("DROP DATABASE IF EXISTS \"novo\";"));
    }

    [Fact]
    public async Task Refuses_existing_name_for_new_database_and_missing_name_for_existing()
    {
        ExistingDatabases("vendas");
        var service = Service();

        var duplicate = await service.RestoreAsync(new DatabaseRestoreRequest
        {
            Connection = Server, DumpPath = CustomDump(), TargetDatabase = "vendas", CreateDatabase = true
        });
        Assert.False(duplicate.Succeeded);
        Assert.Contains("já existe", duplicate.Message, StringComparison.Ordinal);

        var missing = await service.RestoreAsync(new DatabaseRestoreRequest
        {
            Connection = Server, DumpPath = CustomDump(), TargetDatabase = "naoexiste"
        });
        Assert.False(missing.Succeeded);
        Assert.Contains("não existe", missing.Message, StringComparison.Ordinal);
        Assert.DoesNotContain(_runner.Calls, call => call.FileName == _pgRestore);
    }

    [Fact]
    public async Task Plain_sql_uses_psql_and_stops_on_first_error()
    {
        ExistingDatabases();
        var sql = Path.Combine(Root, "dados.sql");
        File.WriteAllText(sql, "-- PostgreSQL database dump\nCREATE TABLE t (id int);");

        var result = await Service().RestoreAsync(new DatabaseRestoreRequest
        {
            Connection = Server, DumpPath = sql, TargetDatabase = "dados", CreateDatabase = true
        });

        Assert.True(result.Succeeded, result.Message);
        var restore = _runner.Calls.Last();
        Assert.Equal(_psql, restore.FileName);
        Assert.Contains("ON_ERROR_STOP=1", restore.ArgumentList!);
        Assert.Contains(sql, restore.ArgumentList!);
    }

    [Fact]
    public async Task Dump_inside_zip_is_extracted_to_a_temporary_file_and_cleaned_up()
    {
        ExistingDatabases();
        var zip = Path.Combine(Root, "tarefa.zip");
        using (var archive = ZipFile.Open(zip, ZipArchiveMode.Create))
        {
            archive.CreateEntryFromFile(CustomDump("x.dump"), "../../fora.dump");
            archive.CreateEntryFromFile(CustomDump("y.dump"), "imperial.dump");
        }

        var noChoice = await Service().RestoreAsync(new DatabaseRestoreRequest
        {
            Connection = Server, DumpPath = zip, TargetDatabase = "imperial", CreateDatabase = true
        });
        Assert.False(noChoice.Succeeded);

        var result = await Service().RestoreAsync(new DatabaseRestoreRequest
        {
            Connection = Server, DumpPath = zip, ArchiveEntry = "../../fora.dump", TargetDatabase = "imperial", CreateDatabase = true
        });

        Assert.True(result.Succeeded, result.Message);
        var restored = _runner.Calls.Single(call => call.FileName == _pgRestore).ArgumentList!.Last();
        Assert.StartsWith(Path.GetFullPath(Paths.TempDirectory), Path.GetFullPath(restored), StringComparison.OrdinalIgnoreCase);
        Assert.False(File.Exists(restored));
        Assert.False(File.Exists(Path.Combine(Root, "..", "fora.dump")));
    }

    [Theory]
    [InlineData("vendas_2026", "")]
    [InlineData("loja-nova", "")]
    [InlineData("", "Informe")]
    [InlineData("1banco", "começando")]
    [InlineData("nome\"; DROP DATABASE x; --", "Use só")]
    [InlineData("postgres", "sistema")]
    [InlineData("template1", "sistema")]
    public void Database_names_are_validated(string name, string problem)
    {
        var result = DatabaseNames.Validate(name);
        if (problem.Length == 0)
            Assert.Equal(string.Empty, result);
        else
            Assert.Contains(problem, result, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("Vendas Loja 2026-12-17.dump", "vendas_loja_2026_12_17")]
    [InlineData("2026_backup.sql", "db_2026_backup")]
    [InlineData("Ação.dump", "acao")]
    [InlineData("---.dump", "restaurado")]
    public void Suggests_a_valid_name_from_the_file(string file, string expected)
    {
        Assert.Equal(expected, DatabaseNames.Suggest(file));
    }

    [Fact]
    public async Task Zip_with_password_needs_the_right_password_before_touching_the_server()
    {
        var zip = await new CloudBackup.Infrastructure.Compression.ArchiveProtector(new RecordingLogger()).ProtectAsync(CustomDump(), "frase longa 123");
        var service = Service();
        var inspection = service.Inspect(zip);
        Assert.True(inspection.NeedsPassword);
        DatabaseRestoreRequest Request(string password) => new()
        {
            Connection = Server, DumpPath = zip, ArchiveEntry = inspection.Entries[0], TargetDatabase = "novo", CreateDatabase = true, ArchivePassword = password
        };

        Assert.False((await service.RestoreAsync(Request("senha errada 999"))).Succeeded);
        Assert.Empty(_runner.Calls);

        ExistingDatabases();
        var result = await service.RestoreAsync(Request("frase longa 123"));
        Assert.True(result.Succeeded, result.Message);
        Assert.Empty(Directory.GetDirectories(Paths.TempDirectory));
    }
}
