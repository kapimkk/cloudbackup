using System.Globalization;

namespace CloudBackup.Domain.Backups;

/// <summary>
/// Monta o nome padrão do artefato: <c>{NomeSanitizado}_{yyyyMMdd_HHmmss}.ext</c>.
/// </summary>
public static class ArtifactNames
{
    /// <summary>Cria o nome do arquivo, com extensão iniciada por ponto.</summary>
    public static string Create(string jobName, DateTimeOffset timestamp, string extension)
    {
        var safeName = Sanitize(jobName);
        var stamp = timestamp.ToString("yyyyMMdd_HHmmss", CultureInfo.InvariantCulture);
        var suffix = NormalizeExtension(extension);
        return safeName + "_" + stamp + suffix;
    }

    /// <summary>
    /// Deixa o texto seguro como nome de arquivo no Windows e no Linux.
    /// Letras, dígitos, hífen, sublinhado e ponto permanecem.
    /// </summary>
    public static string Sanitize(string? value)
    {
        if (string.IsNullOrWhiteSpace(value))
            return "tarefa";

        var builder = new System.Text.StringBuilder(value.Length);
        foreach (var character in value.Trim())
        {
            if (char.IsLetterOrDigit(character) || character is '-' or '_' or '.')
                builder.Append(character);
            else
                builder.Append('_');
        }

        var sanitized = builder.ToString().Trim('_', '.', ' ');
        if (sanitized.Length == 0)
            return "tarefa";

        if (sanitized.Length <= 60)
            return sanitized;

        var limited = sanitized[..60].Trim('_', '.', ' ');
        return limited.Length == 0 ? "tarefa" : limited;
    }

    private static string NormalizeExtension(string extension)
    {
        if (string.IsNullOrWhiteSpace(extension))
            return ".bin";

        var trimmed = extension.Trim();
        return trimmed.StartsWith('.') ? trimmed : "." + trimmed;
    }
}
