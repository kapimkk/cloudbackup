using CloudBackup.Domain.Backups;

namespace CloudBackup.Tests.Backups;

public class ArtifactNamesTests
{
    [Fact]
    public void Builds_a_portable_file_name()
    {
        var stamp = new DateTimeOffset(2026, 12, 15, 14, 5, 9, TimeSpan.Zero);

        var name = ArtifactNames.Create("Relatório diário", stamp, "zip");

        Assert.Equal("Relatório_diário_20261215_140509.zip", name);
    }

    [Fact]
    public void Falls_back_when_the_name_has_no_safe_characters()
    {
        Assert.Equal("tarefa", ArtifactNames.Sanitize("///"));
    }
}
