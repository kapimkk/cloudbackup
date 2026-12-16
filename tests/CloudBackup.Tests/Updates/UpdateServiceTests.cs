using System.IO.Compression;
using System.Net;
using System.Text;
using CloudBackup.Domain.Exceptions;
using CloudBackup.Infrastructure.Updates;

namespace CloudBackup.Tests.Updates;

public sealed class UpdateServiceTests
{
    private const string ReleaseJson = """
        {
          "tag_name": "v9.8.7",
          "name": "CloudBackup Portable v9.8.7",
          "body": "Novidades",
          "html_url": "https://github.com/kapimkk/cloudbackup/releases/tag/v9.8.7",
          "published_at": "2026-12-01T10:00:00Z",
          "assets": [
            { "name": "CloudBackupPortable-linux-x64-v9.8.7.zip", "browser_download_url": "https://github.com/x/linux.zip", "size": 10, "digest": "sha256:abc" },
            { "name": "CloudBackupPortable-win-x64-v9.8.7.zip", "browser_download_url": "https://github.com/x/win.zip", "size": 20, "digest": null },
            { "name": "SHA256SUMS.txt", "browser_download_url": "https://github.com/x/SHA256SUMS.txt", "size": 5 }
          ]
        }
        """;

    [Theory]
    [InlineData("v1.4.0", "1.4.0")]
    [InlineData("1.10.2", "1.10.2")]
    [InlineData("v2.0", "2.0.0")]
    [InlineData("v1.4.0-beta", "1.4.0")]
    public void Parses_versions(string text, string expected)
    {
        Assert.True(UpdateService.TryParseVersion(text, out var version));
        Assert.Equal(Version.Parse(expected), version);
    }

    [Fact]
    public void Rejects_invalid_versions() => Assert.False(UpdateService.TryParseVersion("latest", out _));

    [Fact]
    public void Reads_release_and_picks_the_package_for_each_system()
    {
        var release = UpdateService.ParseRelease(ReleaseJson);

        Assert.Equal(new Version(9, 8, 7), release.Version);
        Assert.Equal("CloudBackupPortable-win-x64-v9.8.7.zip", UpdateService.PickPackage(release, "win-x64")!.Name);
        Assert.Equal("abc", UpdateService.PickPackage(release, "linux-x64")!.Sha256);
        Assert.Null(UpdateService.PickPackage(release, "osx-arm64"));
    }

    [Fact]
    public void Reads_sha256sums_files()
    {
        var hash = new string('a', 64);
        var sums = UpdateService.ParseSums("\uFEFF" + hash + "  CloudBackupPortable-win-x64-v1.zip\r\nlixo\n");

        Assert.Equal(hash, sums["CloudBackupPortable-win-x64-v1.zip"]);
        Assert.Single(sums);
    }

