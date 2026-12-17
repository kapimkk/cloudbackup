namespace CloudBackup.Domain.Configuration;

/// <summary>
/// Caminhos dos programas e a conexão do PostgreSQL local, gravados no config.json.
/// </summary>
public sealed class WorkspaceSettings
{
    /// <summary>Caminho de pg_dump. Vazio usa o nome no PATH.</summary>
    public string PgDumpPath { get; set; } = string.Empty;

    /// <summary>Caminho de psql. Vazio usa o nome no PATH.</summary>
    public string PsqlPath { get; set; } = string.Empty;

    /// <summary>Caminho de mysqldump. Vazio usa o nome no PATH.</summary>
    public string MySqlDumpPath { get; set; } = string.Empty;

    /// <summary>Caminho de mysql. Vazio usa o nome no PATH.</summary>
    public string MySqlPath { get; set; } = string.Empty;

    /// <summary>Host do PostgreSQL desta máquina.</summary>
    public string PostgresHost { get; set; } = "localhost";

    /// <summary>Porta do PostgreSQL desta máquina.</summary>
    public int PostgresPort { get; set; } = 5432;

    /// <summary>Usuário do PostgreSQL desta máquina.</summary>
    public string PostgresUsername { get; set; } = "postgres";

    /// <summary>Senha do PostgreSQL desta máquina. Fica no config.json e não entra no log.</summary>
    public string PostgresPassword { get; set; } = string.Empty;

    /// <summary>Grava as senhas cifradas no config.json.</summary>
    public bool ProtectPasswords { get; set; } = true;

    /// <summary>
    /// Verdadeiro (padrão): as senhas são cifradas com uma chave da própria pasta e abrem em qualquer
    /// computador. Falso: cifradas para este usuário do Windows (DPAPI) e precisam ser digitadas de novo
    /// em outro computador.
    /// </summary>
    public bool PasswordsTravelWithFolder { get; set; } = true;

    /// <summary>Completa textos vazios e a porta padrão.</summary>
    public void Normalize()
    {
        PgDumpPath = Clean(PgDumpPath);
        PsqlPath = Clean(PsqlPath);
        MySqlDumpPath = Clean(MySqlDumpPath);
        MySqlPath = Clean(MySqlPath);
        PostgresHost = string.IsNullOrWhiteSpace(PostgresHost) ? "localhost" : PostgresHost.Trim();
        PostgresUsername = string.IsNullOrWhiteSpace(PostgresUsername) ? "postgres" : PostgresUsername.Trim();
        PostgresPassword ??= string.Empty;
        if (PostgresPort is < 1 or > 65535)
            PostgresPort = 5432;
    }

    private static string Clean(string? value) => value?.Trim().Trim('"') ?? string.Empty;
}
