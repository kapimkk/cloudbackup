using System.Globalization;
using CloudBackup.Domain.Abstractions;
using CloudBackup.Domain.Configuration;
using CloudBackup.Domain.Enums;
using CloudBackup.Domain.Exceptions;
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
    ILoggerService logger) : ICloudStorageService, IDriveRestoreService
{
    /// <summary>Bloco de 10 MiB, múltiplo do mínimo exigido pelo upload resumível.</summary>
    public const int UploadChunkSize = 10 * 1024 * 1024;

    private const string FolderMimeType = "application/vnd.google-apps.folder";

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

        var settings = await LoadSettingsAsync(cancellationToken).ConfigureAwait(false);
        var folderId = RequireFolderId(settings);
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
            await UploadWithRetryAsync(service, stream, length, localMd5, localFilePath, folderId, job, progress, cancellationToken)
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
                var folder = await GoogleApiRetry.ExecuteAsync(
                        () => folderRequest.ExecuteAsync(cancellationToken),
                        logger,
                        cancellationToken)
                    .ConfigureAwait(false);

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
        BackupJob job,
        IProgress<double>? progress,
        CancellationToken cancellationToken)
    {
        Exception? last = null;
        for (var attempt = 0; attempt < 6; attempt++)
        {
            cancellationToken.ThrowIfCancellationRequested();
            stream.Position = 0;
            var metadata = new DriveFile
            {
                Name = Path.GetFileName(localFilePath),
                Parents = [folderId],
                AppProperties = new Dictionary<string, string>
                {
                    [DriveFileQuery.JobIdProperty] = TrimProperty(job.Id),
                    [DriveFileQuery.JobNameProperty] = TrimProperty(job.Name)
                }
            };

            var upload = service.Files.Create(metadata, stream, MimeType(localFilePath));
            upload.SupportsAllDrives = true;
            upload.Fields = "id,name,size,md5Checksum";
            upload.ChunkSize = UploadChunkSize;
            var milestones = new UploadMilestones(logger, length, progress);
            upload.ProgressChanged += milestones.OnProgress;

            IUploadProgress result;
            try
            {
                result = await upload.UploadAsync(cancellationToken).ConfigureAwait(false);
            }
            catch (Exception exception) when (GoogleApiRetry.IsTransient(exception) && attempt < 5)
            {
                last = exception;
                await DelayRetryAsync(attempt, exception, cancellationToken).ConfigureAwait(false);
                continue;
            }

            if (result.Status == UploadStatus.Completed)
            {
                milestones.EnsureComplete(result.BytesSent);
                var problem = await VerifyUploadAsync(service, upload.ResponseBody, length, localMd5, cancellationToken)
                    .ConfigureAwait(false);
                if (problem is null)
                {
                    await logger.LogInformationAsync(
                            $"Upload concluído no Google Drive: {metadata.Name} (conferido: {length.ToString(CultureInfo.InvariantCulture)} bytes, MD5 igual ao arquivo local).",
                            cancellationToken)
                        .ConfigureAwait(false);
                    return;
                }

                last = new BackupExecutionException("O arquivo no Drive não confere com o local: " + problem);
                await logger.LogWarningAsync($"Upload de {metadata.Name} não conferiu ({problem}). Enviando de novo.", cancellationToken)
                    .ConfigureAwait(false);
                if (attempt < 5)
                    continue;

                throw (BackupExecutionException)last;
            }

            if (result.Exception is not null && GoogleApiRetry.IsTransient(result.Exception) && attempt < 5)
            {
                last = result.Exception;
                await DelayRetryAsync(attempt, result.Exception, cancellationToken).ConfigureAwait(false);
                continue;
            }

            result.ThrowOnFailure();
            throw new BackupExecutionException($"O upload para o Google Drive não foi concluído. Estado: {result.Status}.");
        }

        throw new BackupExecutionException(
            "O upload para o Google Drive falhou depois de várias tentativas.",
            last ?? new InvalidOperationException("Falha de upload sem detalhe."));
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
        var folderId = RequireFolderId(settings);
        return await UsingServiceAsync(settings, async service =>
        {
            var files = await ListAsync(service, DriveFileQuery.ByJobId(folderId, jobId.Trim()), cancellationToken).ConfigureAwait(false);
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
            var query = $"'{DriveFileQuery.Escape(folderId)}' in parents and trashed = false and mimeType != '{FolderMimeType}'";
            var files = await ListAsync(service, query, cancellationToken, "nextPageToken, files(id,name,size,createdTime,md5Checksum)")
                .ConfigureAwait(false);
            return (IReadOnlyList<RemoteBackupFile>)files
                .Select(file => new RemoteBackupFile(file.Id, file.Name, file.Size, file.CreatedTimeDateTimeOffset, file.Md5Checksum))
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
        await UsingServiceAsync(settings, async service =>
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
        }, cancellationToken).ConfigureAwait(false);

        progress?.Report(1);
        await logger.LogInformationAsync($"Backup baixado do Google Drive e conferido: {file.Name} → {destinationPath}.", cancellationToken)
            .ConfigureAwait(false);
    }

    private async Task<List<DriveFile>> ListRetentionCandidatesAsync(
        DriveService service,
        string folderId,
        BackupJob job,
        CancellationToken cancellationToken)
    {
        var files = new List<DriveFile>();
        if (!string.IsNullOrWhiteSpace(job.Id))
        {
            files.AddRange(await ListAsync(service, DriveFileQuery.ByJobId(folderId, job.Id.Trim()), cancellationToken)
                .ConfigureAwait(false));
        }

        if (!string.IsNullOrWhiteSpace(job.Name))
        {
            files.AddRange(await ListAsync(service, DriveFileQuery.ByNamePrefix(folderId, DriveFileQuery.NamePrefix(job.Name)), cancellationToken)
                .ConfigureAwait(false));
        }

        // Só arquivos que pertencem de fato a esta tarefa podem ser apagados pela retenção.
        return files
            .Where(file => DriveFileQuery.BelongsToJob(file.Name, file.AppProperties, job.Id, job.Name))
            .ToList();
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

    private async Task DelayRetryAsync(int attempt, Exception exception, CancellationToken cancellationToken)
    {
        var seconds = (int)Math.Pow(2, attempt);
        await logger.LogWarningAsync(
                $"Upload interrompido ({StatusOf(exception)}). Nova tentativa em {seconds.ToString(CultureInfo.InvariantCulture)}s.",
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

    private static string MimeType(string path)
    {
        var extension = Path.GetExtension(path);
        if (extension.Equals(".zip", StringComparison.OrdinalIgnoreCase))
            return "application/zip";

        if (extension.Equals(".sql", StringComparison.OrdinalIgnoreCase))
            return "application/sql";

        return "application/octet-stream";
    }

    private static string TrimProperty(string? value)
    {
        if (string.IsNullOrWhiteSpace(value))
            return string.Empty;

        var trimmed = value.Trim();
        return trimmed.Length <= 120 ? trimmed : trimmed[..120];
    }

    private static string DescribeFailure(Exception exception)
    {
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
