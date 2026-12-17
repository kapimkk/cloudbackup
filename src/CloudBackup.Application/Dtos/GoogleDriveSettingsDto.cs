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

    /// <summary>Conta Google confirmada no último teste.</summary>
    public string AccountEmail { get; set; } = string.Empty;

    /// <summary>Configuração de envio.</summary>
    public UploadSettingsDto Upload { get; set; } = new();
}

/// <summary>Pasta de envio e subpastas.</summary>
public sealed class UploadSettingsDto
{
    /// <summary>Nome da pasta criada no destino.</summary>
    public string FolderName { get; set; } = string.Empty;

    /// <summary>ID da pasta já confirmada.</summary>
    public string FolderId { get; set; } = string.Empty;

    /// <summary>Subpasta por computador.</summary>
    public bool SubfolderPerComputer { get; set; }

    /// <summary>Subpasta por tipo.</summary>
    public bool SubfolderPerType { get; set; }

    /// <summary>Subpasta por backup.</summary>
    public bool SubfolderPerJob { get; set; }

    /// <summary>Subpasta por mês.</summary>
    public bool SubfolderPerMonth { get; set; }
}
