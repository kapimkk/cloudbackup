namespace CloudBackup.Domain.Backups;

/// <summary>
/// Artefato intermediário de uma tarefa e um aviso que não impede o envio.
/// </summary>
public sealed record PreparedArtifact(string Path, string? Warning)
{
    /// <summary>Artefato sem aviso.</summary>
    public static PreparedArtifact Ready(string path)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(path);
        return new PreparedArtifact(path, null);
    }
}
