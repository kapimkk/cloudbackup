using CloudBackup.Application.Dtos;
using CloudBackup.Application.Mapping;
using CloudBackup.Domain.Abstractions;
using CloudBackup.Domain.Exceptions;

namespace CloudBackup.Application.UseCases;

/// <summary>
/// Implementação de <see cref="ILoadConfigurationUseCase"/>.
/// </summary>
public sealed class LoadConfigurationUseCase(IConfigService configService, ILoggerService logger) : ILoadConfigurationUseCase
{
    /// <inheritdoc />
    public async Task<LoadConfigurationResult> ExecuteAsync(CancellationToken cancellationToken = default)
    {
        try
        {
            var config = await configService.LoadAsync(cancellationToken).ConfigureAwait(false);
            return LoadConfigurationResult.Ok(ConfigurationMapper.ToDto(config), configService.ConfigFilePath);
        }
        catch (ConfigurationException exception)
        {
            await logger.LogErrorAsync("Falha ao carregar a configuração.", exception, cancellationToken)
                .ConfigureAwait(false);
            return LoadConfigurationResult.Fail(exception.Message, configService.ConfigFilePath);
        }
    }
}
