using CloudBackup.Infrastructure.GoogleDrive;
using CloudBackup.Infrastructure.Portability;

namespace CloudBackup.Tests.Infrastructure;

public sealed class PortableRootTests : Support.TempWorkspace
{
    [Fact]
    public void Published_executable_uses_its_own_folder_instead_of_the_host_base_directory()
    {
        var exe = Path.Combine(Root, "CloudBackup.exe");
        var otherBase = Path.Combine(Root, "extracao-nativa");

        var root = PortablePaths.ResolveRoot(exe, otherBase);

        Assert.Equal(Path.GetFullPath(Root), root);
    }

    [Theory]
    [InlineData("dotnet.exe")]
    [InlineData("testhost.exe")]
    public void Development_host_keeps_the_base_directory(string hostName)
    {
        var host = Path.Combine(Root, hostName);
        var baseDirectory = Path.Combine(Root, "bin");
        Directory.CreateDirectory(baseDirectory);

        var root = PortablePaths.ResolveRoot(host, baseDirectory);

        Assert.Equal(Path.GetFullPath(baseDirectory), root);
    }

    [Fact]
    public async Task Credential_copy_stores_a_relative_path_inside_the_portable_folder()
    {
        var source = Path.Combine(Root, "downloads", "chave.json");
        Directory.CreateDirectory(Path.GetDirectoryName(source)!);
        await File.WriteAllTextAsync(source, "{}");

        var stored = PortableCredentialImport.CopyIntoPortableFolder(Root, source);

        Assert.Equal("credentials/chave.json", stored);
        Assert.True(File.Exists(Path.Combine(Root, "credentials", "chave.json")));
    }
}
