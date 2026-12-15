namespace CloudBackup.Infrastructure.Database;

/// <summary>
/// Troca os marcadores do modelo pelos valores da tarefa.
/// </summary>
internal static class PlaceholderInterpolator
{
    public static string Apply(string template, IReadOnlyDictionary<string, string> values, bool escapeForCommandLine)
    {
        ArgumentNullException.ThrowIfNull(template);
        ArgumentNullException.ThrowIfNull(values);

        var result = template;
        foreach (var pair in values.OrderByDescending(pair => pair.Key.Length))
        {
            var replacement = escapeForCommandLine
                ? EscapeCommandValue(pair.Value)
                : SanitizeEnvironmentValue(pair.Value);
            result = result.Replace(pair.Key, replacement, StringComparison.Ordinal);
        }

        return result;
    }

    private static string EscapeCommandValue(string? value)
    {
        if (string.IsNullOrEmpty(value))
            return string.Empty;

        return value
            .Replace("\r", string.Empty, StringComparison.Ordinal)
            .Replace("\n", string.Empty, StringComparison.Ordinal)
            .Replace("\"", "\\\"", StringComparison.Ordinal);
    }

    private static string SanitizeEnvironmentValue(string? value)
    {
        if (string.IsNullOrEmpty(value))
            return string.Empty;

        return value
            .Replace("\r", string.Empty, StringComparison.Ordinal)
            .Replace("\n", string.Empty, StringComparison.Ordinal);
    }
}
