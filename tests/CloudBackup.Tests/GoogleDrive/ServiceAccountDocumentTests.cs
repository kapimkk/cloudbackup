using CloudBackup.Domain.Exceptions;
using CloudBackup.Infrastructure.GoogleDrive;

namespace CloudBackup.Tests.GoogleDrive;

public class ServiceAccountDocumentTests
{
    [Fact]
    public void Write_rejects_a_key_without_the_pem_header()
    {
        var path = Path.Combine(Path.GetTempPath(), "cb-key-" + Guid.NewGuid().ToString("N") + ".json");
        var fields = new ServiceAccountDocument.Fields
        {
            ProjectId = "projeto",
            ClientEmail = "backup@projeto.iam.gserviceaccount.com",
            PrivateKey = "nao-e-uma-chave"
        };

        var error = Assert.Throws<BackupExecutionException>(() => ServiceAccountDocument.Write(path, fields));
        Assert.Contains("BEGIN PRIVATE KEY", error.Message, StringComparison.Ordinal);
        Assert.False(File.Exists(path));
    }

    [Fact]
    public void Write_roundtrips_a_service_account_file()
    {
        var path = Path.Combine(Path.GetTempPath(), "cb-key-" + Guid.NewGuid().ToString("N") + ".json");
        var fields = new ServiceAccountDocument.Fields
        {
            ProjectId = "projeto",
            ClientEmail = "backup@projeto.iam.gserviceaccount.com",
            PrivateKeyId = "abc",
            PrivateKey = "-----BEGIN PRIVATE KEY-----\\nlinha\\n-----END PRIVATE KEY-----"
        };

        try
        {
            ServiceAccountDocument.Write(path, fields);
            var read = ServiceAccountDocument.TryRead(path);
            Assert.NotNull(read);
            Assert.Equal("projeto", read.ProjectId);
            Assert.Equal("backup@projeto.iam.gserviceaccount.com", read.ClientEmail);
            Assert.Contains("BEGIN PRIVATE KEY", read.PrivateKey, StringComparison.Ordinal);
            Assert.DoesNotContain("\\n", read.PrivateKey, StringComparison.Ordinal);
        }
        finally
        {
            if (File.Exists(path))
                File.Delete(path);
        }
    }
}
