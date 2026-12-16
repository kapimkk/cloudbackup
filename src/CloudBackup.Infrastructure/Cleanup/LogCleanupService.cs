using System.Globalization;
using System.Text.RegularExpressions;
using CloudBackup.Domain.Abstractions;
using CloudBackup.Domain.Configuration;
using CloudBackup.Infrastructure.Security;

namespace CloudBackup.Infrastructure.Cleanup;

/// <summary>Arquivo que a regra apagaria.</summary>
public sealed record CleanupCandidate(string Path, long Length, DateTime LastWriteUtc);

/// <summary>O que uma regra encontrou ou apagou.</summary>
public sealed record CleanupRuleResult(
    string RuleName,
    int Files,
    long Bytes,
    int Failures,
    IReadOnlyList<CleanupCandidate> Candidates,
    string? Error,
    IReadOnlyList<string>? DeniedFolders = null,
    int PermissionFailures = 0)
{
    /// <summary>Pastas que não puderam ser lidas por falta de permissão.</summary>
    public IReadOnlyList<string> Denied => DeniedFolders ?? [];

    /// <summary>Precisa de administrador/sudo para limpar tudo.</summary>
    public bool NeedsElevation => Denied.Count > 0 || PermissionFailures > 0 || IsPermissionError;

    /// <summary>O erro da regra foi falta de permissão na pasta principal.</summary>
    public bool IsPermissionError { get; init; }
}

/// <summary>Resultado de uma limpeza inteira.</summary>
public sealed record CleanupRunResult(IReadOnlyList<CleanupRuleResult> Rules)
{
    /// <summary>Arquivos apagados (ou que seriam apagados, na simulação).</summary>
    public int Files => Rules.Sum(rule => rule.Files);

    /// <summary>Bytes liberados.</summary>
    public long Bytes => Rules.Sum(rule => rule.Bytes);

    /// <summary>Arquivos que não puderam ser apagados.</summary>
    public int Failures => Rules.Sum(rule => rule.Failures);

    /// <summary>Alguma regra não pôde nem começar.</summary>
    public bool HasErrors => Rules.Any(rule => rule.Error is not null);

    /// <summary>Tudo certo.</summary>
    public bool Succeeded => !HasErrors && Failures == 0 && Rules.All(rule => rule.Denied.Count == 0);

    /// <summary>Alguma regra esbarrou em permissão.</summary>
    public bool NeedsElevation => Rules.Any(rule => rule.NeedsElevation);

    /// <summary>Frase curta para tela e notificação.</summary>
    public string Summary(bool simulation)
    {
        var verb = simulation ? "seriam apagados" : "apagados";
        var text = $"{Files} arquivo(s) {verb}, {LogCleanupService.FormatBytes(Bytes)}.";
        if (Failures > 0)
            text += $" {Failures} não puderam ser apagados (em uso ou sem permissão).";
        var denied = Rules.Sum(rule => rule.Denied.Count);
        if (denied > 0)
            text += $" {denied} subpasta(s) não puderam ser lidas (sem permissão).";
        var errors = Rules.Where(rule => rule.Error is not null).Select(rule => rule.RuleName + ": " + rule.Error).ToList();
        if (errors.Count > 0)
            text += " " + string.Join(" ", errors);
        if (NeedsElevation)
            text += " " + Elevation.PermissionHint();
        return text;
    }
}

