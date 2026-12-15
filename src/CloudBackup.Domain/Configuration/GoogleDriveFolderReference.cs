namespace CloudBackup.Domain.Configuration;

/// <summary>
/// Aceita o ID de uma pasta do Google Drive ou um link colado do navegador.
/// </summary>
public static class GoogleDriveFolderReference
{
    /// <summary>
    /// Devolve só o ID. Um texto que não é link do Drive permanece como foi digitado.
    /// </summary>
    public static string ExtractFolderId(string? value)
    {
        if (string.IsNullOrWhiteSpace(value))
            return string.Empty;

        var text = value.Trim();
        if (!Uri.TryCreate(text, UriKind.Absolute, out var uri))
            return text;

        if (!uri.Host.Equals("drive.google.com", StringComparison.OrdinalIgnoreCase)
            && !uri.Host.EndsWith(".google.com", StringComparison.OrdinalIgnoreCase))
        {
            return text;
        }

        var segments = uri.AbsolutePath.Split('/', StringSplitOptions.RemoveEmptyEntries);
        for (var index = 0; index < segments.Length - 1; index++)
        {
            if (segments[index].Equals("folders", StringComparison.OrdinalIgnoreCase))
                return Uri.UnescapeDataString(segments[index + 1]);
        }

        var query = uri.Query.TrimStart('?');
        foreach (var pair in query.Split('&', StringSplitOptions.RemoveEmptyEntries))
        {
            var parts = pair.Split('=', 2);
            if (parts.Length == 2 && parts[0].Equals("id", StringComparison.OrdinalIgnoreCase))
                return Uri.UnescapeDataString(parts[1]);
        }

        return text;
    }
}
