namespace CloudBackup.Domain.Abstractions;

/// <summary>
/// Pastas portáteis de trabalho e de artefatos, sempre sob a raiz da aplicação.
/// </summary>
public interface IBackupWorkspace
{
    /// <summary>Pasta <c>staging</c>, onde o artefato final espera a Fase 3.</summary>
    string StagingDirectory { get; }

    /// <summary>Cria <c>temp/{id}_{instante}</c> para uma execução de tarefa.</summary>
    string CreateJobWorkingDirectory(string jobId);

    /// <summary>Reserva um caminho livre dentro de staging, sem criar o arquivo.</summary>
    string ReserveStagingPath(string fileName);

    /// <summary>Move um arquivo para o destino. Se a unidade for outra, copia e apaga a origem.</summary>
    void MoveFileTo(string sourceFile, string destinationPath);

    /// <summary>Apaga a pasta de trabalho e o que restou dentro dela.</summary>
    Task DeleteWorkingDirectoryAsync(string workingDirectory, CancellationToken cancellationToken = default);
}