/// <summary>
/// Apaga arquivos antigos dos formatos escolhidos, pasta por pasta.
/// Nunca segue links simbólicos e recusa raízes de disco e pastas do sistema.
/// </summary>
public sealed class LogCleanupService(IConfigService configService, ILoggerService logger)
{
    /// <summary>Lista o que a regra apagaria, sem apagar.</summary>
    public CleanupRuleResult Preview(LogCleanupRule rule, DateTime? nowUtc = null)
    {
        ArgumentNullException.ThrowIfNull(rule);
        rule.Normalize();
        var errors = rule.Validate();
        if (errors.Count > 0)
            return new CleanupRuleResult(Label(rule), 0, 0, 0, [], string.Join(" ", errors));

        if (!Directory.Exists(rule.FolderPath))
            return new CleanupRuleResult(Label(rule), 0, 0, 0, [], "a pasta não existe: " + rule.FolderPath);

        var limit = (nowUtc ?? DateTime.UtcNow).AddDays(-rule.OlderThanDays);
        var matchers = rule.Extensions.Select(BuildMatcher).ToList();
        var candidates = new List<CleanupCandidate>();
        var denied = new List<string>();
        var pending = new Stack<string>();
        pending.Push(Path.GetFullPath(rule.FolderPath));
        var first = true;

        while (pending.Count > 0)
        {
            var folder = pending.Pop();
            List<FileSystemInfo> children;
            try
            {
                children = new DirectoryInfo(folder).EnumerateFileSystemInfos().ToList();
            }
            catch (Exception exception) when (exception is UnauthorizedAccessException or IOException or System.Security.SecurityException)
            {
                if (first)
                {
                    var permission = exception is UnauthorizedAccessException or System.Security.SecurityException;
                    return new CleanupRuleResult(
                        Label(rule), 0, 0, 0, [],
                        permission ? Elevation.PermissionHint(folder) : "não foi possível ler a pasta: " + exception.Message)
                    {
                        IsPermissionError = permission
                    };
                }

                denied.Add(folder);
                continue;
            }

            first = false;
            foreach (var child in children)
            {
                FileAttributes attributes;
                try
                {
                    attributes = child.Attributes;
                }
                catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
                {
                    continue;
                }

                // Links simbólicos e junções nunca são seguidos nem apagados.
                if ((attributes & (FileAttributes.ReparsePoint | FileAttributes.System)) != 0)
                    continue;

                if (child is DirectoryInfo)
                {
                    if (rule.IncludeSubfolders)
                        pending.Push(child.FullName);
                    continue;
                }

                if (child is not FileInfo file || !matchers.Any(matcher => matcher(file.Name)))
                    continue;

                try
                {
                    if (file.LastWriteTimeUtc < limit)
                        candidates.Add(new CleanupCandidate(file.FullName, file.Length, file.LastWriteTimeUtc));
                }
                catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
                {
                }
            }
        }

        candidates.Sort((left, right) => left.LastWriteUtc.CompareTo(right.LastWriteUtc));
        return new CleanupRuleResult(Label(rule), candidates.Count, candidates.Sum(file => file.Length), 0, candidates, null, denied);
    }

    /// <summary>Apaga o que a regra encontrar.</summary>
    public async Task<CleanupRuleResult> CleanAsync(LogCleanupRule rule, CancellationToken cancellationToken = default)
    {
        var preview = Preview(rule);
        if (preview.Error is not null)
        {
            await logger.LogWarningAsync($"Limpeza '{preview.RuleName}' não executada: {preview.Error}", cancellationToken)
                .ConfigureAwait(false);
            return preview;
        }

        var deleted = 0;
        long bytes = 0;
        var failures = 0;
        var permissionFailures = 0;
        var limit = DateTime.UtcNow.AddDays(-rule.OlderThanDays);
        var removed = new List<CleanupCandidate>();
        foreach (var file in preview.Candidates)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var outcome = DeleteVerified(file, limit, out var detail);
            switch (outcome)
            {
                case DeleteOutcome.Deleted:
                    deleted++;
                    bytes += file.Length;
                    removed.Add(file);
                    break;
                case DeleteOutcome.Skipped:
                    await logger.LogInformationAsync($"Mantido '{file.Path}': {detail}", cancellationToken).ConfigureAwait(false);
                    break;
                default:
                    failures++;
                    if (outcome == DeleteOutcome.PermissionDenied)
                        permissionFailures++;
                    await logger.LogWarningAsync($"Não foi possível apagar '{file.Path}': {detail}", cancellationToken)
                        .ConfigureAwait(false);
                    break;
            }
        }

        if (rule.DeleteEmptyFolders && rule.IncludeSubfolders)
            RemoveEmptyFolders(rule.FolderPath);

        await logger.LogInformationAsync(
                $"Limpeza '{preview.RuleName}' em {rule.FolderPath}: {deleted} arquivo(s) apagado(s) e conferido(s), {FormatBytes(bytes)} liberados, {failures} falha(s).",
                cancellationToken)
            .ConfigureAwait(false);
        foreach (var folder in preview.Denied)
        {
            await logger.LogWarningAsync($"Subpasta não lida por falta de permissão: {folder}", cancellationToken).ConfigureAwait(false);
        }

