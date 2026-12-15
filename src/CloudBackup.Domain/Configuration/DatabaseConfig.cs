namespace CloudBackup.Domain.Configuration;

/// <summary>
/// Conexão usada por uma tarefa do tipo banco de dados.
/// A senha fica no config.json porque a ferramenta é portátil e ainda não tem cofre.
/// Ela não deve ser copiada para o log.
/// </summary>
public sealed class DatabaseConfig
{
    /// <summary>Chave do motor, alinhada a db_commands.json. Exemplo: postgres.</summary>
    public string EngineKey { get; set; } = string.Empty;

    /// <summary>Host ou endereço do servidor.</summary>
    public string Host { get; set; } = string.Empty;

    /// <summary>Porta TCP do servidor.</summary>
    public int Port { get; set; }

    /// <summary>
    /// Nome do banco usado pelos arquivos antigos.
    /// Continua no JSON e entra em <see cref="SelectedDatabases"/> na normalização.
    /// </summary>
    public string DatabaseName { get; set; } = string.Empty;

    /// <summary>
    /// Quando verdadeiro, a execução descobre os bancos do servidor na hora
    /// e faz o dump de cada um.
    /// </summary>
    public bool BackupAllDatabases { get; set; }

    /// <summary>Bancos escolhidos para esta tarefa. Vazio quando o backup é de todos.</summary>
    public List<string> SelectedDatabases { get; set; } = [];

    /// <summary>Usuário do banco.</summary>
    public string Username { get; set; } = string.Empty;

    /// <summary>Senha do banco. Pode ficar vazia quando o servidor não exige.</summary>
    public string Password { get; set; } = string.Empty;

    /// <summary>Argumentos extras acrescentados ao comando numa fase posterior.</summary>
    public string ExtraArgs { get; set; } = string.Empty;

    /// <summary>
    /// Junta o nome antigo à lista e remove vazios e repetições.
    /// </summary>
    public void Normalize()
    {
        DatabaseName ??= string.Empty;
        SelectedDatabases ??= [];
        ExtraArgs ??= string.Empty;
        EngineKey ??= string.Empty;
        Host ??= string.Empty;
        Username ??= string.Empty;
        Password ??= string.Empty;

        var names = new List<string>();
        foreach (var name in SelectedDatabases)
        {
            var trimmed = name?.Trim() ?? string.Empty;
            if (trimmed.Length == 0 || names.Any(existing => existing.Equals(trimmed, StringComparison.OrdinalIgnoreCase)))
                continue;

            names.Add(trimmed);
        }

        var legacy = DatabaseName.Trim();
        if (legacy.Length > 0 && names.All(existing => !existing.Equals(legacy, StringComparison.OrdinalIgnoreCase)))
            names.Insert(0, legacy);

        SelectedDatabases = names;
        if (names.Count > 0)
            DatabaseName = names[0];
    }
}
