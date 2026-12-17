namespace CloudBackup.Domain.Configuration;

/// <summary>
/// Configuração de envio: a pasta que o CloudBackup cria dentro da pasta de destino do Drive
/// e as subpastas opcionais. Todo arquivo enviado fica dentro dessa pasta.
/// </summary>
public sealed class UploadSettings
{
    /// <summary>Nome da pasta criada dentro da pasta de destino. Obrigatório para enviar.</summary>
    public string FolderName { get; set; } = string.Empty;

    /// <summary>ID da pasta já criada ou confirmada no Drive. Vazio até a primeira conferência.</summary>
    public string FolderId { get; set; } = string.Empty;

    /// <summary>Uma subpasta com o nome do computador.</summary>
    public bool SubfolderPerComputer { get; set; }

    /// <summary>Separa "Arquivos" e "Bancos de dados".</summary>
    public bool SubfolderPerType { get; set; }

    /// <summary>Uma subpasta para cada backup configurado.</summary>
    public bool SubfolderPerJob { get; set; }

    /// <summary>Uma subpasta por mês (aaaa-mm).</summary>
    public bool SubfolderPerMonth { get; set; }

    /// <summary>O envio está configurado (nome válido).</summary>
    [System.Text.Json.Serialization.JsonIgnore]
    public bool IsConfigured => UploadFolderLayout.ValidateFolderName(FolderName) is null;
}
