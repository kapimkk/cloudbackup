using CloudBackup.Domain.Backups;
using CloudBackup.Infrastructure.GoogleDrive;

namespace CloudBackup.Tests.GoogleDrive;

public class DriveFileQueryTests
{
    [Fact]
    public void Job_query_is_limited_to_the_folder_and_the_job_id()
    {
        var query = DriveFileQuery.ByJobId("folder'1", "job'2");

        Assert.Contains("'folder\\'1' in parents", query, StringComparison.Ordinal);
        Assert.Contains("trashed = false", query, StringComparison.Ordinal);
        Assert.Contains("key='CloudBackupJobId'", query, StringComparison.Ordinal);
        Assert.Contains("value='job\\'2'", query, StringComparison.Ordinal);
    }

    [Fact]
    public void Name_prefix_uses_the_sanitized_job_name()
    {
        var prefix = DriveFileQuery.NamePrefix("Relatório diário");
        var query = DriveFileQuery.ByNamePrefix("abc", prefix);

        Assert.Equal(ArtifactNames.Sanitize("Relatório diário") + "_", prefix);
        Assert.Contains($"name contains '{prefix}'", query, StringComparison.Ordinal);
    }
}
