using System.IO.Compression;
using CloudBackup.Domain.Abstractions;
using CloudBackup.Domain.Exceptions;
using CloudBackup.Infrastructure.Security;

namespace CloudBackup.Infrastructure.Compression;

/// <summary>
/// ZIP em streaming, com blocos de 80 KiB e tolerância a arquivo bloqueado.
/// </summary>
public sealed class CompressionService(ILoggerService logger) : ICompressionService
{
    /// <summary>Tamanho do bloco copiado para a memória a cada leitura.</summary>
    public const int CopyBufferSize = 81920;

    /// <inheritdoc />
    public async Task<string> CompressAsync(
        IEnumerable<string> sourcePaths,
        string destinationZipPath,
        IProgress<double>? progress = null,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(sourcePaths);
        if (string.IsNullOrWhiteSpace(destinationZipPath))
            throw new BackupExecutionException("O caminho do ZIP de destino é obrigatório.");

        var destinationFull = Path.GetFullPath(destinationZipPath);
        var directory = Path.GetDirectoryName(destinationFull);
        if (string.IsNullOrEmpty(directory))
            throw new BackupExecutionException("A pasta do ZIP de destino é inválida.");

        Directory.CreateDirectory(directory);
        var denied = new List<string>();
        var planned = Collect(sourcePaths, destinationFull, denied);
        if (planned.Count == 0)
            throw new BackupExecutionException("Nenhum arquivo de origem foi encontrado para compactar.");

        var totalBytes = planned.Aggregate(0L, (sum, file) => sum + Math.Max(0, file.Length));
        long written = 0;
        var added = 0;
        var skipped = new List<string>();
        Report(progress, 0);

        try
        {
            await using var output = new FileStream(
                destinationFull,
                FileMode.Create,
                FileAccess.Write,
                FileShare.None,
                CopyBufferSize,
                FileOptions.Asynchronous);
            using var archive = new ZipArchive(output, ZipArchiveMode.Create, leaveOpen: false);

            foreach (var file in planned)
            {
                cancellationToken.ThrowIfCancellationRequested();
                var failure = await TryCopyAsync(archive, file, cancellationToken).ConfigureAwait(false);
                if (failure is not null)
                {
                    // Um arquivo escolhido diretamente tem de entrar no backup; dentro de pastas só é avisado.
                    if (file.SelectedDirectly)
                    {
                        throw new BackupExecutionException(
                            $"O arquivo selecionado não pôde ser lido e o backup foi interrompido: {file.FullPath}. {failure}");
                    }

                    skipped.Add(file.FullPath + " — " + failure);
                    continue;
                }

                added++;
                written += file.Length;
                if (totalBytes > 0)
                    Report(progress, written / (double)totalBytes);
            }

            if (skipped.Count > 0 || denied.Count > 0)
            {
                // Lista dentro do próprio ZIP o que ficou de fora, para quem restaurar saber.
                var report = archive.CreateEntry("_CLOUDBACKUP_NAO_INCLUIDOS.txt", CompressionLevel.Optimal);
                await using var writer = new StreamWriter(report.Open());
                await writer.WriteLineAsync("Itens que não entraram neste backup:").ConfigureAwait(false);
                foreach (var line in skipped)
                    await writer.WriteLineAsync("arquivo: " + line).ConfigureAwait(false);
                foreach (var folder in denied)
                    await writer.WriteLineAsync("pasta sem permissão de leitura: " + folder).ConfigureAwait(false);
            }
        }
        catch
        {
            TryDelete(destinationFull);
            throw;
        }

        if (added == 0)
        {
            TryDelete(destinationFull);
            throw new BackupExecutionException("Nenhum arquivo pôde ser lido. Os arquivos de origem podem estar bloqueados.");
        }

        VerifyArchive(destinationFull, added);
        if (skipped.Count > 0 || denied.Count > 0)
        {
            await logger.LogWarningAsync(
                    $"{skipped.Count} arquivo(s) e {denied.Count} pasta(s) ficaram fora do ZIP (em uso ou sem permissão). A lista está em _CLOUDBACKUP_NAO_INCLUIDOS.txt dentro do ZIP. "
                    + (denied.Count > 0 || skipped.Any(line => line.Contains("permissão", StringComparison.Ordinal)) ? Elevation.PermissionHint() : string.Empty),
                    cancellationToken)
                .ConfigureAwait(false);
            foreach (var folder in denied)
                await logger.LogWarningAsync("Pasta não lida por falta de permissão: " + folder, cancellationToken).ConfigureAwait(false);
        }

        Report(progress, 1);
        await logger.LogInformationAsync(
                $"ZIP gravado com {added.ToString(System.Globalization.CultureInfo.InvariantCulture)} arquivo(s): {destinationFull}.",
                cancellationToken)
            .ConfigureAwait(false);
        return destinationFull;
    }

