using CloudBackup.Domain.Enums;

namespace CloudBackup.Application.Dtos;

/// <summary>Destino Google Drive transportado para a interface.</summary>
public sealed class GoogleDriveSettingsDto
{
    /// <summary>Mecanismo de autenticação.</summary>
    public AuthType AuthType { get; set; } = AuthType.ServiceAccount;

    /// <summary>Caminho do arquivo de credenciais.</summary>
    public string CredentialsFilePath { get; set; } = string.Empty;

    /// <summary>Identificador da pasta de destino.</summary>
    public string TargetFolderId { get; set; } = string.Empty;
}
