using CloudBackup.Application.Cli;

namespace CloudBackup.Tests.Cli;

public class CliRunRequestTests
{
    [Fact]
    public void No_arguments_open_the_gui()
    {
        var request = CliRunRequest.Parse([]);

        Assert.False(request.IsHeadless);
        Assert.False(request.HasError);
        Assert.False(request.ShowHelp);
        Assert.Null(request.JobId);
    }

    [Theory]
    [InlineData("--run")]
    [InlineData("--RUN")]
    public void Run_flag_is_headless(string argument)
    {
        var request = CliRunRequest.Parse([argument]);

        Assert.True(request.IsHeadless);
        Assert.Null(request.JobId);
        Assert.False(request.HasError);
    }

    [Fact]
    public void Job_can_be_passed_as_a_separate_argument_or_with_equals()
    {
        var separate = CliRunRequest.Parse(["--run", "--job", "abc"]);
        var equals = CliRunRequest.Parse(["--run", "--job=abc"]);

        Assert.Equal("abc", separate.JobId);
        Assert.Equal("abc", equals.JobId);
        Assert.True(separate.IsHeadless);
        Assert.True(equals.IsHeadless);
    }

    [Fact]
    public void Job_without_run_is_rejected()
    {
        var request = CliRunRequest.Parse(["--job", "abc"]);

        Assert.True(request.HasError);
        Assert.Contains("--run", request.Error, StringComparison.Ordinal);
    }

    [Fact]
    public void Job_without_a_value_is_rejected()
    {
        var request = CliRunRequest.Parse(["--run", "--job"]);

        Assert.True(request.HasError);
    }

    [Fact]
    public void Unknown_argument_is_rejected()
    {
        var request = CliRunRequest.Parse(["--explode"]);

        Assert.True(request.HasError);
        Assert.Contains("--explode", request.Error, StringComparison.Ordinal);
    }

    [Fact]
    public void Help_does_not_start_a_run()
    {
        var request = CliRunRequest.Parse(["--run", "--help"]);

        Assert.True(request.ShowHelp);
        Assert.False(request.IsHeadless);
        Assert.False(request.HasError);
    }
}