    private async Task<string?> TryCopyAsync(ZipArchive archive, PlannedFile file, CancellationToken cancellationToken)
    {
        try
        {
            await using var input = new FileStream(
                file.FullPath,
                FileMode.Open,
                FileAccess.Read,
                FileShare.ReadWrite,
                CopyBufferSize,
                FileOptions.Asynchronous | FileOptions.SequentialScan);
            var entry = archive.CreateEntry(file.EntryName, CompressionLevel.Optimal);
            try
            {
                entry.LastWriteTime = File.GetLastWriteTime(file.FullPath);
            }
            catch (IOException)
            {
            }

            await using var entryStream = entry.Open();
            await input.CopyToAsync(entryStream, CopyBufferSize, cancellationToken).ConfigureAwait(false);
            return null;
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            var reason = Elevation.IsPermissionError(exception) ? "sem permissão de leitura" : "em uso por outro programa";
            await logger.LogWarningAsync(
                    $"Arquivo ignorado ({reason}): {file.FullPath}.",
                    cancellationToken)
                .ConfigureAwait(false);
            return reason;
        }
    }

    private List<PlannedFile> Collect(IEnumerable<string> sourcePaths, string destinationZip, List<string> denied)
    {
        var planned = new List<PlannedFile>();
        var usedNames = new HashSet<string>(PathComparer());

        foreach (var source in sourcePaths)
        {
            if (string.IsNullOrWhiteSpace(source))
                continue;

            var full = Path.GetFullPath(source.Trim());
            if (File.Exists(full))
            {
                AddFile(planned, usedNames, full, Path.GetFileName(full), destinationZip, selectedDirectly: true);
                continue;
            }

            if (!Directory.Exists(full))
                throw new BackupExecutionException("O item selecionado não existe mais: " + full);

            var rootName = new DirectoryInfo(full).Name;
            foreach (var file in EnumerateFiles(full, denied))
                AddFile(planned, usedNames, file, rootName + "/" + RelativeName(full, file), destinationZip);
        }

        return planned;
    }

    private static void AddFile(
        List<PlannedFile> planned,
        HashSet<string> usedNames,
        string fullPath,
        string entryName,
        string destinationZip,
        bool selectedDirectly = false)
    {
        if (IsSameFile(fullPath, destinationZip))
            return;

        var safeName = UniqueEntry(SanitizeEntry(entryName), usedNames);
        if (safeName.Length == 0)
            return;

        long length;
        try
        {
            length = new FileInfo(fullPath).Length;
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            length = 0;
        }

        planned.Add(new PlannedFile(fullPath, safeName, length, selectedDirectly));
    }

    private static IEnumerable<string> EnumerateFiles(string root, List<string> denied)
    {
        var pending = new Stack<string>();
        pending.Push(root);
        var visited = new HashSet<string>(PathComparer());

        while (pending.Count > 0)
        {
            var directory = pending.Pop();
            if (!visited.Add(directory))
                continue;

            DirectoryInfo info;
            try
            {
                info = new DirectoryInfo(directory);
            }
            catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
            {
                continue;
            }

            if (info.Attributes.HasFlag(FileAttributes.ReparsePoint))
                continue;

            IEnumerable<FileSystemInfo> children;
            try
            {
                children = info.EnumerateFileSystemInfos().ToList();
            }
            catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
            {
                if (string.Equals(directory, root, StringComparison.Ordinal))
                {
                    throw new BackupExecutionException(
                        "A pasta selecionada não pôde ser lida: " + root + ". " + Elevation.PermissionHint(root), exception);
                }

                denied.Add(directory);
                continue;
            }

            foreach (var child in children)
            {
                if (child.Attributes.HasFlag(FileAttributes.ReparsePoint))
                    continue;

                if (child is DirectoryInfo)
                    pending.Push(child.FullName);
                else
                    yield return child.FullName;
            }
        }
    }

