namespace CloudBackup.Domain.Abstractions;

/// <summary>
/// Compacta arquivos e pastas em um ZIP, lendo o conteúdo em blocos.
/// </summary>
public interface ICompressionService
{
    /// <summary>
    /// Grava <paramref name="destinationZipPath"/> a partir dos caminhos informados.
    /// Arquivos e pastas podem vir misturados. A hierarquia relativa é preservada.
    /// </summary>
    /// <param name="sourcePaths">Arquivos ou pastas de origem.</param>
    /// <param name="destinationZipPath">ZIP de destino. A pasta precisa existir.</param>
    /// <param name="progress">Progresso de 0 a 1, ou nulo.</param>
    /// <param name="cancellationToken">Cancelamento da cópia.</param>
    /// <returns>O caminho do ZIP gravado.</returns>
    Task<string> CompressAsync(
        IEnumerable<string> sourcePaths,
        string destinationZipPath,
        IProgress<double>? progress = null,
        CancellationToken cancellationToken = default);
}
