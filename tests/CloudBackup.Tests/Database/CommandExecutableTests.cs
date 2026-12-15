using CloudBackup.Domain.Database;

namespace CloudBackup.Tests.Database;

public class CommandExecutableTests
{
    [Fact]
    public void Replaces_only_the_leading_program_and_keeps_the_arguments()
    {
        var command = CommandExecutable.ReplaceLeading(
            "pg_dump -h {host} -f \"{output}\" {database}",
            "pg_dump",
            @"C:\Program Files\PostgreSQL\16\bin\pg_dump.exe");

        Assert.StartsWith("\"C:\\Program Files\\PostgreSQL\\16\\bin\\pg_dump.exe\"", command, StringComparison.Ordinal);
        Assert.Contains("-h {host}", command, StringComparison.Ordinal);
    }

    [Fact]
    public void Empty_path_returns_to_the_bare_name()
    {
        var command = CommandExecutable.ReplaceLeading(
            "\"C:\\Program Files\\PostgreSQL\\16\\bin\\pg_dump.exe\" -h {host}",
            "pg_dump",
            string.Empty);

        Assert.StartsWith("pg_dump -h {host}", command, StringComparison.Ordinal);
    }
}
