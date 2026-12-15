using CloudBackup.Domain.Configuration;
using CloudBackup.Domain.Database;
using CloudBackup.Domain.Exceptions;
using CloudBackup.Domain.Processes;
using CloudBackup.Infrastructure.Database;
using CloudBackup.Tests.Support;

namespace CloudBackup.Tests.Infrastructure;

public class DatabaseDiscoveryServiceTests
{
    [Fact]
    public async Task Postgres_list_drops_system_databases_and_keeps_the_password_out_of_the_command()
    {
        var runner = new ScriptedProcessRunner
        {
            Handle = _ => ProcessResult.Completed(0, "erp\r\npostgres\r\n\r\nloja\r\ntemplate0\n", string.Empty)
        };
        var service = new DatabaseDiscoveryService(new InMemoryTemplateProvider(), runner);

        var names = await service.FetchAvailableDatabasesAsync(Connection("postgres", "segredo"));

        Assert.Equal(["erp", "loja"], names);
        var call = Assert.Single(runner.Calls);
        Assert.Equal("psql", Path.GetFileNameWithoutExtension(call.FileName));
        Assert.DoesNotContain("segredo", call.Arguments, StringComparison.Ordinal);
        Assert.Equal("segredo", call.EnvironmentVariables["PGPASSWORD"]);
    }

    [Fact]
    public async Task Mysql_list_drops_the_system_schemas()
    {
        var runner = new ScriptedProcessRunner
        {
            Handle = _ => ProcessResult.Completed(0, "information_schema\nmysql\nperformance_schema\nsys\nloja\n", string.Empty)
        };
        var service = new DatabaseDiscoveryService(new InMemoryTemplateProvider(), runner);

        var names = await service.FetchAvailableDatabasesAsync(Connection("mysql", "segredo"));

        Assert.Equal(["loja"], names);
        Assert.Equal("segredo", runner.Calls[0].EnvironmentVariables["MYSQL_PWD"]);
        Assert.DoesNotContain("segredo", runner.Calls[0].Arguments, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Failed_login_does_not_repeat_the_password()
    {
        var runner = new ScriptedProcessRunner
        {
            Handle = _ => ProcessResult.Completed(2, string.Empty, "password authentication failed for segredo")
        };
        var service = new DatabaseDiscoveryService(new InMemoryTemplateProvider(), runner);

        var exception = await Assert.ThrowsAsync<BackupExecutionException>(() =>
            service.FetchAvailableDatabasesAsync(Connection("postgres", "segredo")));

        Assert.DoesNotContain("segredo", exception.Message, StringComparison.Ordinal);
        Assert.Contains("[redigido]", exception.Message, StringComparison.Ordinal);
    }

    private static DatabaseConfig Connection(string engine, string password)
    {
        return new DatabaseConfig
        {
            EngineKey = engine,
            Host = "localhost",
            Port = engine == "mysql" ? 3306 : 5432,
            Username = "usuario",
            Password = password
        };
    }
}
