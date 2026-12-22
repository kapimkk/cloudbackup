using System.Text;
using System.Text.RegularExpressions;

namespace CloudBackup.Domain.Database;

/// <summary>Formato de um arquivo de backup do PostgreSQL.</summary>
public enum DumpFormat
{
    /// <summary>Não reconhecido.</summary>
    Unknown,

    /// <summary>pg_dump -F c (restaurado com pg_restore).</summary>
    PostgresCustom,

    /// <summary>pg_dump -F t (restaurado com pg_restore).</summary>
    PostgresTar,

    /// <summary>SQL em texto (restaurado com psql).</summary>
    PlainSql,

    /// <summary>ZIP gerado pelo CloudBackup, com um ou mais dumps dentro.</summary>
    Zip
}

/// <summary>O que foi encontrado no arquivo escolhido.</summary>
/// <param name="Format">Formato.</param>
/// <param name="Entries">Dumps dentro do ZIP (vazio fora do ZIP).</param>
/// <param name="Description">Texto para a tela.</param>
/// <param name="NeedsPassword">O ZIP tem senha.</param>
public sealed record DumpInspection(DumpFormat Format, IReadOnlyList<string> Entries, string Description, bool NeedsPassword = false);

/// <summary>Conexão com o servidor PostgreSQL.</summary>
/// <param name="Host">Host.</param>
/// <param name="Port">Porta.</param>
/// <param name="Username">Usuário.</param>
/// <param name="Password">Senha (vai em PGPASSWORD, nunca na linha de comando).</param>
public sealed record PostgresConnection(string Host, int Port, string Username, string Password);

/// <summary>Pedido de restauração.</summary>
public sealed class DatabaseRestoreRequest
{
    /// <summary>Servidor.</summary>
    public required PostgresConnection Connection { get; init; }

    /// <summary>Arquivo de backup (.dump, .backup, .tar, .sql ou .zip).</summary>
    public required string DumpPath { get; init; }

    /// <summary>Arquivo dentro do ZIP, quando o backup é um ZIP.</summary>
    public string? ArchiveEntry { get; init; }

    /// <summary>Senha do ZIP digitada. Vazia: usa as senhas salvas nos backups.</summary>
    public string ArchivePassword { get; init; } = string.Empty;

    /// <summary>Banco de destino.</summary>
    public required string TargetDatabase { get; init; }

    /// <summary>Cria o banco antes de restaurar (ele não pode existir).</summary>
    public bool CreateDatabase { get; init; }

    /// <summary>Banco existente: apaga os objetos que estão no backup antes de recriá-los (--clean --if-exists).</summary>
    public bool CleanExisting { get; init; } = true;

    /// <summary>Ignora dono e permissões gravados no backup (--no-owner --no-acl).</summary>
    public bool SkipOwnership { get; init; } = true;

    /// <summary>Tudo ou nada: qualquer erro desfaz a restauração inteira.</summary>
    public bool SingleTransaction { get; init; } = true;

    /// <summary>Banco existente: guarda uma cópia dele antes de mexer.</summary>
    public bool SafetyBackup { get; init; } = true;
}

/// <summary>Resultado da restauração.</summary>
/// <param name="Succeeded">Deu certo.</param>
/// <param name="Message">Texto para a tela.</param>
/// <param name="SafetyBackupPath">Cópia feita antes de restaurar, quando houve.</param>
public sealed record DatabaseRestoreResult(bool Succeeded, string Message, string? SafetyBackupPath = null);

/// <summary>Regras de nome de banco do PostgreSQL usadas pela restauração.</summary>
public static partial class DatabaseNames
{
    private static readonly string[] Reserved = ["postgres", "template0", "template1"];

    /// <summary>Confere o nome; devolve o problema ou vazio.</summary>
    public static string Validate(string? name)
    {
        var trimmed = name?.Trim() ?? string.Empty;
        if (trimmed.Length == 0)
            return "Informe o nome do banco.";

        if (Encoding.UTF8.GetByteCount(trimmed) > 63)
            return "O nome do banco pode ter no máximo 63 caracteres.";

        if (!ValidName().IsMatch(trimmed))
            return "Use só letras sem acento, números, _ ou -, começando por letra ou _.";

        if (Reserved.Any(reserved => reserved.Equals(trimmed, StringComparison.OrdinalIgnoreCase)))
            return $"'{trimmed}' é um banco do sistema do PostgreSQL e não pode ser destino de restauração.";

        return string.Empty;
    }

    /// <summary>Nome entre aspas para SQL. Só para nomes já validados.</summary>
    public static string Quote(string name)
    {
        var trimmed = name.Trim();
        if (Validate(trimmed).Length > 0)
            throw new ArgumentException("Nome de banco inválido.", nameof(name));

        return "\"" + trimmed + "\"";
    }

    /// <summary>Sugere um nome a partir do arquivo (ex.: vendas_2026-12-17.dump → vendas_2026_12_17).</summary>
    public static string Suggest(string? fileName)
    {
        var baseName = Path.GetFileNameWithoutExtension(fileName ?? string.Empty);
        var builder = new StringBuilder();
        foreach (var ch in baseName.Normalize(NormalizationForm.FormD))
        {
            if (System.Globalization.CharUnicodeInfo.GetUnicodeCategory(ch) == System.Globalization.UnicodeCategory.NonSpacingMark)
                continue;

            builder.Append(char.IsAsciiLetterOrDigit(ch) || ch == '_' ? char.ToLowerInvariant(ch) : '_');
        }

        var suggestion = Regex.Replace(builder.ToString(), "_{2,}", "_").Trim('_');
        if (suggestion.Length == 0)
            suggestion = "restaurado";
        if (!char.IsAsciiLetter(suggestion[0]))
            suggestion = "db_" + suggestion;
        if (suggestion.Length > 63)
            suggestion = suggestion[..63].TrimEnd('_');

        return Validate(suggestion).Length == 0 ? suggestion : "restaurado";
    }

    [GeneratedRegex("^[A-Za-z_][A-Za-z0-9_-]*$", RegexOptions.CultureInvariant)]
    private static partial Regex ValidName();
}
