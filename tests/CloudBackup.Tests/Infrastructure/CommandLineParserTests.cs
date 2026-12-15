using CloudBackup.Domain.Abstractions;
using CloudBackup.Domain.Exceptions;
using CloudBackup.Infrastructure.Processes;

namespace CloudBackup.Tests.Infrastructure;

public class CommandLineParserTests
{
    [Fact]
    public void Splits_a_simple_command()
    {
        var parsed = CommandLineParser.Parse("pg_dump -h localhost -p 5432");

        Assert.Equal("pg_dump", parsed.FileName);
        Assert.Equal("-h localhost -p 5432", parsed.Arguments);
    }

    [Theory]
    [InlineData("\"C:\\Program Files\\pg_dump.exe\" -h localhost", "C:\\Program Files\\pg_dump.exe", "-h localhost")]
    [InlineData("'/usr/bin/pg_dump' -h localhost", "/usr/bin/pg_dump", "-h localhost")]
    public void Respects_quoted_executable_paths(string command, string fileName, string arguments)
    {
        var parsed = CommandLineParser.Parse(command);

        Assert.Equal(fileName, parsed.FileName);
        Assert.Equal(arguments, parsed.Arguments);
    }

    [Fact]
    public void Rejects_an_empty_command()
    {
        Assert.Throws<BackupExecutionException>(() => CommandLineParser.Parse("  "));
    }
}
