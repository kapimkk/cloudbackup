namespace CloudBackup.Application.Dtos;

/// <summary>Resultado da leitura da configuração para a interface.</summary>
public sealed class LoadConfigurationResult
{
    private LoadConfigurationResult(bool success, AppConfigDto? config, string configFilePath, string? error)
    {
        Success = success;
        Config = config;
        ConfigFilePath = configFilePath;
        Error = error;
    }

    /// <summary>Verdadeiro quando o arquivo foi lido.</summary>
    public bool Success { get; }

    /// <summary>Configuração lida, ou nulo em caso de falha.</summary>
    public AppConfigDto? Config { get; }

    /// <summary>Caminho do config.json.</summary>
    public string ConfigFilePath { get; }

    /// <summary>Mensagem de falha, ou nulo.</summary>
    public string? Error { get; }

    /// <summary>Cria um resultado bem-sucedido.</summary>
    public static LoadConfigurationResult Ok(AppConfigDto config, string configFilePath)
    {
        ArgumentNullException.ThrowIfNull(config);
        return new LoadConfigurationResult(true, config, configFilePath, null);
    }

    /// <summary>Cria um resultado com falha.</summary>
    public static LoadConfigurationResult Fail(string error, string configFilePath)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(error);
        return new LoadConfigurationResult(false, null, configFilePath, error);
    }
}
