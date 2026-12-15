using CloudBackup.Application.Dtos;

namespace CloudBackup.Application.UseCases;

/// <summary>
/// Carrega config.json e devolve um DTO para a interface.
/// </summary>
public interface ILoadConfigurationUseCase
{
    /// <summary>Lê a configuração portátil.</summary>
    Task<LoadConfigurationResult> ExecuteAsync(CancellationToken cancellationToken = default);
}
