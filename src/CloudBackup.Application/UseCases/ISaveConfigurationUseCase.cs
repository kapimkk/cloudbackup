using CloudBackup.Application.Dtos;

namespace CloudBackup.Application.UseCases;

/// <summary>
/// Valida e grava config.json.
/// </summary>
public interface ISaveConfigurationUseCase
{
    /// <summary>Persiste a configuração recebida da interface.</summary>
    Task<SaveConfigurationResult> ExecuteAsync(AppConfigDto config, CancellationToken cancellationToken = default);
}
