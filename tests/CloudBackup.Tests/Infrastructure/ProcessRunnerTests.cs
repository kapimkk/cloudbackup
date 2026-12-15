using CloudBackup.Domain.Processes;
using CloudBackup.Infrastructure.Processes;
using CloudBackup.Tests.Support;

namespace CloudBackup.Tests.Infrastructure;

public class ProcessRunnerTests
{
    [Fact]
    public async Task Streams_standard_output_and_returns_zero()
    {
        var logger = new RecordingLogger();
        var runner = new ProcessRunner(logger);
        var execution = OperatingSystem.IsWindows()
            ? new ProcessExecution { FileName = "cmd.exe", Arguments = "/c echo hello-phase2" }
            : new ProcessExecution { FileName = "/bin/echo", Arguments = "hello-phase2" };

        var result = await runner.RunAsync(execution);

        Assert.False(result.TimedOut);
        Assert.Equal(0, result.ExitCode);
        Assert.Contains("hello-phase2", result.StandardOutput, StringComparison.Ordinal);
        Assert.Contains(logger.Information, line => line.Contains("hello-phase2", StringComparison.Ordinal));
    }

    [Fact]
    public async Task Timeout_kills_a_long_process()
    {
        var runner = new ProcessRunner(new RecordingLogger());
        var execution = OperatingSystem.IsWindows()
            ? new ProcessExecution
            {
                FileName = "cmd.exe",
                Arguments = "/c ping -n 30 127.0.0.1",
                Timeout = TimeSpan.FromSeconds(1)
            }
            : new ProcessExecution
            {
                FileName = "/bin/sleep",
                Arguments = "30",
                Timeout = TimeSpan.FromSeconds(1)
            };

        var started = DateTimeOffset.UtcNow;
        var result = await runner.RunAsync(execution);

        Assert.True(result.TimedOut);
        Assert.True(DateTimeOffset.UtcNow - started < TimeSpan.FromSeconds(15));
    }

    [Fact]
    public async Task Argument_list_keeps_a_path_with_spaces()
    {
        var runner = new ProcessRunner(new RecordingLogger());
        var folder = Path.Combine(Path.GetTempPath(), "cloudbackup arguments");
        Directory.CreateDirectory(folder);
        var file = Path.Combine(folder, "com espaco.txt");
        await File.WriteAllTextAsync(file, "conteudo");

        try
        {
            var execution = OperatingSystem.IsWindows()
                ? new ProcessExecution
                {
                    FileName = "cmd.exe",
                    ArgumentList = ["/c", "type", file]
                }
                : new ProcessExecution
                {
                    FileName = "/bin/cat",
                    ArgumentList = [file]
                };

            var result = await runner.RunAsync(execution);

            Assert.Equal(0, result.ExitCode);
            Assert.Contains("conteudo", result.StandardOutput, StringComparison.Ordinal);
        }
        finally
        {
            try
            {
                Directory.Delete(folder, recursive: true);
            }
            catch (IOException)
            {
            }
        }
    }
}
