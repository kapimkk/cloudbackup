using CloudBackup.Application.Dtos;
using CloudBackup.Application.UseCases;

namespace CloudBackup.UI.Services;

/// <summary>
/// Lê e grava o config.json inteiro. Cada módulo troca só a própria seção
/// e relê o disco antes, para não apagar o que outra tela já salvou.
/// </summary>
public sealed class ConfigSectionStore(ILoadConfigurationUseCase load, ISaveConfigurationUseCase save)
{
    /// <summary>Caminho do config.json depois da última leitura.</summary>
    public string ConfigFilePath { get; private set; } = string.Empty;

    /// <summary>Lê o documento atual.</summary>
    public async Task<(AppConfigDto? Config, string? Error)> LoadAsync()
    {
        var result = await load.ExecuteAsync();
        ConfigFilePath = result.ConfigFilePath;
        if (!result.Success || result.Config is null)
            return (null, string.IsNullOrWhiteSpace(result.Error) ? "Não foi possível carregar config.json." : result.Error);

        return (result.Config, null);
    }

    /// <summary>Grava o documento já montado.</summary>
    public async Task<(bool Success, string Message)> SaveAsync(AppConfigDto config)
    {
        var result = await save.ExecuteAsync(config);
        return (result.Success, result.Success ? "config.json gravado." : result.Message);
    }
}
