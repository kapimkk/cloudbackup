namespace CloudBackup.Application.Database;

/// <summary>
/// Monta o texto do comando de dump para a tela, sem a senha.
/// </summary>
public static class DatabaseCommandPreview
{
    /// <summary>
    /// Substitui os marcadores do modelo. A senha vira asteriscos.
    /// Se ela ainda aparecer no texto, a prévia inteira é ocultada.
    /// </summary>
    public static string Build(
        string? commandTemplate,
        string? host,
        string? port,
        string? database,
        string? user,
        string? password,
        string? extraArgs,
        bool backupAllDatabases = false,
        IReadOnlyList<string>? selectedDatabases = null)
    {
        if (string.IsNullOrWhiteSpace(commandTemplate))
            return "Não há modelo de comando para este motor em db_commands.json.";

        if (backupAllDatabases)
        {
            return "Todos os bancos do servidor, descobertos na hora do backup."
                + Environment.NewLine
                + One(commandTemplate, host, port, "<cada banco descoberto na execução>", user, password, extraArgs);
        }

        var selected = selectedDatabases?
            .Where(name => !string.IsNullOrWhiteSpace(name))
            .Select(name => name.Trim())
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToList();
        if (selected is { Count: > 1 })
        {
            var shown = selected.Take(4).Select(name => One(commandTemplate, host, port, name, user, password, extraArgs));
            var text = string.Join(Environment.NewLine, shown);
            if (selected.Count > 4)
                text += Environment.NewLine + "e mais " + (selected.Count - 4).ToString(System.Globalization.CultureInfo.InvariantCulture) + " banco(s).";

            return text;
        }

        var single = selected is { Count: 1 } ? selected[0] : database;
        return One(commandTemplate, host, port, single, user, password, extraArgs);
    }

    private static string One(
        string commandTemplate,
        string? host,
        string? port,
        string? database,
        string? user,
        string? password,
        string? extraArgs)
    {
        var text = commandTemplate
            .Replace("{host}", Display(host), StringComparison.OrdinalIgnoreCase)
            .Replace("{port}", Display(port), StringComparison.OrdinalIgnoreCase)
            .Replace("{database}", Display(database), StringComparison.OrdinalIgnoreCase)
            .Replace("{user}", Display(user), StringComparison.OrdinalIgnoreCase)
            .Replace("{username}", Display(user), StringComparison.OrdinalIgnoreCase)
            .Replace("{password}", "********", StringComparison.OrdinalIgnoreCase)
            .Replace("{output}", "<arquivo de saída>", StringComparison.OrdinalIgnoreCase);

        if (ContainsSecret(text, password))
            return "A prévia foi ocultada porque a senha apareceria no comando.";

        if (string.IsNullOrWhiteSpace(extraArgs))
            return text.Trim();

        if (ContainsSecret(extraArgs, password))
            return text.Trim() + " [argumentos extras ocultos porque contêm a senha]";

        return text.Trim() + " " + extraArgs.Trim();
    }

    private static string Display(string? value)
    {
        return string.IsNullOrWhiteSpace(value) ? "<vazio>" : value.Trim();
    }

    private static bool ContainsSecret(string text, string? password)
    {
        return !string.IsNullOrEmpty(password) && text.Contains(password, StringComparison.Ordinal);
    }
}
