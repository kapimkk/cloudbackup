namespace CloudBackup.Domain.Database;

/// <summary>
/// Troca só o programa no início de um comando, preservando os argumentos.
/// </summary>
public static class CommandExecutable
{
    /// <summary>
    /// Substitui o primeiro token quando ele é <paramref name="bareName"/> ou um caminho desse programa.
    /// Caminho vazio volta ao nome simples.
    /// </summary>
    public static string ReplaceLeading(string? command, string bareName, string? configuredPath)
    {
        if (string.IsNullOrWhiteSpace(command) || string.IsNullOrWhiteSpace(bareName))
            return command?.Trim() ?? string.Empty;

        var text = command.Trim();
        if (!TrySplit(text, out var leading, out var rest))
            return text;

        var file = Path.GetFileName(leading.Trim().Trim('"'));
        if (!file.Equals(bareName, StringComparison.OrdinalIgnoreCase)
            && !file.Equals(bareName + ".exe", StringComparison.OrdinalIgnoreCase))
        {
            return text;
        }

        var next = string.IsNullOrWhiteSpace(configuredPath) ? bareName : configuredPath.Trim().Trim('"');
        if (next.IndexOf(' ') >= 0)
            next = "\"" + next + "\"";

        return rest.Length == 0 ? next : next + " " + rest;
    }

    private static bool TrySplit(string text, out string leading, out string rest)
    {
        if (text.StartsWith('"'))
        {
            var end = text.IndexOf('"', 1);
            if (end < 0)
            {
                leading = text;
                rest = string.Empty;
                return false;
            }

            leading = text[1..end];
            rest = text[(end + 1)..].TrimStart();
            return true;
        }

        var space = text.IndexOf(' ');
        if (space < 0)
        {
            leading = text;
            rest = string.Empty;
            return true;
        }

        leading = text[..space];
        rest = text[(space + 1)..].TrimStart();
        return true;
    }
}
