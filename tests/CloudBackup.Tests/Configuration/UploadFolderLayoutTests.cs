using CloudBackup.Domain.Configuration;
using CloudBackup.Domain.Enums;
using CloudBackup.Infrastructure.GoogleDrive;

namespace CloudBackup.Tests.Configuration;

public sealed class UploadFolderLayoutTests
{
    private static readonly DateTimeOffset December = new(2026, 12, 16, 2, 0, 0, TimeSpan.FromHours(-3));

    [Theory]
    [InlineData("", false)]
    [InlineData("   ", false)]
    [InlineData("..", false)]
    [InlineData("Backups/Empresa", false)]
    [InlineData("Backups: Empresa", false)]
    [InlineData("Backups Empresa", true)]
    [InlineData("Backups - 2026 (servidor)", true)]
    public void Validates_folder_names(string name, bool valid)
    {
        Assert.Equal(valid, UploadFolderLayout.ValidateFolderName(name) is null);
    }

    [Fact]
    public void Long_names_are_refused()
    {
        Assert.NotNull(UploadFolderLayout.ValidateFolderName(new string('a', UploadFolderLayout.MaxNameLength + 1)));
    }

    [Fact]
    public void No_checkbox_means_everything_goes_straight_into_the_folder()
    {
        var settings = new UploadSettings { FolderName = "Backups" };
        var job = new BackupJob { Name = "Banco", Type = BackupJobType.Database };

        Assert.Empty(UploadFolderLayout.Subfolders(settings, job, December, "PC1"));
    }

    [Fact]
    public void Subfolders_follow_computer_type_job_month_order()
    {
        var settings = new UploadSettings
        {
            FolderName = "Backups",
            SubfolderPerComputer = true,
            SubfolderPerType = true,
            SubfolderPerJob = true,
            SubfolderPerMonth = true
        };

        Assert.Equal(
            new[] { "PC1", "Bancos de dados", "ERP_ produção", "2026-12" },
            UploadFolderLayout.Subfolders(settings, new BackupJob { Name = "ERP: produção", Type = BackupJobType.Database }, December, "PC1"));
        Assert.Equal(
            new[] { "Arquivos" },
            UploadFolderLayout.Subfolders(new UploadSettings { FolderName = "B", SubfolderPerType = true }, new BackupJob { Type = BackupJobType.FilesAndFolders }, December, "PC1"));
    }

    [Fact]
    public void Preview_shows_the_full_path()
    {
        var preview = UploadFolderLayout.Preview(new UploadSettings { FolderName = "Backups", SubfolderPerMonth = true }, "PC1", December);

        Assert.StartsWith("Backups / 2026-12 / Meu_backup_20261216_", preview, StringComparison.Ordinal);
    }

    [Fact]
    public void Is_configured_only_with_a_valid_name()
    {
        Assert.False(new UploadSettings().IsConfigured);
        Assert.True(new UploadSettings { FolderName = "Backups" }.IsConfigured);
    }

    [Fact]
    public void Retention_never_touches_copies_from_another_computer()
    {
        var mine = new Dictionary<string, string> { [DriveFileQuery.MachineProperty] = "PC1" };
        var other = new Dictionary<string, string> { [DriveFileQuery.MachineProperty] = "PC2" };

        Assert.False(DriveFileQuery.FromOtherComputer(mine, "pc1"));
        Assert.True(DriveFileQuery.FromOtherComputer(other, "PC1"));
        Assert.False(DriveFileQuery.FromOtherComputer(null, "PC1"));
        Assert.Contains("appProperties has", DriveFileQuery.ByJobIdAnywhere("abc"), StringComparison.Ordinal);
        Assert.DoesNotContain("in parents", DriveFileQuery.ByJobIdAnywhere("abc"), StringComparison.Ordinal);
    }
}
