namespace CloudBackup.Domain.Abstractions;

/// <summary>
/// Identifica este computador além do nome: duas VMs clonadas podem ter o mesmo nome, mas não o mesmo identificador.
/// </summary>
public interface IInstallationIdentity
{
    /// <summary>Identificador desta instalação (32 caracteres hexadecimais).</summary>
    string Id { get; }

    /// <summary>Nome do computador.</summary>
    string ComputerName { get; }
}
