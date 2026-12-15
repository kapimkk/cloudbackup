using CloudBackup.Domain.Database;
using CloudBackup.Infrastructure.Database;
using CloudBackup.Tests.Support;

namespace CloudBackup.Tests.Infrastructure;

public sealed class JsonDbCommandProviderTests : TempWorkspace
{
    [Fact]
    public async Task Default_catalog_contains_the_specified_commands()
    {
        var provider = new JsonDbCommandProvider(Paths, new RecordingLogger());

        await provider.EnsureDefaultAsync();
        var templates = await provider.GetAllAsync();
        var postgres = await provider.GetByEngineKeyAsync("POSTGRES");
        var mysql = await provider.GetByEngineKeyAsync("mysql");

        Assert.Equal(2, templates.Count);
        Assert.NotNull(postgres);
        Assert.NotNull(mysql);
        Assert.Equal(DbCommandCatalog.PostgresCommand, postgres.CommandTemplate);
        Assert.Equal(DbCommandCatalog.PostgresDiscoveryCommand, postgres.DiscoveryCommandTemplate);
        Assert.Equal(DbCommandCatalog.MySqlCommand, mysql.CommandTemplate);
        Assert.Equal(DbCommandCatalog.MySqlDiscoveryCommand, mysql.DiscoveryCommandTemplate);
        Assert.Contains(postgres.EnvironmentVariables, variable => variable.Name == "PGPASSWORD");
        Assert.Contains(mysql.EnvironmentVariables, variable => variable.Name == "MYSQL_PWD" && variable.ValueTemplate == "{password}");
        Assert.False(postgres.IncludesPasswordInArguments);
        Assert.False(mysql.IncludesPasswordInArguments);
        Assert.DoesNotContain("-p\"{password}\"", mysql.CommandTemplate, StringComparison.Ordinal);
        Assert.Equal(".dump", postgres.DefaultExtension);
        Assert.Equal(".sql", mysql.DefaultExtension);
    }

    [Fact]
    public async Task Existing_catalog_is_not_overwritten()
    {
        var provider = new JsonDbCommandProvider(Paths, new RecordingLogger());
        await provider.EnsureDefaultAsync();
        await File.WriteAllTextAsync(Paths.DbCommandsFilePath, await File.ReadAllTextAsync(Paths.DbCommandsFilePath) + "\n");
        var before = await File.ReadAllTextAsync(Paths.DbCommandsFilePath);

        await provider.EnsureDefaultAsync();

        Assert.Equal(before, await File.ReadAllTextAsync(Paths.DbCommandsFilePath));
    }

    [Fact]
    public async Task Sample_catalog_matches_the_default_commands()
    {
        var sample = Path.Combine(Repo.Root(), "samples", "db_commands.example.json");
        File.Copy(sample, Paths.DbCommandsFilePath);
        var provider = new JsonDbCommandProvider(Paths, new RecordingLogger());

        var postgres = await provider.GetByEngineKeyAsync("postgres");

        Assert.NotNull(postgres);
        Assert.Equal(DbCommandCatalog.PostgresCommand, postgres.CommandTemplate);
        Assert.Equal(DbCommandCatalog.PostgresDiscoveryCommand, postgres.DiscoveryCommandTemplate);
    }

    [Fact]
    public async Task Missing_discovery_command_is_filled_without_replacing_the_dump()
    {
        await File.WriteAllTextAsync(Paths.DbCommandsFilePath, """
            {
              "schemaVersion": 1,
              "commands": [
                {
                  "engineKey": "postgres",
                  "displayName": "PostgreSQL",
                  "commandTemplate": "pg_dump -h {host} {database}",
                  "defaultExtension": ".dump"
                }
              ]
            }
            """);
        var provider = new JsonDbCommandProvider(Paths, new RecordingLogger());

        var postgres = await provider.GetByEngineKeyAsync("postgres");
        var saved = await File.ReadAllTextAsync(Paths.DbCommandsFilePath);

        Assert.NotNull(postgres);
        Assert.Equal("pg_dump -h {host} {database}", postgres.CommandTemplate);
        Assert.Equal(DbCommandCatalog.PostgresDiscoveryCommand, postgres.DiscoveryCommandTemplate);
        Assert.Contains("discoveryCommandTemplate", saved, StringComparison.Ordinal);
        Assert.Contains("pg_dump -h {host} {database}", saved, StringComparison.Ordinal);
    }
}
