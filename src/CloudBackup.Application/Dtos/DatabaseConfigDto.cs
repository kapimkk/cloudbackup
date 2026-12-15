namespace CloudBackup.Application.Dtos;

/// <summary>Conexão de banco transportada para a interface.</summary>
public sealed class DatabaseConfigDto
{
    /// <summary>Chave do motor.</summary>
    public string EngineKey { get; set; } = string.Empty;

    /// <summary>Host do servidor.</summary>
    public string Host { get; set; } = string.Empty;

    /// <summary>Porta TCP.</summary>
    public int Port { get; set; }

    /// <summary>Nome antigo do banco. Continua no JSON.</summary>
    public string DatabaseName { get; set; } = string.Empty;

    /// <summary>Descobre todos os bancos na hora do backup.</summary>
    public bool BackupAllDatabases { get; set; }

    /// <summary>Bancos marcados nesta tarefa.</summary>
    public List<string> SelectedDatabases { get; set; } = [];

    /// <summary>Usuário.</summary>
    public string Username { get; set; } = string.Empty;

    /// <summary>Senha. Permanece em memória apenas para edição e gravação.</summary>
    public string Password { get; set; } = string.Empty;

    /// <summary>Argumentos extras.</summary>
    public string ExtraArgs { get; set; } = string.Empty;
}
