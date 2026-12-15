using CloudBackup.Domain.Configuration;
using CloudBackup.Domain.Enums;
using CloudBackup.Domain.Exceptions;
using CloudBackup.Infrastructure.Configuration;
using CloudBackup.Tests.Support;

namespace CloudBackup.Tests.Infrastructure;

public sealed class JsonConfigServiceTests : TempWorkspace
{
    [Fact]
    public async Task EnsureDefault_creates_indented_file_and_does_not_overwrite()
    {
        var logger = new RecordingLogger();
        var service = new JsonConfigService(Paths, logger);

        await service.EnsureDefaultAsync();
        var created = await File.ReadAllTextAsync(Paths.ConfigFilePath);
        await File.WriteAllTextAsync(Paths.ConfigFilePath, created.Replace("Exemplo - arquivos locais", "Nome preservado", StringComparison.Ordinal));

        await service.EnsureDefaultAsync();
        var after = await File.ReadAllTextAsync(Paths.ConfigFilePath);

        Assert.Contains("schemaVersion", created, StringComparison.Ordinal);
        Assert.Contains("\n", created, StringComparison.Ordinal);
        Assert.Contains("\"authType\": \"ServiceAccount\"", created, StringComparison.Ordinal);
        Assert.Contains("Nome preservado", after, StringComparison.Ordinal);
        Assert.False(File.Exists(Paths.ConfigFilePath + ".tmp"));
    }

    [Fact]
    public async Task Roundtrip_keeps_password_and_portuguese_text()
    {
        var service = new JsonConfigService(Paths, new RecordingLogger());
        var config = AppConfig.CreateDefault();
        config.BackupJobs[0].Name = "Relatório diário";
        config.BackupJobs[1].DatabaseConfig!.Password = "segredo-não-logar";

        await service.SaveAsync(config);
        var loaded = await service.LoadAsync();

        Assert.Equal("Relatório diário", loaded.BackupJobs[0].Name);
        Assert.Equal("segredo-não-logar", loaded.BackupJobs[1].DatabaseConfig!.Password);
        Assert.Equal(BackupJobType.FilesAndFolders, loaded.BackupJobs[0].Type);
    }

    [Fact]
    public async Task Corrupt_file_is_not_replaced()
    {
        await File.WriteAllTextAsync(Paths.ConfigFilePath, "{ isto não é json");
        var service = new JsonConfigService(Paths, new RecordingLogger());

        var exception = await Assert.ThrowsAsync<ConfigurationException>(() => service.LoadAsync());

        Assert.Contains("não foi sobrescrito", exception.Message, StringComparison.OrdinalIgnoreCase);
        Assert.Equal("{ isto não é json", await File.ReadAllTextAsync(Paths.ConfigFilePath));
    }

    [Fact]
    public async Task Newer_schema_is_not_rewritten()
    {
        await File.WriteAllTextAsync(Paths.ConfigFilePath, """
            {
              "schemaVersion": 99,
              "googleDrive": { "authType": "ServiceAccount" },
              "schedule": { "enabled": false, "cronOrTimeExpression": "02:00", "frequency": "Daily" },
              "backupJobs": []
            }
            """);
        var service = new JsonConfigService(Paths, new RecordingLogger());

        await Assert.ThrowsAsync<ConfigurationException>(() => service.LoadAsync());

        var text = await File.ReadAllTextAsync(Paths.ConfigFilePath);
        Assert.Contains("\"schemaVersion\": 99", text, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Parallel_first_creation_leaves_a_readable_file()
    {
        var first = new JsonConfigService(Paths, new RecordingLogger());
        var second = new JsonConfigService(Paths, new RecordingLogger());

        await Task.WhenAll(first.EnsureDefaultAsync(), second.EnsureDefaultAsync());

        var loaded = await first.LoadAsync();
        Assert.Empty(loaded.Validate());
        Assert.False(Directory.EnumerateFiles(Root, "*.tmp").Any());
    }

    [Fact]
    public async Task Sample_file_loads_and_validates()
    {
        var sample = Path.Combine(Repo.Root(), "samples", "config.example.json");
        File.Copy(sample, Paths.ConfigFilePath);
        var service = new JsonConfigService(Paths, new RecordingLogger());

        var config = await service.LoadAsync();

        Assert.Empty(config.Validate());
        Assert.Equal("00000000-0000-0000-0000-000000000002", config.BackupJobs[1].Id);
        Assert.Equal("postgres", config.BackupJobs[1].DatabaseConfig!.EngineKey);
    }

    [Fact]
    public async Task Legacy_custom_frequency_is_read_as_custom_cron()
    {
        await File.WriteAllTextAsync(Paths.ConfigFilePath, """
            {
              "schemaVersion": 1,
              "googleDrive": { "authType": "ServiceAccount" },
              "schedule": { "enabled": true, "frequency": "Custom", "cronOrTimeExpression": "15 3 * * 1,5" },
              "backupJobs": []
            }
            """);
        var service = new JsonConfigService(Paths, new RecordingLogger());

        var config = await service.LoadAsync();

        Assert.Equal(ScheduleFrequency.CustomCron, config.Schedule.Frequency);
        Assert.Equal("15 3 * * 1,5", config.Schedule.CustomCronExpression);
        Assert.Empty(config.Validate());
    }

    [Fact]
    public async Task Numeric_legacy_custom_frequency_is_not_read_as_hourly()
    {
        await File.WriteAllTextAsync(Paths.ConfigFilePath, """
            {
              "schemaVersion": 1,
              "schedule": { "enabled": false, "frequency": 2, "cronOrTimeExpression": "03:30" },
              "backupJobs": []
            }
            """);
        var service = new JsonConfigService(Paths, new RecordingLogger());

        var config = await service.LoadAsync();

        Assert.Equal(ScheduleFrequency.Daily, config.Schedule.Frequency);
        Assert.Equal("03:30", config.Schedule.TimeOfDay);
    }
}
