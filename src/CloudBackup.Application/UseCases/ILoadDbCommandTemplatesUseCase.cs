using CloudBackup.Application.Dtos;

namespace CloudBackup.Application.UseCases;

/// <summary>
/// Lê os modelos de dump para exibição.
/// </summary>
public interface ILoadDbCommandTemplatesUseCase
{
    /// <summary>Lê db_commands.json.</summary>
    Task<LoadDbCommandTemplatesResult> ExecuteAsync(CancellationToken cancellationToken = default);
}
