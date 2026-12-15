using CloudBackup.Application.Database;

namespace CloudBackup.Tests.Database;

public class DatabaseCommandPreviewTests
{
    [Fact]
    public void Preview_masks_the_password_and_keeps_the_other_fields()
    {
        var preview = DatabaseCommandPreview.Build(
            "pg_dump -h {host} -p {port} -U {user} -W {password} -f \"{output}\" {database}",
            "localhost",
            "5432",
            "loja",
            "ana",
            "segredo",
            "--verbose");

        Assert.Contains("localhost", preview, StringComparison.Ordinal);
        Assert.Contains("loja", preview, StringComparison.Ordinal);
        Assert.Contains("--verbose", preview, StringComparison.Ordinal);
        Assert.DoesNotContain("segredo", preview, StringComparison.Ordinal);
        Assert.Contains("********", preview, StringComparison.Ordinal);
    }

    [Fact]
    public void Preview_hides_extra_arguments_that_repeat_the_password()
    {
        var preview = DatabaseCommandPreview.Build(
            "mysqldump -h {host} {database}",
            "localhost",
            "3306",
            "loja",
            "ana",
            "segredo",
            "--password=segredo");

        Assert.DoesNotContain("segredo", preview, StringComparison.Ordinal);
        Assert.Contains("ocultos", preview, StringComparison.Ordinal);
    }
}
