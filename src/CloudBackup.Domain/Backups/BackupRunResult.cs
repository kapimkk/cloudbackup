namespace CloudBackup.Domain.Backups;

/// <summary>
/// Resultado do disparo de backup.
/// Sucesso exige que toda tarefa selecionada tenha gerado artefato.
/// </summary>
public sealed class BackupRunResult
{
    private BackupRunResult(
        bool succeeded,
        int jobsConsidered,
        string message,
        IReadOnlyList<BackupArtifactResult> artifacts)
    {
        Succeeded = succeeded;
        JobsConsidered = jobsConsidered;
        Message = message;
        Artifacts = artifacts;
    }

    /// <summary>Verdadeiro quando todas as tarefas selecionadas concluíram.</summary>
    public bool Succeeded { get; }

    /// <summary>Quantidade de tarefas selecionadas para a execução.</summary>
    public int JobsConsidered { get; }

    /// <summary>Texto seguro para console e log. Não contém senha.</summary>
    public string Message { get; }

    /// <summary>Resultado de cada tarefa selecionada. Vazio quando nenhuma chegou a executar.</summary>
    public IReadOnlyList<BackupArtifactResult> Artifacts { get; }

    /// <summary>Cria um resultado bem-sucedido sem artefatos, por exemplo quando não há tarefa habilitada.</summary>
    public static BackupRunResult Success(int jobsConsidered, string message)
    {
        ArgumentNullException.ThrowIfNull(message);
        return new BackupRunResult(true, jobsConsidered, message, []);
    }

    /// <summary>Cria um resultado com falha antes de executar tarefas, por exemplo id inexistente.</summary>
    public static BackupRunResult Failure(string message)
    {
        ArgumentNullException.ThrowIfNull(message);
        return new BackupRunResult(false, 0, message, []);
    }

    /// <summary>
    /// Fecha uma execução. Falha se qualquer artefato falhou.
    /// </summary>
    public static BackupRunResult Finished(
        int jobsConsidered,
        string message,
        IReadOnlyList<BackupArtifactResult> artifacts)
    {
        ArgumentNullException.ThrowIfNull(message);
        ArgumentNullException.ThrowIfNull(artifacts);
        var succeeded = artifacts.Count > 0 && artifacts.All(artifact => artifact.Success);
        return new BackupRunResult(succeeded, jobsConsidered, message, artifacts);
    }
}
