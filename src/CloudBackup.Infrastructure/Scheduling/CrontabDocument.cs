namespace CloudBackup.Infrastructure.Scheduling;

/// <summary>
/// Edita o crontab do usuário sem mexer nas linhas que não são desta aplicação.
/// </summary>
public static class CrontabDocument
{
    /// <summary>Comentário que identifica a única linha gerenciada.</summary>
    public const string Marker = "# CloudBackupPortable_ManagedTask";

    /// <summary>Lê a saída de <c>crontab -l</c>. Exit 1 sem crontab vira lista vazia.</summary>
    public static IReadOnlyList<string> Read(int exitCode, string standardOutput, string standardError)
    {
        if (exitCode == 0)
            return Split(standardOutput);

        var error = (standardError ?? string.Empty) + "\n" + (standardOutput ?? string.Empty);
        if (exitCode == 1 && error.Contains("no crontab", StringComparison.OrdinalIgnoreCase))
            return [];

        throw new CloudBackup.Domain.Exceptions.BackupExecutionException(
            string.IsNullOrWhiteSpace(error)
                ? "Não foi possível ler o crontab deste usuário."
                : "Não foi possível ler o crontab deste usuário: " + error.Trim());
    }

    /// <summary>Troca qualquer linha gerenciada pela nova e preserva o restante.</summary>
    public static IReadOnlyList<string> Upsert(IReadOnlyList<string> lines, string managedLine)
    {
        var kept = lines.Where(line => !IsManaged(line)).ToList();
        kept.Add(managedLine);
        return kept;
    }

    /// <summary>Remove só a linha gerenciada.</summary>
    public static IReadOnlyList<string> Remove(IReadOnlyList<string> lines)
    {
        return lines.Where(line => !IsManaged(line)).ToList();
    }

    /// <summary>Acha a linha gerenciada, se existir.</summary>
    public static string? FindManaged(IReadOnlyList<string> lines)
    {
        return lines.FirstOrDefault(IsManaged);
    }

    /// <summary>Monta a linha de cron com pasta, executável e log citados.</summary>
    public static string BuildLine(string cronExpression, PortableLaunchCommand launch, string logFilePath)
    {
        var executable = Quote(launch.FileName);
        var arguments = string.Join(' ', launch.Arguments.Select(QuoteIfNeeded));
        return string.Join(' ',
            cronExpression.Trim(),
            "cd",
            Quote(launch.WorkingDirectory),
            "&&",
            executable,
            arguments,
            ">>",
            Quote(logFilePath),
            "2>&1",
            Marker);
    }

    /// <summary>Lê o executável citado depois de <c>&amp;&amp;</c>.</summary>
    public static string? ReadExecutable(string managedLine)
    {
        if (!TryReadCommand(managedLine, out var rest))
            return null;

        var executable = ReadToken(rest, out _);
        return string.IsNullOrWhiteSpace(executable) ? null : executable;
    }

    /// <summary>Lê os argumentos já sem o escape de shell, para comparar o caminho da DLL.</summary>
    public static string ReadArguments(string managedLine)
    {
        if (!TryReadCommand(managedLine, out var rest))
            return string.Empty;

        ReadToken(rest, out rest);
        var tokens = new List<string>();
        while (rest.Length > 0)
        {
            rest = rest.TrimStart();
            if (rest.Length == 0
                || rest.StartsWith(">>", StringComparison.Ordinal)
                || rest.StartsWith("2>&1", StringComparison.Ordinal)
                || rest.StartsWith(Marker, StringComparison.Ordinal))
            {
                break;
            }

            tokens.Add(ReadToken(rest, out rest));
        }

        return string.Join(' ', tokens);
    }

    /// <summary>Texto pronto para gravar e entregar ao <c>crontab</c>.</summary>
    public static string ToFileContent(IReadOnlyList<string> lines)
    {
        if (lines.Count == 0)
            return "\n";

        return string.Join('\n', lines) + "\n";
    }

    private static bool IsManaged(string line) =>
        line.Contains(Marker, StringComparison.Ordinal);

    private static IReadOnlyList<string> Split(string output)
    {
        if (string.IsNullOrEmpty(output))
            return [];

        var text = output.Replace("\r\n", "\n", StringComparison.Ordinal).Replace('\r', '\n').TrimEnd('\n');
        if (text.Length == 0)
            return [];

        return text.Split('\n');
    }

    private static string Quote(string value)
    {
        var escaped = value
            .Replace("\\", "\\\\", StringComparison.Ordinal)
            .Replace("\"", "\\\"", StringComparison.Ordinal)
            .Replace("$", "\\$", StringComparison.Ordinal)
            .Replace("`", "\\`", StringComparison.Ordinal);
        return "\"" + escaped + "\"";
    }

    private static string QuoteIfNeeded(string value)
    {
        if (value.Length == 0)
            return "\"\"";

        return value.All(character => char.IsLetterOrDigit(character) || character is '-' or '_')
            ? value
            : Quote(value);
    }

    private static bool TryReadCommand(string managedLine, out string commandText)
    {
        var separator = managedLine.IndexOf("&&", StringComparison.Ordinal);
        if (separator < 0)
        {
            commandText = string.Empty;
            return false;
        }

        commandText = managedLine[(separator + 2)..].TrimStart();
        return commandText.Length > 0;
    }

    private static string ReadToken(string text, out string rest)
    {
        if (text.StartsWith('"'))
        {
            var index = 1;
            for (; index < text.Length; index++)
            {
                if (text[index] == '\\' && index + 1 < text.Length)
                {
                    index++;
                    continue;
                }

                if (text[index] == '"')
                {
                    index++;
                    break;
                }
            }

            rest = index <= text.Length ? text[index..] : string.Empty;
            return ReadQuoted(text);
        }

        var end = text.IndexOf(' ');
        if (end < 0)
        {
            rest = string.Empty;
            return text;
        }

        rest = text[(end + 1)..];
        return text[..end];
    }

    private static string ReadQuoted(string text)
    {
        var builder = new System.Text.StringBuilder();
        for (var index = 1; index < text.Length; index++)
        {
            var character = text[index];
            if (character == '\\' && index + 1 < text.Length)
            {
                builder.Append(text[index + 1]);
                index++;
                continue;
            }

            if (character == '"')
                break;

            builder.Append(character);
        }

        return builder.ToString();
    }
}
