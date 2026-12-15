using CloudBackup.Domain.Configuration;
using CloudBackup.Domain.Enums;

namespace CloudBackup.Tests.Configuration;

public class AppConfigTests
{
    [Fact]
    public void Default_configuration_is_valid()
    {
        var config = AppConfig.CreateDefault();

        var errors = config.Validate();

        Assert.Empty(errors);
        Assert.Equal(2, config.BackupJobs.Count);
        Assert.All(config.BackupJobs, job => Assert.False(job.IsEnabled));
    }

    [Fact]
    public void Enabled_file_job_without_paths_is_rejected()
    {
        var config = AppConfig.CreateDefault();
        config.BackupJobs[0].IsEnabled = true;

        var errors = config.Validate();

        Assert.Contains(errors, error => error.Contains("caminho de origem", StringComparison.Ordinal));
    }

    [Fact]
    public void Duplicate_job_ids_are_rejected()
    {
        var config = AppConfig.CreateDefault();
        config.BackupJobs[1].Id = config.BackupJobs[0].Id;

        var errors = config.Validate();

        Assert.Contains(errors, error => error.Contains("duplicado", StringComparison.Ordinal));
    }

    [Fact]
    public void Database_job_requires_connection_fields()
    {
        var config = AppConfig.CreateDefault();
        var database = config.BackupJobs[1].DatabaseConfig;
        Assert.NotNull(database);
        database.Host = " ";
        database.Port = 0;

        var errors = config.Validate();

        Assert.Contains(errors, error => error.Contains("host", StringComparison.OrdinalIgnoreCase));
        Assert.Contains(errors, error => error.Contains("porta", StringComparison.OrdinalIgnoreCase));
    }

    [Fact]
    public void Newer_schema_is_rejected()
    {
        var config = AppConfig.CreateDefault();
        config.SchemaVersion = AppConfig.CurrentSchemaVersion + 1;

        var errors = config.Validate();

        Assert.Contains(errors, error => error.Contains("mais nova", StringComparison.Ordinal));
    }

    [Fact]
    public void Legacy_database_name_is_kept_in_the_selected_list()
    {
        var config = AppConfig.CreateDefault();
        var database = config.BackupJobs[1].DatabaseConfig;
        Assert.NotNull(database);
        database.SelectedDatabases = [];
        database.DatabaseName = "loja";
        config.BackupJobs[1].IsEnabled = true;

        config.Normalize();

        Assert.Equal(["loja"], database.SelectedDatabases);
        Assert.Empty(config.Validate());
    }

    [Fact]
    public void Backup_all_databases_does_not_require_a_name()
    {
        var config = AppConfig.CreateDefault();
        var database = config.BackupJobs[1].DatabaseConfig!;
        database.DatabaseName = string.Empty;
        database.SelectedDatabases = [];
        database.BackupAllDatabases = true;
        config.BackupJobs[1].IsEnabled = true;

        config.Normalize();

        Assert.Empty(config.Validate());
    }

    [Fact]
    public void Normalize_replaces_missing_children()
    {
        var config = new AppConfig
        {
            GoogleDrive = null!,
            Schedule = null!,
            BackupJobs = null!
        };

        config.Normalize();

        Assert.NotNull(config.GoogleDrive);
        Assert.NotNull(config.Schedule);
        Assert.NotNull(config.BackupJobs);
        Assert.Equal(AuthType.ServiceAccount, config.GoogleDrive.AuthType);
    }
}
