namespace CloudBackup.Domain.Enums;

/// <summary>
/// Forma de autenticação do Google Drive.
/// </summary>
public enum AuthType
{
    /// <summary>Conta de serviço com arquivo de credenciais JSON.</summary>
    ServiceAccount = 0,

    /// <summary>OAuth para aplicativo desktop.</summary>
    OAuthDesktop = 1
}
