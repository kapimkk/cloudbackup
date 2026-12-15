using CloudBackup.Application.Dtos;

namespace CloudBackup.UI.ViewModels;

/// <summary>
/// Modelo de comando somente leitura na tela de modelos SQL.
/// </summary>
public sealed class DbCommandTemplateItemViewModel
{
    /// <summary>Chave do motor.</summary>
    public required string EngineKey { get; init; }

    /// <summary>Nome de exibição.</summary>
    public required string DisplayName { get; init; }

    /// <summary>Comando com marcadores.</summary>
    public required string CommandTemplate { get; init; }

    /// <summary>Extensão padrão.</summary>
    public required string DefaultExtension { get; init; }

    /// <summary>Descrição.</summary>
    public required string Description { get; init; }

    /// <summary>Variáveis de ambiente.</summary>
    public required string EnvironmentSummary { get; init; }

    /// <summary>Marcadores.</summary>
    public required string PlaceholderSummary { get; init; }

    /// <summary>Indica se a senha entra nos argumentos.</summary>
    public required bool IncludesPasswordInArguments { get; init; }

    /// <summary>Título do cartão.</summary>
    public string Headline => DisplayName + " · " + EngineKey + " · " + DefaultExtension;

    /// <summary>Aviso sobre o tratamento da senha.</summary>
    public string PasswordWarning => IncludesPasswordInArguments
        ? "Este modelo coloca a senha nos argumentos do processo."
        : "A senha pode ir em variável de ambiente, fora dos argumentos.";

    /// <summary>Cria o item a partir do DTO.</summary>
    public static DbCommandTemplateItemViewModel FromDto(DbCommandTemplateDto dto)
    {
        return new DbCommandTemplateItemViewModel
        {
            EngineKey = dto.EngineKey,
            DisplayName = dto.DisplayName,
            CommandTemplate = dto.CommandTemplate,
            DefaultExtension = dto.DefaultExtension,
            Description = dto.Description,
            EnvironmentSummary = dto.EnvironmentSummary,
            PlaceholderSummary = dto.PlaceholderSummary,
            IncludesPasswordInArguments = dto.IncludesPasswordInArguments
        };
    }
}
