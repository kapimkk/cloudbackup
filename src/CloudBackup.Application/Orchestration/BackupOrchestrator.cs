using System.Diagnostics;
using System.Globalization;
using System.Text;
using CloudBackup.Domain.Abstractions;
using CloudBackup.Domain.Backups;
using CloudBackup.Domain.Configuration;
using CloudBackup.Domain.Database;
using CloudBackup.Domain.Enums;
using CloudBackup.Domain.Monitoring;

namespace CloudBackup.Application.Orchestration;

/// <summary>
/// Executa as tarefas selecionadas: prepara a origem, compacta quando cabe e deixa o artefato em staging.
/// Uma falha não impede as tarefas seguintes. A pasta temp da tarefa é sempre removida.
/// </summary>
public sealed class BackupOrchestrator(
    IConfigService configService,
    IDbCommandTemplateProvider templateProvider,
    ILoggerService logger,
    IEnumerable<IBackupStrategy> strategies,
    ICompressionService compression,
    ICloudStorageService cloudStorage,
    IBackupWorkspace workspace,
    IArchiveProtector? protector = null,
    IBackupHistoryStore? history = null,
    IInterruptedUploadService? interrupted = null) : IBackupOrchestrator
{
    private readonly IReadOnlyList<IBackupStrategy> _strategies = strategies.ToList();

    /// <inheritdoc />
    public async Task<BackupRunResult> RunAsync(string? jobId = null, CancellationToken cancellationToken = default)
    {
        await logger.LogInformationAsync(BackupLogMessages.HeadlessTriggered, cancellationToken).ConfigureAwait(false);

        var config = await configService.LoadAsync(cancellationToken).ConfigureAwait(false);
        var templates = await templateProvider.GetAllAsync(cancellationToken).ConfigureAwait(false);
        var jobs = config.BackupJobs;

        var engineKeys = templates.Count == 0
            ? "nenhum"
            : string.Join(", ", templates.Select(template => template.EngineKey));

        await logger.LogInformationAsync(
                $"Tarefas carregadas: {jobs.Count.ToString(CultureInfo.InvariantCulture)}. Modelos de banco: {templates.Count.ToString(CultureInfo.InvariantCulture)} ({engineKeys}).",
                cancellationToken)
            .ConfigureAwait(false);

        foreach (var job in jobs)
            await LogLoadedJobAsync(job, templates, cancellationToken).ConfigureAwait(false);

        if (!string.IsNullOrWhiteSpace(jobId))
        {
            var match = jobs.FirstOrDefault(job => string.Equals(job.Id, jobId, StringComparison.OrdinalIgnoreCase));
            if (match is null)
            {
                var known = jobs.Count == 0
                    ? "não há tarefas no config.json"
                    : "ids conhecidos: " + string.Join(", ", jobs.Select(job => job.Id));
                var message = $"Nenhuma tarefa encontrada com o identificador '{jobId}'. {known}.";
                await logger.LogErrorAsync(message, cancellationToken: cancellationToken).ConfigureAwait(false);
                return BackupRunResult.Failure(message);
            }

            return await ExecuteSelectionAsync([match], cancellationToken).ConfigureAwait(false);
        }

        var enabled = jobs.Where(job => job.IsEnabled).ToList();
        if (enabled.Count == 0)
        {
            const string idle = "Nenhuma tarefa habilitada para executar.";
            await logger.LogWarningAsync(idle, cancellationToken).ConfigureAwait(false);
            return BackupRunResult.Success(0, idle);
        }

        return await ExecuteSelectionAsync(enabled, cancellationToken).ConfigureAwait(false);
    }

    private async Task<BackupRunResult> ExecuteSelectionAsync(
        IReadOnlyList<BackupJob> selected,
        CancellationToken cancellationToken)
    {
        await FinishInterruptedUploadsAsync(cancellationToken).ConfigureAwait(false);
        var artifacts = new List<BackupArtifactResult>(selected.Count);
        foreach (var job in selected)
        {
            cancellationToken.ThrowIfCancellationRequested();
            artifacts.Add(await ExecuteJobAsync(job, cancellationToken).ConfigureAwait(false));
        }

        var succeeded = artifacts.Count(artifact => artifact.Success);
        var failed = artifacts.Count - succeeded;
        var message = BuildSummary(succeeded, failed, artifacts);
        await logger.LogInformationAsync(message, cancellationToken).ConfigureAwait(false);
        return BackupRunResult.Finished(selected.Count, message, artifacts);
    }

    /// <summary>Termina primeiro o que ficou pela metade. Uma falha aqui não impede os backups de agora.</summary>
    private async Task FinishInterruptedUploadsAsync(CancellationToken cancellationToken)
    {
        if (interrupted is null)
            return;

        try
        {
            var finished = await interrupted.ResumeInterruptedAsync(cancellationToken).ConfigureAwait(false);
            if (finished > 0)
            {
                await logger.LogInformationAsync(
                        $"{finished.ToString(CultureInfo.InvariantCulture)} envio(s) interrompido(s) foram concluídos.",
                        cancellationToken)
                    .ConfigureAwait(false);
            }
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (Exception exception)
        {
            await logger.LogWarningAsync("Não foi possível continuar os envios interrompidos: " + exception.Message, cancellationToken)
                .ConfigureAwait(false);
        }
    }

    private async Task<string> ProtectIfNeededAsync(BackupJob job, string path, CancellationToken cancellationToken)
    {
        if (!job.EncryptZip)
            return path;

        // Sem senha disponível (cofre trancado, por exemplo) o backup falha: nunca vai aberto quando pediram senha.
        if (protector is null || string.IsNullOrEmpty(job.ZipPassword))
        {
            File.Delete(path);
            throw new Domain.Exceptions.BackupExecutionException(
                "O backup pede senha no ZIP, mas a senha não está disponível. Abra 2. Backups e digite a senha de novo. Nada foi enviado.");
        }

        return await protector.ProtectAsync(path, job.ZipPassword, cancellationToken).ConfigureAwait(false);
    }

    private async Task RecordAsync(BackupJob job, DateTimeOffset startedAt, TimeSpan total, TimeSpan upload, long size, string? failure)
    {
        if (history is null)
            return;

        await history.AppendAsync(
                new BackupHistoryEntry
                {
                    JobId = job.Id,
                    JobName = job.Name,
                    StartedAt = startedAt,
                    DurationSeconds = Math.Round(total.TotalSeconds, 1),
                    UploadSeconds = Math.Round(upload.TotalSeconds, 1),
                    SizeBytes = size,
                    Succeeded = failure is null,
                    Encrypted = job.EncryptZip,
                    Message = failure ?? string.Empty
                },
                CancellationToken.None)
            .ConfigureAwait(false);
    }

    private async Task<BackupArtifactResult> ExecuteJobAsync(BackupJob job, CancellationToken cancellationToken)
    {
        var started = Stopwatch.StartNew();
        var stamp = DateTimeOffset.Now;
        string? working = null;
        var uploading = new Stopwatch();
        long size = 0;

        try
        {
            cancellationToken.ThrowIfCancellationRequested();
            working = workspace.CreateJobWorkingDirectory(string.IsNullOrWhiteSpace(job.Id) ? job.Name : job.Id);
            var strategy = ResolveStrategy(job.Type);
            await logger.LogInformationAsync($"Iniciando tarefa '{job.Name}' ({job.Type}).", cancellationToken)
                .ConfigureAwait(false);

            var prepared = await strategy.PrepareSourceArtifactAsync(job, working, cancellationToken).ConfigureAwait(false);
            var finalPath = await PublishArtifactAsync(job, prepared.Path, stamp, cancellationToken).ConfigureAwait(false);
            finalPath = await ProtectIfNeededAsync(job, finalPath, cancellationToken).ConfigureAwait(false);
            size = new FileInfo(finalPath).Length;
            if (size <= 0)
                throw new Domain.Exceptions.BackupExecutionException($"O artefato final ficou vazio: {finalPath}");

            uploading.Start();
            await cloudStorage.UploadAsync(finalPath, job, cancellationToken).ConfigureAwait(false);
            uploading.Stop();
            await DeleteLocalCopyIfNeededAsync(job, finalPath, cancellationToken).ConfigureAwait(false);
            await ApplyRetentionSafelyAsync(job, cancellationToken).ConfigureAwait(false);

            started.Stop();
            await logger.LogInformationAsync(
                    $"Tarefa '{job.Name}' concluída. Artefato: {finalPath}. Tamanho: {UsageText.Bytes(size)}. Duração: {UsageText.Duration(started.Elapsed)} (envio: {UsageText.Duration(uploading.Elapsed)}).",
                    cancellationToken)
                .ConfigureAwait(false);
            await RecordAsync(job, stamp, started.Elapsed, uploading.Elapsed, size, failure: null).ConfigureAwait(false);
            return BackupArtifactResult.Ok(job.Id, job.Name, finalPath, size, started.Elapsed, prepared.Warning);
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (Exception exception)
        {
            started.Stop();
            await logger.LogErrorAsync($"Tarefa '{job.Name}' falhou.", exception, cancellationToken).ConfigureAwait(false);
            await RecordAsync(job, stamp, started.Elapsed, uploading.Elapsed, size, exception.Message).ConfigureAwait(false);
            return BackupArtifactResult.Fail(job.Id, job.Name, started.Elapsed, exception.Message);
        }
        finally
        {
            if (working is not null)
            {
                try
                {
                    await workspace.DeleteWorkingDirectoryAsync(working, CancellationToken.None).ConfigureAwait(false);
                }
                catch (Exception cleanup)
                {
                    await logger.LogWarningAsync(
                            $"Não foi possível remover a pasta temporária '{working}': {cleanup.Message}",
                            CancellationToken.None)
                        .ConfigureAwait(false);
                }
            }
        }
    }

    private async Task DeleteLocalCopyIfNeededAsync(BackupJob job, string finalPath, CancellationToken cancellationToken)
    {
        if (job.KeepLocalCopy)
        {
            await logger.LogInformationAsync($"Cópia local mantida após o envio: {finalPath}.", cancellationToken)
                .ConfigureAwait(false);
            return;
        }

        try
        {
            File.Delete(finalPath);
            await logger.LogInformationAsync($"Cópia local removida após o envio: {finalPath}.", cancellationToken)
                .ConfigureAwait(false);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            await logger.LogWarningAsync(
                    $"Envio concluído, mas a cópia local não foi apagada: {exception.Message}",
                    cancellationToken)
                .ConfigureAwait(false);
        }
    }

    private async Task ApplyRetentionSafelyAsync(BackupJob job, CancellationToken cancellationToken)
    {
        try
        {
            await cloudStorage.ApplyRetentionPolicyAsync(job, cancellationToken).ConfigureAwait(false);
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (Exception exception)
        {
            await logger.LogWarningAsync(
                    $"Envio concluído, mas a retenção no Drive falhou para '{job.Name}': {exception.Message}",
                    cancellationToken)
                .ConfigureAwait(false);
        }
    }

    private async Task<string> PublishArtifactAsync(
        BackupJob job,
        string preparedPath,
        DateTimeOffset stamp,
        CancellationToken cancellationToken)
    {
        if (job.Type == BackupJobType.Database)
            return MovePrepared(preparedPath, ArtifactNames.Create(job.Name, stamp, Path.GetExtension(preparedPath)));

        var shouldZip = job.Type == BackupJobType.FilesAndFolders || job.CompressToZip;
        if (!shouldZip)
        {
            var extension = Path.GetExtension(preparedPath);
            var target = workspace.ReserveStagingPath(ArtifactNames.Create(job.Name, stamp, extension));
            workspace.MoveFileTo(preparedPath, target);
            return target;
        }

        if (job.Type == BackupJobType.FilesAndFolders && !job.CompressToZip)
        {
            await logger.LogInformationAsync(
                    $"A tarefa '{job.Name}' é de arquivos e será compactada em ZIP mesmo com a opção desligada.",
                    cancellationToken)
                .ConfigureAwait(false);
        }

        IReadOnlyList<string> inputs = job.Type == BackupJobType.FilesAndFolders
            ? await ReadManifestAsync(preparedPath, cancellationToken).ConfigureAwait(false)
            : [preparedPath];

        var zipPath = workspace.ReserveStagingPath(ArtifactNames.Create(job.Name, stamp, ".zip"));
        return await compression.CompressAsync(inputs, zipPath, progress: null, cancellationToken).ConfigureAwait(false);
    }

    private string MovePrepared(string preparedPath, string fileName)
    {
        var target = workspace.ReserveStagingPath(fileName);
        workspace.MoveFileTo(preparedPath, target);
        return target;
    }

    private static async Task<IReadOnlyList<string>> ReadManifestAsync(string manifestPath, CancellationToken cancellationToken)
    {
        if (!File.Exists(manifestPath))
            throw new Domain.Exceptions.BackupExecutionException("O manifesto de arquivos da tarefa não foi encontrado.");

        var lines = await File.ReadAllLinesAsync(manifestPath, cancellationToken).ConfigureAwait(false);
        var paths = lines.Where(line => !string.IsNullOrWhiteSpace(line)).Select(line => line.Trim()).ToList();
        if (paths.Count == 0)
            throw new Domain.Exceptions.BackupExecutionException("O manifesto de arquivos da tarefa está vazio.");

        return paths;
    }

    private IBackupStrategy ResolveStrategy(BackupJobType type)
    {
        var strategy = _strategies.FirstOrDefault(candidate => candidate.SupportedType == type);
        if (strategy is null)
            throw new Domain.Exceptions.BackupExecutionException($"Não há estratégia de backup para o tipo {type}.");

        return strategy;
    }

    private async Task LogLoadedJobAsync(
        BackupJob job,
        IReadOnlyList<DbCommandTemplate> templates,
        CancellationToken cancellationToken)
    {
        var line = new StringBuilder();
        line.Append("Tarefa carregada: ");
        line.Append(job.Name);
        line.Append(" | id=");
        line.Append(job.Id);
        line.Append(" | tipo=");
        line.Append(job.Type);
        line.Append(" | habilitada=");
        line.Append(job.IsEnabled ? "sim" : "não");
        line.Append(" | compactar=");
        line.Append(job.CompressToZip ? "sim" : "não");
        line.Append(" | retenção=");
        line.Append(job.RetentionCount.ToString(CultureInfo.InvariantCulture));

        if (job.Type == BackupJobType.Database && job.DatabaseConfig is not null)
        {
            var database = job.DatabaseConfig;
            var template = templates.FirstOrDefault(candidate =>
                string.Equals(candidate.EngineKey, database.EngineKey, StringComparison.OrdinalIgnoreCase));

            line.Append(" | motor=");
            line.Append(database.EngineKey);
            line.Append(" | host=");
            line.Append(database.Host);
            line.Append(" | porta=");
            line.Append(database.Port.ToString(CultureInfo.InvariantCulture));
            line.Append(" | banco=");
            line.Append(database.BackupAllDatabases
                ? "todos"
                : string.Join(", ", database.SelectedDatabases));
            line.Append(" | modelo=");
            line.Append(template is null ? "ausente" : "encontrado");
        }
        else
        {
            var pathCount = job.SourcePaths.Count(path => !string.IsNullOrWhiteSpace(path));
            line.Append(" | caminhos=");
            line.Append(pathCount.ToString(CultureInfo.InvariantCulture));
        }

        await logger.LogInformationAsync(line.ToString(), cancellationToken).ConfigureAwait(false);
    }

    private static string BuildSummary(int succeeded, int failed, IReadOnlyList<BackupArtifactResult> artifacts)
    {
        var builder = new StringBuilder();
        builder.Append("Execução local concluída. Sucesso: ");
        builder.Append(succeeded.ToString(CultureInfo.InvariantCulture));
        builder.Append(". Falha: ");
        builder.Append(failed.ToString(CultureInfo.InvariantCulture));
        builder.Append('.');

        foreach (var artifact in artifacts)
        {
            builder.Append(' ');
            builder.Append(artifact.JobName);
            if (artifact.Success)
            {
                builder.Append(" → ");
                builder.Append(artifact.FinalFilePath);
                builder.Append(" (");
                builder.Append(UsageText.Bytes(artifact.FileSizeBytes));
                builder.Append(" em ");
                builder.Append(UsageText.Duration(artifact.Duration));
                builder.Append(')');
                if (!string.IsNullOrWhiteSpace(artifact.Warning))
                {
                    builder.Append(". ");
                    builder.Append(artifact.Warning);
                }
            }
            else
            {
                builder.Append(": ");
                builder.Append(artifact.ErrorMessage);
            }
        }

        return builder.ToString();
    }
}
