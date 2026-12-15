using CloudBackup.Domain.Exceptions;

namespace CloudBackup.Infrastructure.Processes;

/// <summary>
/// Separa o executável dos argumentos, respeitando aspas duplas e simples.
/// </summary>
public static class CommandLineParser
{
    public readonly record struct ParsedCommand(string FileName, string Arguments);

    public static ParsedCommand Parse(string commandLine)
    {
        if (string.IsNullOrWhiteSpace(commandLine))
            throw new BackupExecutionException("O comando do banco está vazio.");

        var text = commandLine.Trim();
        var quote = text[0];
        string fileName;
        var index = 0;

        if (quote is '"' or '\'')
        {
            var end = text.IndexOf(quote, 1);
            if (end < 0)
                throw new BackupExecutionException("Aspas não fechadas no executável do comando.");

            fileName = text[1..end];
            index = end + 1;
        }
        else
        {
            var end = text.IndexOfAny([' ', '\t']);
            if (end < 0)
                return new ParsedCommand(text, string.Empty);

            fileName = text[..end];
            index = end;
        }

        if (string.IsNullOrWhiteSpace(fileName))
            throw new BackupExecutionException("O executável do comando está vazio.");

        var arguments = text[index..].Trim();
        return new ParsedCommand(fileName, arguments);
    }
}
