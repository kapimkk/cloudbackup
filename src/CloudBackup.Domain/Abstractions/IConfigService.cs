using CloudBackup.Domain.Configuration;

namespace CloudBackup.Domain.Abstractions;

/// <summary>
/// Lê e grava <c>config.json</c> na pasta portátil da aplicação.
/// </summary>
public interface IConfigService
{
    /// <summary>Caminho absoluto do config.json.</summary>
    string ConfigFilePath { get; }

    /// <summary>
    /// Cria o config.json padrão quando o arquivo ainda não existe.
    /// Não altera um arquivo já presente.
    /// </summary>
    Task EnsureDefaultAsync(CancellationToken cancellationToken = default);

    /// <summary>
    /// Lê a configuração. Se o arquivo não existir, cria o padrão e devolve esse conteúdo.
    /// Um JSON inválido gera falha sem sobrescrever o arquivo.
    /// </summary>
    Task<AppConfig> LoadAsync(CancellationToken cancellationToken = default);

    /// <summary>
    /// Valida e grava a configuração de forma atômica.
    /// </summary>
    Task SaveAsync(AppConfig config, CancellationToken cancellationToken = default);
}