    private static string RelativeName(string root, string file)
    {
        var relative = Path.GetRelativePath(root, file);
        return relative.Replace(Path.DirectorySeparatorChar, '/').Replace(Path.AltDirectorySeparatorChar, '/');
    }

    private static string SanitizeEntry(string entryName)
    {
        var normalized = entryName.Replace('\\', '/');
        var parts = normalized.Split('/', StringSplitOptions.RemoveEmptyEntries);
        var safe = new List<string>(parts.Length);
        foreach (var part in parts)
        {
            if (part is "." or "..")
                continue;

            var cleaned = part.Trim();
            if (cleaned.Length > 0)
                safe.Add(cleaned);
        }

        return string.Join('/', safe);
    }

    private static string UniqueEntry(string entryName, HashSet<string> usedNames)
    {
        if (entryName.Length == 0)
            return string.Empty;

        var candidate = entryName;
        var suffix = 2;
        while (!usedNames.Add(candidate))
        {
            var slash = entryName.LastIndexOf('/');
            var directory = slash >= 0 ? entryName[..slash] : string.Empty;
            var file = slash >= 0 ? entryName[(slash + 1)..] : entryName;
            var dot = file.LastIndexOf('.');
            var name = dot > 0 ? file[..dot] : file;
            var extension = dot > 0 ? file[dot..] : string.Empty;
            var renamed = name + "_" + suffix.ToString(System.Globalization.CultureInfo.InvariantCulture) + extension;
            candidate = directory.Length == 0 ? renamed : directory + "/" + renamed;
            suffix++;
        }

        return candidate;
    }

    private static bool IsSameFile(string left, string right)
    {
        return string.Equals(Path.GetFullPath(left), Path.GetFullPath(right), PathComparison());
    }

    private static StringComparison PathComparison()
    {
        return OperatingSystem.IsWindows() ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal;
    }

    private static StringComparer PathComparer()
    {
        return OperatingSystem.IsWindows() ? StringComparer.OrdinalIgnoreCase : StringComparer.Ordinal;
    }

    private static void Report(IProgress<double>? progress, double value)
    {
        progress?.Report(Math.Clamp(value, 0d, 1d));
    }

    private static void TryDelete(string path)
    {
        try
        {
            if (File.Exists(path))
                File.Delete(path);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
        }
    }

    /// <summary>Reabre o ZIP gravado e confere se todos os arquivos estão lá e legíveis.</summary>
    private static void VerifyArchive(string zipPath, int expectedFiles)
    {
        try
        {
            using var archive = ZipFile.OpenRead(zipPath);
            var files = archive.Entries.Count(entry => entry.Name.Length > 0 && entry.FullName != "_CLOUDBACKUP_NAO_INCLUIDOS.txt");
            if (files != expectedFiles)
                throw new BackupExecutionException($"O ZIP gravado tem {files} arquivo(s), mas deveria ter {expectedFiles}.");

            // O cabeçalho de cada entrada precisa abrir; um ZIP truncado falha aqui.
            foreach (var entry in archive.Entries)
            {
                using var stream = entry.Open();
                _ = stream.ReadByte();
            }
        }
        catch (Exception exception) when (exception is InvalidDataException or IOException)
        {
            TryDelete(zipPath);
            throw new BackupExecutionException("O ZIP gerado está corrompido e foi descartado: " + exception.Message, exception);
        }
        catch (BackupExecutionException)
        {
            TryDelete(zipPath);
            throw;
        }
    }

    private sealed record PlannedFile(string FullPath, string EntryName, long Length, bool SelectedDirectly = false);
}
