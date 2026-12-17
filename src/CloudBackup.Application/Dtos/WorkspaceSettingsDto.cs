namespace CloudBackup.Application.Dtos;

/// <summary>Caminhos e PostgreSQL local transportados para a interface.</summary>
public sealed class WorkspaceSettingsDto
{
    /// <summary>Caminho de pg_dump.</summary>
    public string PgDumpPath { get; set; } = string.Empty;

    /// <summary>Caminho de psql.</summary>
    public string PsqlPath { get; set; } = string.Empty;

    /// <summary>Caminho de mysqldump.</summary>
    public string MySqlDumpPath { get; set; } = string.Empty;

    /// <summary>Caminho de mysql.</summary>
    public string MySqlPath { get; set; } = string.Empty;

    /// <summary>Host local.</summary>
    public string PostgresHost { get; set; } = "localhost";

    /// <summary>Porta local.</summary>
    public int PostgresPort { get; set; } = 5432;

    /// <summary>Usuário local.</summary>
    public string PostgresUsername { get; set; } = "postgres";

    /// <summary>Senha local.</summary>
    public string PostgresPassword { get; set; } = string.Empty;

    /// <summary>No Windows, grava as senhas cifradas para este usuário.</summary>
    public bool ProtectPasswords { get; set; } = true;

    /// <summary>As senhas abrem em qualquer computador para onde a pasta for levada.</summary>
    public bool PasswordsTravelWithFolder { get; set; } = true;
}
