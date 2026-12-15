namespace CloudBackup.Application.Dtos;

/// <summary>Resultado da leitura dos modelos de banco.</summary>
public sealed class LoadDbCommandTemplatesResult
{
    private LoadDbCommandTemplatesResult(
        bool success,
        IReadOnlyList<DbCommandTemplateDto> templates,
        string catalogFilePath,
        string? error)
    {
        Success = success;
        Templates = templates;
        CatalogFilePath = catalogFilePath;
        Error = error;
    }

    /// <summary>Verdadeiro quando o catálogo foi lido.</summary>
    public bool Success { get; }

    /// <summary>Modelos lidos. Vazio em caso de falha.</summary>
    public IReadOnlyList<DbCommandTemplateDto> Templates { get; }

    /// <summary>Caminho do db_commands.json.</summary>
    public string CatalogFilePath { get; }

    /// <summary>Mensagem de falha, ou nulo.</summary>
    public string? Error { get; }

    /// <summary>Cria um resultado bem-sucedido.</summary>
    public static LoadDbCommandTemplatesResult Ok(
        IReadOnlyList<DbCommandTemplateDto> templates,
        string catalogFilePath)
    {
        ArgumentNullException.ThrowIfNull(templates);
        return new LoadDbCommandTemplatesResult(true, templates, catalogFilePath, null);
    }

    /// <summary>Cria um resultado com falha.</summary>
    public static LoadDbCommandTemplatesResult Fail(string error, string catalogFilePath)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(error);
        return new LoadDbCommandTemplatesResult(false, [], catalogFilePath, error);
    }
}
