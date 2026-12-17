using CloudBackup.Domain.Enums;

namespace CloudBackup.Domain.Configuration;

/// <summary>
/// Destino remoto dos backups.
/// O arquivo de credenciais pode ser relativo à pasta do executável.
/// </summary>
public sealed class GoogleDriveSettings
{
    /// <summary>Mecanismo de autenticação escolhido.</summary>
    public AuthType AuthType { get; set; } = AuthType.ServiceAccount;

    /// <summary>
    /// Caminho do arquivo de credenciais, relativo ou absoluto.
    /// Vazio até o operador informar um arquivo.
    /// </summary>
    public string CredentialsFilePath { get; set; } = string.Empty;

    /// <summary>Identificador da pasta de destino no Google Drive.</summary>
    public string TargetFolderId { get; set; } = string.Empty;

    /// <summary>E-mail da conta Google confirmada no último teste de conexão. Só para mostrar na tela.</summary>
    public string AccountEmail { get; set; } = string.Empty;

    /// <summary>Configuração de envio: pasta criada dentro do destino e subpastas.</summary>
    public UploadSettings Upload { get; set; } = new();
}
