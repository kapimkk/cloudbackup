namespace CloudBackup.Application.Dtos;

/// <summary>Modelo de comando exibido na interface, sem executar o dump.</summary>
public sealed class DbCommandTemplateDto
{
    /// <summary>Chave do motor.</summary>
    public string EngineKey { get; set; } = string.Empty;

    /// <summary>Nome de exibição.</summary>
    public string DisplayName { get; set; } = string.Empty;

    /// <summary>Comando com marcadores.</summary>
    public string CommandTemplate { get; set; } = string.Empty;

    /// <summary>Extensão padrão.</summary>
    public string DefaultExtension { get; set; } = string.Empty;

    /// <summary>Indica se a senha aparece nos argumentos.</summary>
    public bool IncludesPasswordInArguments { get; set; }

    /// <summary>Descrição.</summary>
    public string Description { get; set; } = string.Empty;

    /// <summary>Resumo das variáveis de ambiente.</summary>
    public string EnvironmentSummary { get; set; } = string.Empty;

    /// <summary>Marcadores aceitos.</summary>
    public string PlaceholderSummary { get; set; } = string.Empty;
}
