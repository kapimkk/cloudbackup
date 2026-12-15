using CloudBackup.Domain.Database;

namespace CloudBackup.Domain.Abstractions;

/// <summary>
/// Fornece os modelos de comando de dump gravados em <c>db_commands.json</c>.
/// </summary>
public interface IDbCommandTemplateProvider
{
    /// <summary>Caminho absoluto do db_commands.json.</summary>
    string CatalogFilePath { get; }

    /// <summary>
    /// Cria o catálogo padrão quando o arquivo ainda não existe.
    /// Não altera um arquivo já presente.
    /// </summary>
    Task EnsureDefaultAsync(CancellationToken cancellationToken = default);

    /// <summary>Lê todos os modelos. Cria o arquivo padrão se ele não existir.</summary>
    Task<IReadOnlyList<DbCommandTemplate>> GetAllAsync(CancellationToken cancellationToken = default);

    /// <summary>
    /// Procura um modelo pela chave do motor, sem diferenciar maiúsculas.
    /// Devolve nulo quando a chave não existe.
    /// </summary>
    Task<DbCommandTemplate?> GetByEngineKeyAsync(string engineKey, CancellationToken cancellationToken = default);

    /// <summary>Grava a lista de modelos, preservando a versão do esquema.</summary>
    Task SaveAsync(IReadOnlyList<DbCommandTemplate> commands, CancellationToken cancellationToken = default);
}
