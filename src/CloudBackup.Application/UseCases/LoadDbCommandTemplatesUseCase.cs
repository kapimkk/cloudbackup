using CloudBackup.Application.Dtos;
using CloudBackup.Application.Mapping;
using CloudBackup.Domain.Abstractions;
using CloudBackup.Domain.Exceptions;

namespace CloudBackup.Application.UseCases;

/// <summary>
/// Implementação de <see cref="ILoadDbCommandTemplatesUseCase"/>.
/// </summary>
public sealed class LoadDbCommandTemplatesUseCase(
    IDbCommandTemplateProvider templateProvider,
    ILoggerService logger) : ILoadDbCommandTemplatesUseCase
{
    /// <inheritdoc />
    public async Task<LoadDbCommandTemplatesResult> ExecuteAsync(CancellationToken cancellationToken = default)
    {
        try
        {
            var templates = await templateProvider.GetAllAsync(cancellationToken).ConfigureAwait(false);
            var dtos = templates.Select(ConfigurationMapper.ToDto).ToList();
            return LoadDbCommandTemplatesResult.Ok(dtos, templateProvider.CatalogFilePath);
        }
        catch (ConfigurationException exception)
        {
            await logger.LogErrorAsync("Falha ao carregar os modelos de banco.", exception, cancellationToken)
                .ConfigureAwait(false);
            return LoadDbCommandTemplatesResult.Fail(exception.Message, templateProvider.CatalogFilePath);
        }
    }
}