    [Fact]
    public async Task Check_reports_a_newer_version()
    {
        using var temp = new TempFolder();
        var service = new UpdateService(new(temp.Path), new CloudBackup.Tests.Support.RecordingLogger(), new HttpClient(new StubHandler(ReleaseJson)));

        var result = await service.CheckAsync();

        Assert.True(result.IsUpdateAvailable);
        Assert.Contains("9.8.7", result.Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Check_without_releases_is_not_an_error()
    {
        using var temp = new TempFolder();
        var service = new UpdateService(new(temp.Path), new CloudBackup.Tests.Support.RecordingLogger(), new HttpClient(new StubHandler(null, HttpStatusCode.NotFound)));

        var result = await service.CheckAsync();

        Assert.False(result.IsUpdateAvailable);
        Assert.Contains("nenhuma versão", result.Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Download_with_wrong_checksum_changes_nothing()
    {
        using var temp = new TempFolder();
        var zip = MakeZip();
        var json = ReleaseJson.Replace("\"size\": 20, \"digest\": null", $"\"size\": {zip.Length}, \"digest\": \"sha256:{new string('0', 64)}\"", StringComparison.Ordinal);
        var service = new UpdateService(new(temp.Path), new CloudBackup.Tests.Support.RecordingLogger(), new HttpClient(new StubHandler(json, zipBytes: zip)));
        var check = await service.CheckAsync();
        var forWindows = check with { Package = UpdateService.PickPackage(check.Latest!, "win-x64") };

        var error = await Assert.ThrowsAsync<BackupExecutionException>(() => service.DownloadAsync(forWindows));

        Assert.Contains("SHA-256", error.Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Download_verifies_and_extracts_the_package()
    {
        using var temp = new TempFolder();
        var zip = MakeZip();
        var hash = Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(zip)).ToLowerInvariant();
        var json = ReleaseJson.Replace("\"size\": 20, \"digest\": null", $"\"size\": {zip.Length}, \"digest\": \"sha256:{hash}\"", StringComparison.Ordinal);
        var service = new UpdateService(new(temp.Path), new CloudBackup.Tests.Support.RecordingLogger(), new HttpClient(new StubHandler(json, zipBytes: zip)));
        var check = await service.CheckAsync();
        var forWindows = check with { Package = UpdateService.PickPackage(check.Latest!, "win-x64") };

        var staged = await service.DownloadAsync(forWindows);

        Assert.True(File.Exists(Path.Combine(staged.FilesDirectory, "CloudBackup.exe")));
        Assert.Equal(new Version(9, 8, 7), staged.Version);
    }

    [Fact]
    public void Zip_entries_cannot_escape_the_folder()
    {
        using var temp = new TempFolder();
        var zipPath = Path.Combine(temp.Path, "evil.zip");
        using (var archive = ZipFile.Open(zipPath, ZipArchiveMode.Create))
            archive.CreateEntry("../fora.txt");

        Assert.Throws<BackupExecutionException>(() => UpdateService.ExtractSafely(zipPath, Path.Combine(temp.Path, "out")));
        Assert.False(File.Exists(Path.Combine(temp.Path, "fora.txt")));
    }

    [Fact]
    public void Apply_scripts_never_touch_user_data()
    {
        var windows = UpdateService.BuildWindowsScript(1, @"C:\a b\src", @"C:\app's", @"C:\app's\CloudBackup.exe", @"C:\rb", @"C:\l.log", @"C:\m.txt", "9.8.7");
        var linux = UpdateService.BuildUnixScript(1, "/tmp/src", "/opt/app's", "/opt/app's/CloudBackup", "/tmp/rb", "/tmp/l", "/tmp/m", "9.8.7");

        foreach (var name in new[] { "config.json", "credentials", "tokens", "backup", "logs" })
        {
            Assert.Contains("'" + name + "'", windows, StringComparison.Ordinal);
            Assert.Contains(name, linux, StringComparison.Ordinal);
        }

        Assert.Contains("'C:\\app''s'", windows, StringComparison.Ordinal);
        Assert.Contains("'/opt/app'\\''s'", linux, StringComparison.Ordinal);
    }

    [Fact]
    public void Windows_script_replaces_program_files_and_keeps_user_data()
    {
        if (!OperatingSystem.IsWindows())
            return;

        using var temp = new TempFolder();
        var app = Directory.CreateDirectory(Path.Combine(temp.Path, "app")).FullName;
        var source = Directory.CreateDirectory(Path.Combine(temp.Path, "novo")).FullName;
        File.WriteAllText(Path.Combine(app, "CloudBackup.exe"), "velho");
        File.WriteAllText(Path.Combine(app, "config.json"), "do usuario");
        Directory.CreateDirectory(Path.Combine(app, "tokens"));
        File.WriteAllText(Path.Combine(app, "tokens", "t.json"), "token");
        File.WriteAllText(Path.Combine(source, "CloudBackup.exe"), "novo");
        File.WriteAllText(Path.Combine(source, "config.json"), "do pacote");
        Directory.CreateDirectory(Path.Combine(source, "security"));
        File.WriteAllText(Path.Combine(source, "security", "cert.cer"), "c");
        var marker = Path.Combine(temp.Path, "updated.txt");
        var script = Path.Combine(temp.Path, "apply.ps1");
        File.WriteAllText(script, UpdateService.BuildWindowsScript(
            int.MaxValue - 7, source, app, Path.Combine(temp.Path, "nao-existe.exe"),
            Path.Combine(temp.Path, "rb"), Path.Combine(temp.Path, "update.log"), marker, "9.8.7"), new UTF8Encoding(true));

        var info = new System.Diagnostics.ProcessStartInfo("powershell.exe") { UseShellExecute = false, CreateNoWindow = true, RedirectStandardError = true };
        foreach (var argument in new[] { "-NoProfile", "-ExecutionPolicy", "Bypass", "-File", script })
            info.ArgumentList.Add(argument);
        using var process = System.Diagnostics.Process.Start(info)!;
        process.StandardError.ReadToEnd();
        process.WaitForExit(60000);

        Assert.Equal("novo", File.ReadAllText(Path.Combine(app, "CloudBackup.exe")));
        Assert.Equal("do usuario", File.ReadAllText(Path.Combine(app, "config.json")));
        Assert.Equal("token", File.ReadAllText(Path.Combine(app, "tokens", "t.json")));
        Assert.True(File.Exists(Path.Combine(app, "security", "cert.cer")));
        Assert.Equal("velho", File.ReadAllText(Path.Combine(temp.Path, "rb", "CloudBackup.exe")));
        Assert.Equal("9.8.7", File.ReadAllText(marker).Trim());
    }

    [Fact]
    public void Finds_the_executable_inside_a_single_subfolder()
    {
        using var temp = new TempFolder();
        var inner = Directory.CreateDirectory(Path.Combine(temp.Path, "CloudBackupPortable-win-x64")).FullName;
        File.WriteAllText(Path.Combine(inner, "CloudBackup.exe"), "x");

        Assert.Equal(inner, UpdateService.FindPackageRoot(temp.Path));
    }

    private static byte[] MakeZip()
    {
        using var memory = new MemoryStream();
        using (var archive = new ZipArchive(memory, ZipArchiveMode.Create, leaveOpen: true))
        {
            using var writer = new StreamWriter(archive.CreateEntry("CloudBackup.exe").Open());
            writer.Write("novo executável");
        }

        return memory.ToArray();
    }

    private sealed class StubHandler(string? json, HttpStatusCode status = HttpStatusCode.OK, byte[]? zipBytes = null) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            if (request.RequestUri!.AbsolutePath.EndsWith(".zip", StringComparison.Ordinal))
                return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK) { Content = new ByteArrayContent(zipBytes ?? []) });

            var response = new HttpResponseMessage(status);
            if (json is not null)
                response.Content = new StringContent(json, Encoding.UTF8, "application/json");
            return Task.FromResult(response);
        }
    }

    private sealed class TempFolder : IDisposable
    {
        public TempFolder()
        {
            Path = System.IO.Path.Combine(System.IO.Path.GetTempPath(), "cb-update-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(Path);
        }

        public string Path { get; }

        public void Dispose()
        {
            try { Directory.Delete(Path, true); } catch (IOException) { }
        }
    }
}
