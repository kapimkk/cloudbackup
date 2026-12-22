using System.Globalization;
using CloudBackup.Domain.Abstractions;
using CloudBackup.Domain.Configuration;
using CloudBackup.Domain.Enums;
using CloudBackup.Domain.Exceptions;
using CloudBackup.Domain.Monitoring;
using CloudBackup.Infrastructure.Security;
using Google;
using Google.Apis.Drive.v3;
using Google.Apis.Http;
using Google.Apis.Services;
using Google.Apis.Upload;
using DriveFile = Google.Apis.Drive.v3.Data.File;

namespace CloudBackup.Infrastructure.GoogleDrive;

/// <summary>
/// Envia artefatos ao Google Drive em blocos e aplica a retenção da tarefa.
/// </summary>
public sealed class GoogleDriveStorageService(
    IConfigService configService,
    IGoogleDriveAuthProvider authProvider,
    IRuntimeContext runtime,
    ILoggerService logger,
    IInstallationIdentity? identity = null,
    UploadSessionStore? sessions = null) : ICloudStorageService, IDriveRestoreService, IDriveUploadFolderService, IInterruptedUploadService
{
    private readonly IInstallationIdentity _identity = identity ?? new InstallationIdentity();

    /// <summary>Nome do computador gravado nos arquivos e usado na subpasta por computador.</summary>
    public static string ComputerName => Environment.MachineName;

    /// <summary>Troca o transporte HTTP. Só os testes usam, para simular o Drive.</summary>
    public Google.Apis.Http.IHttpClientFactory? HttpClientFactory { get; init; }

    /// <summary>Bloco de 10 MiB, múltiplo do mínimo exigido pelo upload resumível.</summary>
    public const int UploadChunkSize = 10 * 1024 * 1024;

    private const string FolderMimeType = DriveFileQuery.FolderMimeType;

    /// <inheritdoc />
    public async Task UploadAsync(
        string localFilePath,
        BackupJob job,
        CancellationToken cancellationToken = default,
        IProgress<double>? progress = null)
    {
        ArgumentNullException.ThrowIfNull(job);
        if (string.IsNullOrWhiteSpace(localFilePath) || !File.Exists(localFilePath))
            throw new BackupExecutionException("O artefato local para envio não foi encontrado.");

        var config = await configService.LoadAsync(cancellationToken).ConfigureAwait(false);
        var settings = config.GoogleDrive ?? new GoogleDriveSettings();
        var targetFolderId = RequireFolderId(settings);
        RequireUploadSettings(settings);
        var expectedEveryHours = config.Schedule?.LongestGapHours() ?? 0;
        var length = new FileInfo(localFilePath).Length;
        var localMd5 = await ComputeMd5Async(localFilePath, cancellationToken).ConfigureAwait(false);
        await using var stream = new FileStream(
            localFilePath,
            FileMode.Open,
            FileAccess.Read,
            FileShare.Read,
            bufferSize: 81920,
            FileOptions.Asynchronous | FileOptions.SequentialScan);

        await UsingServiceAsync(settings, async service =>
        {
            var folderId = await ResolveDestinationAsync(service, settings, job, cancellationToken).ConfigureAwait(false);
            await UploadWithRetryAsync(service, stream, length, localMd5, localFilePath, folderId, targetFolderId, expectedEveryHours, job, progress, cancellationToken)
                .ConfigureAwait(false);
            return true;
        }, cancellationToken).ConfigureAwait(false);
    }

    /// <inheritdoc />
    public async Task ApplyRetentionPolicyAsync(BackupJob job, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(job);
        if (job.RetentionCount <= 0)
        {
            await logger.LogInformationAsync(
                    $"Retenção da tarefa '{job.Name}' está em zero. Nenhum arquivo antigo será apagado no Drive.",
                    cancellationToken)
                .ConfigureAwait(false);
            return;
        }

        if (string.IsNullOrWhiteSpace(job.Id) && string.IsNullOrWhiteSpace(job.Name))
        {
            await logger.LogWarningAsync(
                    "Retenção ignorada: a tarefa não tem identificador nem nome, então nenhum arquivo do Drive seria um alvo seguro.",
                    cancellationToken)
                .ConfigureAwait(false);
            return;
        }

        var settings = await LoadSettingsAsync(cancellationToken).ConfigureAwait(false);
        var folderId = RequireFolderId(settings);
        await UsingServiceAsync(settings, async service =>
        {
            var files = await ListRetentionCandidatesAsync(service, folderId, job, cancellationToken).ConfigureAwait(false);
            var ordered = files
                .GroupBy(file => file.Id, StringComparer.Ordinal)
                .Select(group => group.First())
                .OrderByDescending(file => file.CreatedTimeDateTimeOffset ?? DateTimeOffset.MaxValue)
                .ToList();

            if (ordered.Count <= job.RetentionCount)
            {
                await logger.LogInformationAsync(
                        $"Retenção da tarefa '{job.Name}': {ordered.Count.ToString(CultureInfo.InvariantCulture)} arquivo(s) no Drive, limite {job.RetentionCount.ToString(CultureInfo.InvariantCulture)}. Nada a apagar.",
                        cancellationToken)
                    .ConfigureAwait(false);
                return true;
            }

            foreach (var oldFile in ordered.Skip(job.RetentionCount))
            {
                cancellationToken.ThrowIfCancellationRequested();
                if (string.IsNullOrWhiteSpace(oldFile.Id))
                    continue;

                var delete = service.Files.Delete(oldFile.Id);
                delete.SupportsAllDrives = true;
                await GoogleApiRetry.ExecuteAsync(() => delete.ExecuteAsync(cancellationToken), logger, cancellationToken)
                    .ConfigureAwait(false);
                await logger.LogInformationAsync(
                        $"Backup antigo removido do Drive: {oldFile.Name} (id {oldFile.Id}).",
                        cancellationToken)
                    .ConfigureAwait(false);
            }

            return true;
        }, cancellationToken).ConfigureAwait(false);
    }

    /// <inheritdoc />
    public async Task<(bool IsValid, string AccountEmail, string ErrorMessage)> TestConnectionAsync(
        CancellationToken cancellationToken = default)
    {
        try
        {
            var settings = await LoadSettingsAsync(cancellationToken).ConfigureAwait(false);
            return await UsingServiceAsync(settings, async service =>
            {
                var aboutRequest = service.About.Get();
                aboutRequest.Fields = "user(emailAddress,displayName)";
                var about = await GoogleApiRetry.ExecuteAsync(
                        () => aboutRequest.ExecuteAsync(cancellationToken),
                        logger,
                        cancellationToken)
                    .ConfigureAwait(false);
                var email = about.User?.EmailAddress ?? string.Empty;

                if (string.IsNullOrWhiteSpace(settings.TargetFolderId))
                {
                    return (false, email, "Informe o ID da pasta de destino no Google Drive.");
                }

                var folderRequest = service.Files.Get(settings.TargetFolderId.Trim());
                folderRequest.SupportsAllDrives = true;
                folderRequest.Fields = "id,name,mimeType,capabilities(canAddChildren)";
                Google.Apis.Drive.v3.Data.File folder;
                try
                {
                    folder = await GoogleApiRetry.ExecuteAsync(
                            () => folderRequest.ExecuteAsync(cancellationToken),
                            logger,
                            cancellationToken)
                        .ConfigureAwait(false);
                }
                catch (GoogleApiException exception) when (exception.HttpStatusCode is System.Net.HttpStatusCode.NotFound or System.Net.HttpStatusCode.Forbidden)
                {
                    return (false, email, FolderNotVisible(email, settings.TargetFolderId.Trim(), settings.AuthType));
                }

                if (!string.Equals(folder.MimeType, FolderMimeType, StringComparison.Ordinal))
                {
                    return (false, email, $"O ID informado não é uma pasta do Drive. Nome encontrado: {folder.Name}.");
                }

                if (folder.Capabilities?.CanAddChildren == false)
                {
                    return (false, email, $"A pasta '{folder.Name}' não permite novos arquivos para esta conta.");
                }

                await logger.LogInformationAsync(
                        $"Conexão com o Google Drive confirmada. Conta: {email}. Pasta: {folder.Name}.",
                        cancellationToken)
                    .ConfigureAwait(false);
                return (true, email, string.Empty);
            }, cancellationToken).ConfigureAwait(false);
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (Exception exception)
        {
            var message = exception is BackupExecutionException ? exception.Message : DescribeFailure(exception);
            await logger.LogErrorAsync("Teste de conexão com o Google Drive falhou. " + message, cancellationToken: cancellationToken)
                .ConfigureAwait(false);
            return (false, string.Empty, message);
        }
    }

    /// <inheritdoc />
    public async Task<(bool Success, string Message)> SignOutAsync(CancellationToken cancellationToken = default)
    {
        try
        {
            await authProvider.ForgetOAuthTokenAsync(cancellationToken).ConfigureAwait(false);
            return (true, "Conta Google desconectada deste computador.");
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            return (false, "Não foi possível apagar a autorização na pasta tokens: " + exception.Message);
        }
    }

    /// <inheritdoc />
    public async Task<(bool Success, string Message)> AuthorizeAccountAsync(CancellationToken cancellationToken = default)
    {
        try
        {
            var settings = await LoadSettingsAsync(cancellationToken).ConfigureAwait(false);
            if (settings.AuthType == AuthType.ServiceAccount)
            {
                await UsingServiceAsync(settings, _ => Task.FromResult(true), cancellationToken).ConfigureAwait(false);
                const string message = "Conta de serviço lida. Esse modo não abre o navegador. Use o teste de conexão para validar a pasta.";
                await logger.LogInformationAsync(message, cancellationToken).ConfigureAwait(false);
                return (true, message);
            }

            await UsingServiceAsync(settings, _ => Task.FromResult(true), cancellationToken).ConfigureAwait(false);
            var success = "Conta Google autorizada. O token ficou na pasta tokens, ao lado do executável.";
            await logger.LogInformationAsync(success, cancellationToken).ConfigureAwait(false);
            return (true, success);
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (Exception exception)
        {
            var message = exception is BackupExecutionException ? exception.Message : DescribeFailure(exception);
            await logger.LogErrorAsync(message, cancellationToken: cancellationToken).ConfigureAwait(false);
            return (false, message);
        }
    }

    private async Task UploadWithRetryAsync(
        DriveService service,
        FileStream stream,
        long length,
        string localMd5,
        string localFilePath,
        string folderId,
        string targetFolderId,
        int expectedEveryHours,
        BackupJob job,
        IProgress<double>? progress,
        CancellationToken cancellationToken)
    {
        const int maxFailures = 8;
        var name = Path.GetFileName(localFilePath);
        var sessionUri = sessions is null
            ? null
            : await sessions.FindAsync(localFilePath, length, localMd5, targetFolderId, cancellationToken).ConfigureAwait(false);
        if (sessionUri is not null)
        {
            await logger.LogInformationAsync($"Continuando o envio interrompido de {name} de onde parou.", cancellationToken)
                .ConfigureAwait(false);
        }

        Exception? last = null;
        long confirmed = 0;
        var mismatches = 0;
        for (var failures = 0; failures < maxFailures;)
        {
            cancellationToken.ThrowIfCancellationRequested();
            stream.Position = 0;
            var upload = service.Files.Create(
                new DriveFile { Name = name, Parents = [folderId], AppProperties = FileProperties(job, expectedEveryHours) },
                stream,
                MimeType(localFilePath));
            upload.SupportsAllDrives = true;
            upload.Fields = "id,name,size,md5Checksum";
            upload.ChunkSize = UploadChunkSize;
            var milestones = new UploadMilestones(logger, length, progress);
            upload.ProgressChanged += milestones.OnProgress;
            upload.UploadSessionData += data => sessionUri = data.UploadUri;

            IUploadProgress? result = null;
            Exception? failure = null;
            var resumed = sessionUri is not null;
            try
            {
                if (sessionUri is null)
                {
                    // O endereço da sessão é guardado antes do primeiro bloco: se o computador desligar no meio,
                    // a próxima execução continua deste ponto.
                    sessionUri = await upload.InitiateSessionAsync(cancellationToken).ConfigureAwait(false);
                    await RememberSessionAsync(localFilePath, length, localMd5, targetFolderId, job, sessionUri).ConfigureAwait(false);
                }

                result = await upload.ResumeAsync(sessionUri, cancellationToken).ConfigureAwait(false);
                failure = result.Exception;
            }
            catch (Exception exception) when (exception is not OperationCanceledException)
            {
                failure = exception;
            }

            cancellationToken.ThrowIfCancellationRequested();
            if (result?.Status == UploadStatus.Completed)
            {
                milestones.EnsureComplete(result.BytesSent);
                await ForgetSessionAsync(localFilePath).ConfigureAwait(false);
                var problem = await VerifyUploadAsync(service, upload.ResponseBody, length, localMd5, cancellationToken)
                    .ConfigureAwait(false);
                if (problem is null)
                {
                    await logger.LogInformationAsync(
                            $"Upload concluído no Google Drive: {name} (conferido: {length.ToString(CultureInfo.InvariantCulture)} bytes, MD5 igual ao arquivo local).",
                            cancellationToken)
                        .ConfigureAwait(false);
                    return;
                }

                last = new BackupExecutionException("O arquivo no Drive não confere com o local: " + problem);
                await logger.LogWarningAsync($"Upload de {name} não conferiu ({problem}). Enviando de novo.", cancellationToken)
                    .ConfigureAwait(false);
                sessionUri = null;
                confirmed = 0;
                if (++mismatches < 3)
                    continue;

                throw last;
            }

            failure ??= new BackupExecutionException($"O upload para o Google Drive não foi concluído. Estado: {result?.Status}.");
            last = failure;

            // Sessão vencida ou de outra conta: começa um envio novo, sem contar como falha de rede.
            if (resumed && sessionUri is not null && IsDeadSession(failure))
            {
                await logger.LogWarningAsync($"O envio anterior de {name} não pode mais ser continuado. Recomeçando.", cancellationToken)
                    .ConfigureAwait(false);
                sessionUri = null;
                confirmed = 0;
                failures++;
                await ForgetSessionAsync(localFilePath).ConfigureAwait(false);
                continue;
            }

            if (!IsRetryableUpload(failure))
            {
                await ForgetSessionAsync(localFilePath).ConfigureAwait(false);
                System.Runtime.ExceptionServices.ExceptionDispatchInfo.Capture(failure).Throw();
            }

            // Se avançou desde a última queda, a conta de tentativas recomeça: conexão ruim atrasa, mas não desiste.
            var sent = result?.BytesSent ?? 0;
            failures = sent > confirmed ? 1 : failures + 1;
            confirmed = Math.Max(confirmed, sent);
            if (failures < maxFailures)
                await DelayRetryAsync(failures - 1, failure, confirmed, length, cancellationToken).ConfigureAwait(false);
        }

        throw new BackupExecutionException(
            "O upload para o Google Drive falhou depois de várias tentativas. O arquivo ficou guardado e o envio continua de onde parou na próxima execução.",
            last ?? new InvalidOperationException("Falha de upload sem detalhe."));
    }

    private Dictionary<string, string> FileProperties(BackupJob job, int expectedEveryHours)
    {
        var properties = new Dictionary<string, string>();
        void Add(string key, string? value) => properties[key] = DriveFileQuery.FitProperty(key, value);

        Add(DriveFileQuery.JobIdProperty, job.Id);
        Add(DriveFileQuery.JobNameProperty, job.Name);
        Add(DriveFileQuery.MachineProperty, ComputerName);
        Add(DriveFileQuery.InstallationProperty, _identity.Id);
        Add(DriveFileQuery.KindProperty, job.Type == BackupJobType.Database ? RemoteBackupFile.DatabaseKind : RemoteBackupFile.FilesKind);
        if (expectedEveryHours > 0)
            Add(DriveFileQuery.IntervalProperty, expectedEveryHours.ToString(CultureInfo.InvariantCulture));
        return properties;
    }

    private Task RememberSessionAsync(string localFilePath, long length, string md5, string targetFolderId, BackupJob job, Uri uri) =>
        sessions is null
            ? Task.CompletedTask
            : sessions.SaveAsync(new UploadSession
            {
                LocalFile = localFilePath,
                Length = length,
                Md5 = md5,
                JobId = job.Id,
                TargetFolderId = targetFolderId,
                SessionUri = uri.AbsoluteUri,
                StartedAt = DateTimeOffset.Now
            });

    private Task ForgetSessionAsync(string localFilePath) => sessions?.RemoveAsync(localFilePath) ?? Task.CompletedTask;

    private static bool IsDeadSession(Exception exception) =>
        exception is GoogleApiException { HttpStatusCode: >= System.Net.HttpStatusCode.BadRequest and < System.Net.HttpStatusCode.InternalServerError } google
        && google.HttpStatusCode is not (System.Net.HttpStatusCode.TooManyRequests or System.Net.HttpStatusCode.RequestTimeout);

    private static bool IsRetryableUpload(Exception exception) =>
        GoogleApiRetry.IsTransient(exception)
        || exception is IOException or TaskCanceledException or TimeoutException
        || exception is GoogleApiException { HttpStatusCode: System.Net.HttpStatusCode.RequestTimeout };

    /// <inheritdoc />
    public async Task<int> ResumeInterruptedAsync(CancellationToken cancellationToken = default)
    {
        if (sessions is null)
            return 0;

        var finished = 0;
        var pending = await sessions.ReadAsync(cancellationToken).ConfigureAwait(false);
        if (pending.Count == 0)
            return 0;

        var config = await configService.LoadAsync(cancellationToken).ConfigureAwait(false);
        foreach (var session in pending)
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (!File.Exists(session.LocalFile))
            {
                await sessions.RemoveAsync(session.LocalFile).ConfigureAwait(false);
                continue;
            }

            // Os avulsos do Envio rápido têm o próprio botão Tentar enviar de novo.
            var job = config.BackupJobs.FirstOrDefault(candidate => string.Equals(candidate.Id, session.JobId, StringComparison.OrdinalIgnoreCase));
            if (job is null || IsInUse(session.LocalFile))
                continue;

            if (DateTimeOffset.Now - session.StartedAt > UploadSessionStore.Lifetime)
            {
                await sessions.RemoveAsync(session.LocalFile).ConfigureAwait(false);
                continue;
            }

            var name = Path.GetFileName(session.LocalFile);
            try
            {
                await UploadAsync(session.LocalFile, job, cancellationToken).ConfigureAwait(false);
                finished++;
                if (!job.KeepLocalCopy)
                    File.Delete(session.LocalFile);
            }
            catch (Exception exception) when (exception is not OperationCanceledException)
            {
                await logger.LogWarningAsync($"O envio interrompido de {name} ainda não terminou: {exception.Message}", cancellationToken)
                    .ConfigureAwait(false);
            }
        }

        return finished;
    }

    /// <summary>Outro processo do CloudBackup está enviando este arquivo agora.</summary>
    private static bool IsInUse(string path)
    {
        try
        {
            using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.None);
            return false;
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            return true;
        }
    }

    /// <inheritdoc />
    public async Task<DriveQuota?> GetQuotaAsync(CancellationToken cancellationToken = default)
    {
        var settings = await LoadSettingsAsync(cancellationToken).ConfigureAwait(false);
        return await UsingServiceAsync(settings, async service =>
        {
            var request = service.About.Get();
            request.Fields = "storageQuota(limit,usage)";
            var about = await GoogleApiRetry.ExecuteAsync(() => request.ExecuteAsync(cancellationToken), logger, cancellationToken)
                .ConfigureAwait(false);
            return about.StorageQuota?.Usage is long usage ? new DriveQuota(about.StorageQuota.Limit, usage) : null;
        }, cancellationToken).ConfigureAwait(false);
    }

    /// <summary>MD5 em hexadecimal minúsculo, no mesmo formato do campo md5Checksum do Drive.</summary>
    public static async Task<string> ComputeMd5Async(string path, CancellationToken cancellationToken)
    {
        await using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read, 81920, FileOptions.Asynchronous | FileOptions.SequentialScan);
        var hash = await System.Security.Cryptography.MD5.HashDataAsync(stream, cancellationToken).ConfigureAwait(false);
        return Convert.ToHexString(hash).ToLowerInvariant();
    }

    /// <summary>Compara tamanho e MD5 do arquivo criado no Drive. Nulo quando confere.</summary>
    private async Task<string?> VerifyUploadAsync(DriveService service, DriveFile? created, long length, string localMd5, CancellationToken cancellationToken)
    {
        if (created?.Id is null)
            return "o Drive não devolveu o arquivo criado";

        var remote = created;
        if (remote.Md5Checksum is null || remote.Size is null)
        {
            var get = service.Files.Get(created.Id);
            get.SupportsAllDrives = true;
            get.Fields = "id,name,size,md5Checksum";
            remote = await GoogleApiRetry.ExecuteAsync(() => get.ExecuteAsync(cancellationToken), logger, cancellationToken).ConfigureAwait(false);
        }

        string? problem = null;
        if (remote.Size is long size && size != length)
            problem = $"tamanho {size} no Drive, {length} no computador";
        else if (!string.IsNullOrEmpty(remote.Md5Checksum) && !string.Equals(remote.Md5Checksum, localMd5, StringComparison.OrdinalIgnoreCase))
            problem = "MD5 diferente";

        if (problem is not null)
        {
            try
            {
                var delete = service.Files.Delete(created.Id);
                delete.SupportsAllDrives = true;
                await delete.ExecuteAsync(cancellationToken).ConfigureAwait(false);
            }
            catch (Exception exception) when (exception is not OperationCanceledException)
            {
                await logger.LogWarningAsync("Não foi possível remover a cópia ruim do Drive: " + exception.Message, cancellationToken)
                    .ConfigureAwait(false);
            }
        }

        return problem;
    }

    /// <inheritdoc />
    public async Task<bool> HasJobBackupAsync(string jobId, CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(jobId))
            return false;

        var settings = await LoadSettingsAsync(cancellationToken).ConfigureAwait(false);
        RequireFolderId(settings);
        return await UsingServiceAsync(settings, async service =>
        {
            var files = await ListAsync(service, DriveFileQuery.ByJobIdAnywhere(jobId.Trim()), cancellationToken).ConfigureAwait(false);
            return files.Count > 0;
        }, cancellationToken).ConfigureAwait(false);
    }

    /// <inheritdoc />
    public async Task<IReadOnlyList<RemoteBackupFile>> ListBackupsAsync(CancellationToken cancellationToken = default)
    {
        var settings = await LoadSettingsAsync(cancellationToken).ConfigureAwait(false);
        var folderId = RequireFolderId(settings);
        return await UsingServiceAsync(settings, async service =>
        {
            // Arquivos antigos, enviados antes da configuração de envio, ficam soltos na raiz do destino.
            var query = $"'{DriveFileQuery.Escape(folderId)}' in parents and trashed = false and mimeType != '{FolderMimeType}'";
            var files = (await ListAsync(service, query, cancellationToken, "nextPageToken, files(id,name,size,createdTime,md5Checksum,appProperties)")
                    .ConfigureAwait(false))
                .Select(file => ToRemoteFile(file))
                .ToList();

            if (settings.Upload?.IsConfigured == true)
            {
                var root = await ResolveUploadRootAsync(service, settings, create: false, cancellationToken).ConfigureAwait(false);
                if (root is not null)
                    files.AddRange(await ListTreeAsync(service, root, settings.Upload.FolderName.Trim(), cancellationToken).ConfigureAwait(false));
            }

            return (IReadOnlyList<RemoteBackupFile>)files
                .GroupBy(file => file.Id, StringComparer.Ordinal)
                .Select(group => group.First())
                .OrderByDescending(file => file.CreatedTime ?? DateTimeOffset.MinValue)
                .ToList();
        }, cancellationToken).ConfigureAwait(false);
    }

    /// <inheritdoc />
    public async Task DownloadAsync(
        RemoteBackupFile file,
        string destinationPath,
        IProgress<double>? progress = null,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(file);
        if (string.IsNullOrWhiteSpace(destinationPath))
            throw new BackupExecutionException("Escolha onde salvar o arquivo baixado.");

        var settings = await LoadSettingsAsync(cancellationToken).ConfigureAwait(false);
        var directory = Path.GetDirectoryName(Path.GetFullPath(destinationPath));
        if (!string.IsNullOrEmpty(directory))
            Directory.CreateDirectory(directory);

        var partial = destinationPath + ".part";
        try
        {
            await DownloadCheckedAsync(settings, file, partial, destinationPath, progress, cancellationToken).ConfigureAwait(false);
        }
        catch
        {
            DeletePartial(partial);
            throw;
        }

        progress?.Report(1);
        await logger.LogInformationAsync($"Backup baixado do Google Drive e conferido: {file.Name} → {destinationPath}.", cancellationToken)
            .ConfigureAwait(false);
    }

    private static void DeletePartial(string path)
    {
        try
        {
            File.Delete(path);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
        }
    }

    private Task DownloadCheckedAsync(
        GoogleDriveSettings settings,
        RemoteBackupFile file,
        string partial,
        string destinationPath,
        IProgress<double>? progress,
        CancellationToken cancellationToken) =>
        UsingServiceAsync(settings, async service =>
        {
            var request = service.Files.Get(file.Id);
            request.SupportsAllDrives = true;
            request.MediaDownloader.ProgressChanged += downloadProgress =>
            {
                if (file.Size is > 0)
                    progress?.Report(Math.Clamp(downloadProgress.BytesDownloaded / (double)file.Size.Value, 0, 1));
            };

            await using (var stream = new FileStream(partial, FileMode.Create, FileAccess.Write, FileShare.None))
            {
                var result = await request.DownloadAsync(stream, cancellationToken).ConfigureAwait(false);
                cancellationToken.ThrowIfCancellationRequested();
                if (result.Status != Google.Apis.Download.DownloadStatus.Completed)
                {
                    throw new BackupExecutionException(
                        "O download de '" + file.Name + "' não terminou: " + (result.Exception?.Message ?? "sem detalhe."));
                }
            }

            var downloaded = new FileInfo(partial).Length;
            if (file.Size is long expected && expected != downloaded)
            {
                File.Delete(partial);
                throw new BackupExecutionException($"O download de '{file.Name}' veio incompleto ({downloaded} de {expected} bytes).");
            }

            if (!string.IsNullOrEmpty(file.Md5))
            {
                var md5 = await ComputeMd5Async(partial, cancellationToken).ConfigureAwait(false);
                if (!string.Equals(md5, file.Md5, StringComparison.OrdinalIgnoreCase))
                {
                    File.Delete(partial);
                    throw new BackupExecutionException($"O download de '{file.Name}' não confere com o Drive (MD5 diferente).");
                }
            }

            File.Move(partial, destinationPath, overwrite: true);
            return true;
        }, cancellationToken);

    private async Task<List<DriveFile>> ListRetentionCandidatesAsync(
        DriveService service,
        string folderId,
        BackupJob job,
        CancellationToken cancellationToken)
    {
        var files = new List<DriveFile>();
        if (!string.IsNullOrWhiteSpace(job.Id))
        {
            // Os envios novos ficam na pasta de envio e nas subpastas; o id da tarefa acha todos.
            files.AddRange(await ListAsync(service, DriveFileQuery.ByJobIdAnywhere(job.Id.Trim()), cancellationToken)
                .ConfigureAwait(false));
        }

        // Arquivos antigos, sem o id gravado, só são procurados pelo nome na raiz do destino.
        if (!string.IsNullOrWhiteSpace(job.Name))
        {
            files.AddRange(await ListAsync(service, DriveFileQuery.ByNamePrefix(folderId, DriveFileQuery.NamePrefix(job.Name)), cancellationToken)
                .ConfigureAwait(false));
        }

        // Só arquivos que pertencem de fato a esta tarefa podem ser apagados pela retenção.
        files = files.GroupBy(file => file.Id, StringComparer.Ordinal).Select(group => group.First()).ToList();
        var mine = files
            .Where(file => DriveFileQuery.BelongsToJob(file.Name, file.AppProperties, job.Id, job.Name))
            .Where(file => !DriveFileQuery.FromOtherInstallation(file.AppProperties, _identity.Id, ComputerName))
            .ToList();

        // Outro computador ativo com o mesmo nome: um arquivo antigo, sem identificador, pode ser dele e fica.
        var sameName = MachineAnalyzer.FindConflicts(files.Select(file => ToRemoteFile(file)).ToList(), DateTimeOffset.Now);
        if (!sameName.Contains(_identity.Id))
            return mine;

        await logger.LogWarningAsync(
                $"Outro computador com o mesmo nome ({ComputerName}) envia o backup '{job.Name}' para esta pasta. Os backups dele não serão apagados. Troque o nome de um dos dois.",
                cancellationToken)
            .ConfigureAwait(false);
        return mine.Where(file => DriveFileQuery.Property(file.AppProperties, DriveFileQuery.InstallationProperty).Length > 0).ToList();
    }

    private async Task<List<DriveFile>> ListAsync(DriveService service, string query, CancellationToken cancellationToken, string? fields = null)
    {
        var results = new List<DriveFile>();
        string? pageToken = null;
        for (var page = 0; page < 50; page++)
        {
            var list = service.Files.List();
            list.Q = query;
            list.SupportsAllDrives = true;
            list.IncludeItemsFromAllDrives = true;
            list.Corpora = "allDrives";
            list.Spaces = "drive";
            list.Fields = fields ?? "nextPageToken, files(id,name,createdTime,appProperties)";
            list.OrderBy = "createdTime desc";
            list.PageSize = 100;
            list.PageToken = pageToken;
            var response = await GoogleApiRetry.ExecuteAsync(() => list.ExecuteAsync(cancellationToken), logger, cancellationToken)
                .ConfigureAwait(false);
            if (response.Files is not null)
                results.AddRange(response.Files);

            pageToken = response.NextPageToken;
            if (string.IsNullOrEmpty(pageToken))
                break;
        }

        return results;
    }

    private async Task<T> UsingServiceAsync<T>(
        GoogleDriveSettings settings,
        Func<DriveService, Task<T>> action,
        CancellationToken cancellationToken)
    {
        var credential = await authProvider.AuthorizeAsync(settings, runtime.AllowInteractiveAuthorization, cancellationToken)
            .ConfigureAwait(false);
        var service = new DriveService(new BaseClientService.Initializer
        {
            HttpClientInitializer = credential,
            ApplicationName = "CloudBackup Portable",
            HttpClientFactory = HttpClientFactory,
            DefaultExponentialBackOffPolicy = ExponentialBackOffPolicy.Exception | ExponentialBackOffPolicy.UnsuccessfulResponse503
        });

        try
        {
            return await action(service).ConfigureAwait(false);
        }
        finally
        {
            service.Dispose();
            if (credential is IDisposable disposable)
                disposable.Dispose();
        }
    }

    private async Task<GoogleDriveSettings> LoadSettingsAsync(CancellationToken cancellationToken)
    {
        var config = await configService.LoadAsync(cancellationToken).ConfigureAwait(false);
        return config.GoogleDrive ?? new GoogleDriveSettings();
    }

    private async Task DelayRetryAsync(int attempt, Exception exception, long sent, long total, CancellationToken cancellationToken)
    {
        var seconds = (int)Math.Min(60, Math.Pow(2, attempt));
        await logger.LogWarningAsync(
                $"Upload interrompido em {UsageText.Bytes(sent)} de {UsageText.Bytes(total)} ({StatusOf(exception)}). Nova tentativa em {seconds.ToString(CultureInfo.InvariantCulture)}s, de onde parou.",
                cancellationToken)
            .ConfigureAwait(false);
        await Task.Delay(TimeSpan.FromSeconds(seconds), cancellationToken).ConfigureAwait(false);
    }

    private static string RequireFolderId(GoogleDriveSettings settings)
    {
        if (string.IsNullOrWhiteSpace(settings.TargetFolderId))
            throw new BackupExecutionException("Informe o ID da pasta de destino no Google Drive antes do envio.");

        return settings.TargetFolderId.Trim();
    }

    private static void RequireUploadSettings(GoogleDriveSettings settings)
    {
        if (settings.Upload is null || !settings.Upload.IsConfigured)
            throw new BackupExecutionException(UploadFolderLayout.MissingMessage);
    }

    /// <inheritdoc />
    public async Task<UploadFolderCheck> CheckUploadFolderAsync(string folderName, CancellationToken cancellationToken = default)
    {
        var problem = UploadFolderLayout.ValidateFolderName(folderName);
        if (problem is not null)
            throw new BackupExecutionException(problem);

        var settings = await LoadSettingsAsync(cancellationToken).ConfigureAwait(false);
        var target = RequireFolderId(settings);
        return await UsingServiceAsync(settings, async service =>
        {
            var matches = await FindChildFoldersAsync(service, target, folderName.Trim(), cancellationToken).ConfigureAwait(false);
            if (matches.Count == 0)
                return new UploadFolderCheck(false, null, null, 0, false);

            var oldest = matches[0];
            var ours = oldest.AppProperties is not null && oldest.AppProperties.ContainsKey(DriveFileQuery.FolderMarkerProperty);
            return new UploadFolderCheck(true, oldest.Id, oldest.CreatedTimeDateTimeOffset, matches.Count, ours);
        }, cancellationToken).ConfigureAwait(false);
    }

    /// <inheritdoc />
    public async Task<string> CreateUploadFolderAsync(string folderName, CancellationToken cancellationToken = default)
    {
        var problem = UploadFolderLayout.ValidateFolderName(folderName);
        if (problem is not null)
            throw new BackupExecutionException(problem);

        var settings = await LoadSettingsAsync(cancellationToken).ConfigureAwait(false);
        var target = RequireFolderId(settings);
        return await UsingServiceAsync(settings, service => CreateFolderAsync(service, target, folderName.Trim(), cancellationToken), cancellationToken)
            .ConfigureAwait(false);
    }

    /// <summary>Pasta onde o arquivo do backup vai: pasta de envio e subpastas, criadas se faltarem.</summary>
    private async Task<string> ResolveDestinationAsync(DriveService service, GoogleDriveSettings settings, BackupJob job, CancellationToken cancellationToken)
    {
        var current = await ResolveUploadRootAsync(service, settings, create: true, cancellationToken).ConfigureAwait(false)
                      ?? throw new BackupExecutionException("Não foi possível criar a pasta de envio no Drive.");
        foreach (var name in UploadFolderLayout.Subfolders(settings.Upload, job, DateTimeOffset.Now, ComputerName))
        {
            var existing = await FindChildFoldersAsync(service, current, name, cancellationToken).ConfigureAwait(false);
            current = existing.Count > 0
                ? existing[0].Id
                : await CreateFolderAsync(service, current, name, cancellationToken).ConfigureAwait(false);
        }

        return current;
    }

    /// <summary>
    /// Pasta de envio: a gravada (FolderId) se ainda existir; senão a pasta com o nome configurado
    /// dentro do destino; senão uma nova (quando <paramref name="create"/>).
    /// </summary>
    private async Task<string?> ResolveUploadRootAsync(DriveService service, GoogleDriveSettings settings, bool create, CancellationToken cancellationToken)
    {
        var target = RequireFolderId(settings);
        var upload = settings.Upload;
        if (!string.IsNullOrWhiteSpace(upload.FolderId))
        {
            try
            {
                var get = service.Files.Get(upload.FolderId.Trim());
                get.SupportsAllDrives = true;
                get.Fields = "id,mimeType,trashed";
                var folder = await GoogleApiRetry.ExecuteAsync(() => get.ExecuteAsync(cancellationToken), logger, cancellationToken)
                    .ConfigureAwait(false);
                if (string.Equals(folder.MimeType, FolderMimeType, StringComparison.Ordinal) && folder.Trashed != true)
                    return folder.Id;
            }
            catch (GoogleApiException exception) when (exception.HttpStatusCode == System.Net.HttpStatusCode.NotFound)
            {
            }

            await logger.LogWarningAsync(
                    $"A pasta de envio gravada não existe mais no Drive. Procurando '{upload.FolderName}' na pasta de destino.",
                    cancellationToken)
                .ConfigureAwait(false);
        }

        var found = await FindChildFoldersAsync(service, target, upload.FolderName.Trim(), cancellationToken).ConfigureAwait(false);
        if (found.Count > 0)
            return found[0].Id;

        return create ? await CreateFolderAsync(service, target, upload.FolderName.Trim(), cancellationToken).ConfigureAwait(false) : null;
    }

    /// <summary>Pastas com esse nome dentro da mãe, da mais antiga para a mais nova.</summary>
    private async Task<List<DriveFile>> FindChildFoldersAsync(DriveService service, string parentId, string name, CancellationToken cancellationToken)
    {
        var folders = await ListAsync(service, DriveFileQuery.ChildFolder(parentId, name), cancellationToken).ConfigureAwait(false);
        return folders
            .Where(folder => string.Equals(folder.Name, name, StringComparison.Ordinal))
            .OrderBy(folder => folder.CreatedTimeDateTimeOffset ?? DateTimeOffset.MaxValue)
            .ToList();
    }

    private async Task<string> CreateFolderAsync(DriveService service, string parentId, string name, CancellationToken cancellationToken)
    {
        var create = service.Files.Create(new DriveFile
        {
            Name = name,
            MimeType = FolderMimeType,
            Parents = [parentId],
            AppProperties = new Dictionary<string, string> { [DriveFileQuery.FolderMarkerProperty] = "1" }
        });
        create.SupportsAllDrives = true;
        create.Fields = "id,name";
        var created = await GoogleApiRetry.ExecuteAsync(() => create.ExecuteAsync(cancellationToken), logger, cancellationToken)
            .ConfigureAwait(false);
        await logger.LogInformationAsync($"Pasta criada no Drive: {name}.", cancellationToken).ConfigureAwait(false);
        return created.Id;
    }

    /// <summary>Arquivos da pasta e das subpastas, com o caminho relativo.</summary>
    private async Task<List<RemoteBackupFile>> ListTreeAsync(DriveService service, string rootId, string rootName, CancellationToken cancellationToken)
    {
        var results = new List<RemoteBackupFile>();
        var pending = new Queue<(string Id, string Path, int Depth)>();
        pending.Enqueue((rootId, rootName, 0));
        var visited = 0;
        while (pending.Count > 0 && visited < 500)
        {
            var (id, path, depth) = pending.Dequeue();
            visited++;
            var items = await ListAsync(service, DriveFileQuery.Children(id), cancellationToken,
                    "nextPageToken, files(id,name,size,createdTime,md5Checksum,mimeType,appProperties)")
                .ConfigureAwait(false);
            foreach (var item in items)
            {
                if (string.Equals(item.MimeType, FolderMimeType, StringComparison.Ordinal))
                {
                    if (depth < 8)
                        pending.Enqueue((item.Id, path + "/" + item.Name, depth + 1));
                    continue;
                }

                results.Add(ToRemoteFile(item, path));
            }
        }

        return results;
    }

    private static string MimeType(string path)
    {
        var extension = Path.GetExtension(path);
        if (extension.Equals(".zip", StringComparison.OrdinalIgnoreCase))
            return "application/zip";

        if (extension.Equals(".sql", StringComparison.OrdinalIgnoreCase))
            return "application/sql";

        return "application/octet-stream";
    }

    private static RemoteBackupFile ToRemoteFile(DriveFile file, string folder = "") =>
        new(file.Id, file.Name, file.Size, file.CreatedTimeDateTimeOffset, file.Md5Checksum, folder)
        {
            JobId = DriveFileQuery.Property(file.AppProperties, DriveFileQuery.JobIdProperty),
            JobName = DriveFileQuery.Property(file.AppProperties, DriveFileQuery.JobNameProperty),
            Machine = DriveFileQuery.Property(file.AppProperties, DriveFileQuery.MachineProperty),
            InstallationId = DriveFileQuery.Property(file.AppProperties, DriveFileQuery.InstallationProperty),
            Kind = DriveFileQuery.Property(file.AppProperties, DriveFileQuery.KindProperty),
            ExpectedEveryHours = int.TryParse(
                DriveFileQuery.Property(file.AppProperties, DriveFileQuery.IntervalProperty),
                NumberStyles.None,
                CultureInfo.InvariantCulture,
                out var hours) ? hours : 0
        };

    /// <summary>
    /// 404 na pasta de destino quase sempre é conta errada: a pasta é de outra conta Google
    /// ou não foi compartilhada com a conta conectada.
    /// </summary>
    public static string FolderNotVisible(string email, string folderId, AuthType authType)
    {
        var who = string.IsNullOrWhiteSpace(email) ? "A conta conectada" : "A conta conectada (" + email + ")";
        return authType == AuthType.ServiceAccount
            ? who + " não encontra a pasta do Drive " + folderId + ". Compartilhe essa pasta com o e-mail da conta de serviço como Editor, ou confira o ID da pasta."
            : who + " não encontra a pasta do Drive " + folderId + ". A pasta é de outra conta Google ou não foi compartilhada com ela. "
                + "Para usar a conta dona da pasta, clique em Trocar conta Google em 1. Google Drive.";
    }

    private static string DescribeFailure(Exception exception)
    {
        if (exception is Google.Apis.Auth.OAuth2.Responses.TokenResponseException { Error.Error: "invalid_grant" })
        {
            return "A autorização da conta Google expirou ou foi cancelada. Em 1. Google Drive, clique em Autorizar no navegador. "
                + "Se isso volta a acontecer a cada 7 dias, o projeto do Google Cloud é Externo em modo Teste: crie o cliente OAuth "
                + "num projeto em modo Pessoal (Gmail comum) ou Interno (Google Workspace) e escolha o JSON novo em 1. Google Drive.";
        }

        if (exception is GoogleApiException { HttpStatusCode: System.Net.HttpStatusCode.NotFound })
        {
            return "O Google Drive respondeu 404 (não encontrado): a pasta configurada não existe ou é de outra conta Google. "
                + "Em 1. Google Drive, confira a pasta ou clique em Trocar conta Google.";
        }

        if (exception is GoogleApiException google)
        {
            return $"O Google Drive respondeu {(int)google.HttpStatusCode}.";
        }

        return exception.Message;
    }

    private static string StatusOf(Exception exception)
    {
        return exception is GoogleApiException google
            ? ((int)google.HttpStatusCode).ToString(CultureInfo.InvariantCulture)
            : exception.GetType().Name;
    }

    private sealed class UploadMilestones(ILoggerService logger, long totalBytes, IProgress<double>? progress)
    {
        private readonly object _gate = new();
        private int _logged;

        public void OnProgress(IUploadProgress uploadProgress)
        {
            if (uploadProgress.Status is UploadStatus.Failed or UploadStatus.NotStarted)
                return;

            var percent = totalBytes <= 0
                ? (uploadProgress.Status == UploadStatus.Completed ? 100 : 0)
                : (int)Math.Clamp(uploadProgress.BytesSent * 100d / totalBytes, 0d, 100d);
            progress?.Report(percent / 100d);

            var bucket = percent >= 100 || uploadProgress.Status == UploadStatus.Completed
                ? 100
                : percent / 25 * 25;
            if (bucket < 25)
                return;

            lock (_gate)
            {
                if (bucket <= _logged)
                    return;

                _logged = bucket;
            }

            Log(bucket, uploadProgress.BytesSent);
        }

        public void EnsureComplete(long bytesSent)
        {
            progress?.Report(1);
            lock (_gate)
            {
                if (_logged >= 100)
                    return;

                _logged = 100;
            }

            Log(100, bytesSent);
        }

        private void Log(int percent, long bytesSent)
        {
            try
            {
                logger.LogInformationAsync(
                        $"Upload {percent.ToString(CultureInfo.InvariantCulture)}% ({bytesSent.ToString(CultureInfo.InvariantCulture)} bytes enviados).",
                        CancellationToken.None)
                    .GetAwaiter()
                    .GetResult();
            }
            catch (Exception)
            {
            }
        }
    }
}
