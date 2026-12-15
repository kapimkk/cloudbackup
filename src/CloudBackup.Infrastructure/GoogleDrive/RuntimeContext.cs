using CloudBackup.Domain.Abstractions;

namespace CloudBackup.Infrastructure.GoogleDrive;

/// <summary>
/// Indica se a execução pode abrir o navegador para o OAuth.
/// </summary>
public sealed class RuntimeContext(bool allowInteractiveAuthorization) : IRuntimeContext
{
    /// <inheritdoc />
    public bool AllowInteractiveAuthorization { get; } = allowInteractiveAuthorization;
}
