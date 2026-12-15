using CloudBackup.Application.Dtos;
using CloudBackup.Application.Mapping;
using CloudBackup.Domain.Abstractions;
using CloudBackup.Domain.Configuration;
using CloudBackup.Domain.Exceptions;

namespace CloudBackup.Application.UseCases;

/// <summary>
/// Implementação de <see cref="ISaveConfigurationUseCase"/>.
/// </summary>
public sealed class SaveConfigurationUseCase(IConfigService configService, ILoggerService logger) : ISaveConfigurationUseCase
{
    /// <inheritdoc />
    public async Task<SaveConfigurationResult> ExecuteAsync(AppConfigDto config, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(config);

        try
        {
            var domain = ConfigurationMapper.ToDomain(config);
            var errors = domain.Validate();
            if (errors.Count > 0)
                return SaveConfigurationResult.Fail(errors);

            domain.SchemaVersion = AppConfig.CurrentSchemaVersion;
            await configService.SaveAsync(domain, cancellationToken).ConfigureAwait(false);
            await logger.LogInformationAsync("Configuração salva.", cancellationToken).ConfigureAwait(false);
            return SaveConfigurationResult.Ok();
        }
        catch (ConfigurationException exception)
        {
            await logger.LogErrorAsync("Falha ao salvar a configuração.", exception, cancellationToken)
                .ConfigureAwait(false);
            return SaveConfigurationResult.Fail([exception.Message]);
        }
    }
}