        return new CleanupRuleResult(preview.RuleName, deleted, bytes, failures, removed, null, preview.Denied, permissionFailures);
    }

    /// <summary>Executa as regras ligadas do config.json (modo <c>--clean-logs</c>).</summary>
    public async Task<CleanupRunResult> RunConfiguredAsync(CancellationToken cancellationToken = default)
    {
        var config = await configService.LoadAsync(cancellationToken).ConfigureAwait(false);
        var rules = config.LogCleanup.Rules.Where(rule => rule.IsEnabled).ToList();
        await logger.LogInformationAsync($"Limpeza de logs iniciada. Regras ligadas: {rules.Count}.", cancellationToken)
            .ConfigureAwait(false);
        var results = new List<CleanupRuleResult>();
        foreach (var rule in rules)
            results.Add(await CleanAsync(rule, cancellationToken).ConfigureAwait(false));

        var run = new CleanupRunResult(results);
        await logger.LogInformationAsync("Limpeza de logs concluída. " + run.Summary(simulation: false), cancellationToken)
            .ConfigureAwait(false);
        return run;
    }

    /// <summary>Tamanho legível.</summary>
    public static string FormatBytes(long bytes)
    {
        string[] units = ["B", "KB", "MB", "GB", "TB"];
        double value = bytes;
        var unit = 0;
        while (value >= 1024 && unit < units.Length - 1)
        {
            value /= 1024;
            unit++;
        }

        return value.ToString(unit == 0 ? "0" : "0.0", CultureInfo.GetCultureInfo("pt-BR")) + " " + units[unit];
    }

    /// <summary>Monta o teste de nome para <c>.log</c> ou <c>*.log.?</c>.</summary>
    public static Func<string, bool> BuildMatcher(string pattern)
    {
        var normalized = LogCleanupRule.NormalizePattern(pattern);
        if (normalized.IndexOfAny(['*', '?']) < 0)
            return name => name.EndsWith(normalized, StringComparison.OrdinalIgnoreCase);

        var regex = new Regex(
            "^" + Regex.Escape(normalized).Replace("\\*", ".*", StringComparison.Ordinal).Replace("\\?", ".", StringComparison.Ordinal) + "$",
            RegexOptions.IgnoreCase | RegexOptions.CultureInvariant,
            TimeSpan.FromSeconds(1));
        return name => regex.IsMatch(name);
    }

    private enum DeleteOutcome
    {
        Deleted,
        Skipped,
        PermissionDenied,
        Failed
    }

    /// <summary>
    /// Apaga um arquivo só se ele ainda for o mesmo alvo antigo, e confirma no disco que sumiu.
    /// </summary>
    private static DeleteOutcome DeleteVerified(CleanupCandidate candidate, DateTime limitUtc, out string detail)
    {
        detail = string.Empty;
        try
        {
            var info = new FileInfo(candidate.Path);
            if (!info.Exists)
            {
                detail = "o arquivo já não existe.";
                return DeleteOutcome.Skipped;
            }

            if ((info.Attributes & FileAttributes.ReparsePoint) != 0)
            {
                detail = "virou um link simbólico; não é apagado.";
                return DeleteOutcome.Skipped;
            }

            if (info.LastWriteTimeUtc >= limitUtc)
            {
                detail = "foi alterado depois da simulação e ainda é recente.";
                return DeleteOutcome.Skipped;
            }

            if (info.IsReadOnly)
                info.IsReadOnly = false;

            info.Delete();
            info.Refresh();
            if (info.Exists || File.Exists(candidate.Path))
            {
                detail = "o sistema aceitou o pedido mas o arquivo continua no disco.";
                return DeleteOutcome.Failed;
            }

            return DeleteOutcome.Deleted;
        }
        catch (Exception exception) when (Elevation.IsPermissionError(exception))
        {
            detail = "sem permissão. " + Elevation.PermissionHint(Path.GetDirectoryName(candidate.Path));
            return DeleteOutcome.PermissionDenied;
        }
        catch (IOException exception)
        {
            detail = "em uso por outro programa (" + exception.Message.Trim() + ")";
            return DeleteOutcome.Failed;
        }
    }

    private static string Label(LogCleanupRule rule) =>
        string.IsNullOrWhiteSpace(rule.Name) ? rule.FolderPath : rule.Name;

    private static void RemoveEmptyFolders(string root)
    {
        var options = new EnumerationOptions
        {
            RecurseSubdirectories = true,
            IgnoreInaccessible = true,
            AttributesToSkip = FileAttributes.ReparsePoint | FileAttributes.System
        };

        foreach (var directory in Directory.EnumerateDirectories(root, "*", options)
                     .OrderByDescending(path => path.Length)
                     .ToList())
        {
            try
            {
                if (!Directory.EnumerateFileSystemEntries(directory).Any())
                    Directory.Delete(directory);
            }
            catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
            {
            }
        }
    }
}
