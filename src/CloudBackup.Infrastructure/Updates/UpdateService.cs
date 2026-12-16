using System.Diagnostics;
using System.IO.Compression;
using System.Net.Http.Headers;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using CloudBackup.Domain.Abstractions;
using CloudBackup.Domain.Exceptions;
using CloudBackup.Infrastructure.Portability;
using CloudBackup.Infrastructure.Security;

namespace CloudBackup.Infrastructure.Updates;

/// <summary>Arquivo publicado numa release.</summary>
public sealed record ReleaseAsset(string Name, string DownloadUrl, long Size, string? Sha256);

/// <summary>Release do GitHub.</summary>
public sealed record ReleaseInfo(
    string Tag,
    Version Version,
    string Title,
    string Notes,
    string PageUrl,
    DateTimeOffset? PublishedAt,
    IReadOnlyList<ReleaseAsset> Assets);

/// <summary>Resultado da verificação.</summary>
public sealed record UpdateCheckResult(Version Current, ReleaseInfo? Latest, ReleaseAsset? Package, string Message)
{
    /// <summary>Há versão mais nova com pacote para este sistema.</summary>
    public bool IsUpdateAvailable => Latest is not null && Package is not null && Latest.Version > Current;
}

/// <summary>Pacote baixado, conferido e extraído, pronto para ser aplicado.</summary>
public sealed record StagedUpdate(Version Version, string FilesDirectory);

/// <summary>
/// Atualização pelo GitHub Releases: consulta a última versão, baixa o pacote do sistema,
/// confere o SHA-256, extrai numa pasta temporária e, ao aplicar, troca só os arquivos do
/// programa depois que a janela fecha. Configuração, credenciais, tokens, backups e logs
/// nunca são tocados; se a cópia falhar, os arquivos anteriores voltam.
/// </summary>
public sealed class UpdateService
{
    /// <summary>Repositório público de onde vêm as releases.</summary>
    public const string Owner = "kapimkk";

    /// <summary>Nome do repositório.</summary>
    public const string Repository = "cloudbackup";

    /// <summary>Itens da pasta do app que pertencem ao usuário e nunca são sobrescritos.</summary>
    public static readonly IReadOnlyList<string> UserDataNames =
        ["config.json", "db_commands.json", "credentials", "tokens", "backup", "logs", "staging", "temp", "restaurados"];

    private const string LatestUrl = "https://api.github.com/repos/" + Owner + "/" + Repository + "/releases/latest";
    private const string MarkerName = "updated.txt";

    private static readonly HttpClient SharedClient = CreateClient();

    private readonly PortablePaths _paths;
    private readonly ILoggerService _logger;
    private readonly HttpClient _http;

    /// <summary>Cria o serviço. O <paramref name="http"/> só é passado nos testes.</summary>
    public UpdateService(PortablePaths paths, ILoggerService logger, HttpClient? http = null)
    {
        _paths = paths;
        _logger = logger;
        _http = http ?? SharedClient;
    }

    /// <summary>Versão deste executável.</summary>
    public static Version CurrentVersion
    {
        get
        {
            var version = typeof(UpdateService).Assembly.GetName().Version ?? new Version(0, 0, 0);
            return new Version(version.Major, version.Minor, Math.Max(0, version.Build));
        }
    }

    /// <summary>Identificador do pacote deste sistema (win-x64, linux-x64...).</summary>
    public static string RuntimeId
    {
        get
        {
            var os = OperatingSystem.IsWindows() ? "win" : OperatingSystem.IsMacOS() ? "osx" : "linux";
            var arch = RuntimeInformation.OSArchitecture switch
            {
                Architecture.Arm64 => "arm64",
                Architecture.X86 => "x86",
                _ => "x64"
            };
            return os + "-" + arch;
        }
    }

    /// <summary>Pasta de trabalho das atualizações.</summary>
    public string UpdateDirectory => Path.Combine(_paths.TempDirectory, "update");

    /// <summary>Consulta a última release publicada.</summary>
    public async Task<UpdateCheckResult> CheckAsync(CancellationToken cancellationToken = default)
    {
        var current = CurrentVersion;
        string json;
        try
        {
            using var response = await _http.GetAsync(LatestUrl, cancellationToken).ConfigureAwait(false);
            if (response.StatusCode == System.Net.HttpStatusCode.NotFound)
                return new UpdateCheckResult(current, null, null, "Ainda não há nenhuma versão publicada.");

            if ((int)response.StatusCode == 403)
                return new UpdateCheckResult(current, null, null, "O servidor de atualizações limitou as consultas deste computador por agora. Tente de novo em uma hora.");

            response.EnsureSuccessStatusCode();
            json = await response.Content.ReadAsStringAsync(cancellationToken).ConfigureAwait(false);
        }
        catch (Exception exception) when (exception is HttpRequestException or TaskCanceledException && !cancellationToken.IsCancellationRequested)
        {
            await _logger.LogWarningAsync("Consulta de atualização falhou: " + exception.Message, CancellationToken.None).ConfigureAwait(false);
            throw new BackupExecutionException("Não foi possível procurar atualizações. Confira a internet e tente de novo.", exception);
        }

        var release = ParseRelease(json);
        var package = PickPackage(release, RuntimeId);
        string message;
        if (release.Version <= current)
            message = $"Você já está na versão mais nova ({current.ToString(3)}).";
        else if (package is null)
            message = $"A versão {release.Version.ToString(3)} existe, mas não tem pacote para este sistema ({RuntimeId}).";
        else
            message = $"Nova versão disponível: {release.Version.ToString(3)} (você usa a {current.ToString(3)}).";

        return new UpdateCheckResult(current, release, package, message);
    }

    /// <summary>Baixa, confere o SHA-256 e extrai o pacote numa pasta temporária.</summary>
    public async Task<StagedUpdate> DownloadAsync(UpdateCheckResult check, IProgress<double>? progress = null, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(check);
        if (!check.IsUpdateAvailable || check.Latest is null || check.Package is null)
            throw new BackupExecutionException("Não há atualização para baixar.");

        var release = check.Latest;
        var package = check.Package;
        var workDirectory = Path.Combine(UpdateDirectory, release.Tag);
        if (Directory.Exists(workDirectory))
            Directory.Delete(workDirectory, recursive: true);
        Directory.CreateDirectory(workDirectory);

        var archive = Path.Combine(workDirectory, SafeFileName(package.Name));
        await DownloadFileAsync(package.DownloadUrl, archive, package.Size, progress, cancellationToken).ConfigureAwait(false);

        var expected = package.Sha256 ?? await ReadSumFromReleaseAsync(release, package.Name, cancellationToken).ConfigureAwait(false);
        if (string.IsNullOrWhiteSpace(expected))
            throw new BackupExecutionException("A release não informa o SHA-256 do pacote. Por segurança, a atualização não foi aplicada.");

        var actual = await Sha256Async(archive, cancellationToken).ConfigureAwait(false);
        if (!string.Equals(actual, expected, StringComparison.OrdinalIgnoreCase))
        {
            File.Delete(archive);
            throw new BackupExecutionException("O pacote baixado não confere com o SHA-256 publicado. Nada foi alterado.");
        }

        var extracted = Path.Combine(workDirectory, "files");
        ExtractSafely(archive, extracted);
        var root = FindPackageRoot(extracted)
                   ?? throw new BackupExecutionException("O pacote baixado não tem o executável do CloudBackup.");

        await _logger.LogInformationAsync($"Atualização {release.Tag} baixada e conferida (SHA-256 {actual}).", cancellationToken)
            .ConfigureAwait(false);
        return new StagedUpdate(release.Version, root);
    }

    /// <summary>
    /// Inicia o script que espera esta janela fechar, troca os arquivos e abre a versão nova.
    /// Depois de chamar, feche o aplicativo.
    /// </summary>
    public void StartApply(StagedUpdate staged)
    {
        ArgumentNullException.ThrowIfNull(staged);
        var executable = Environment.ProcessPath;
        if (string.IsNullOrWhiteSpace(executable)
            || Path.GetFileNameWithoutExtension(executable).Equals("dotnet", StringComparison.OrdinalIgnoreCase))
        {
            throw new BackupExecutionException("A atualização automática só funciona no CloudBackup publicado (CloudBackup.exe), não no dotnet run.");
        }

        EnsureWritable(_paths.RootDirectory);
        var targetExecutable = Path.Combine(_paths.RootDirectory, Path.GetFileName(executable));
        var rollback = Path.Combine(UpdateDirectory, "rollback-" + DateTime.Now.ToString("yyyyMMddHHmmss", System.Globalization.CultureInfo.InvariantCulture));
        var log = Path.Combine(_paths.LogsDirectory, "update.log");
        Directory.CreateDirectory(_paths.LogsDirectory);
        var marker = Path.Combine(UpdateDirectory, MarkerName);
        var processId = Environment.ProcessId;
        var version = staged.Version.ToString(3);

        if (OperatingSystem.IsWindows())
        {
            var script = Path.Combine(UpdateDirectory, "apply-update.ps1");
            File.WriteAllText(script, BuildWindowsScript(processId, staged.FilesDirectory, _paths.RootDirectory, targetExecutable, rollback, log, marker, version), new UTF8Encoding(true));
            var info = new ProcessStartInfo("powershell.exe")
            {
                UseShellExecute = false,
                CreateNoWindow = true,
                WorkingDirectory = UpdateDirectory
            };
            foreach (var argument in new[] { "-NoProfile", "-ExecutionPolicy", "Bypass", "-WindowStyle", "Hidden", "-File", script })
                info.ArgumentList.Add(argument);
            Process.Start(info);
        }
        else
        {
            var script = Path.Combine(UpdateDirectory, "apply-update.sh");
            File.WriteAllText(script, BuildUnixScript(processId, staged.FilesDirectory, _paths.RootDirectory, targetExecutable, rollback, log, marker, version), new UTF8Encoding(false));
            var info = new ProcessStartInfo("/bin/sh") { UseShellExecute = false, WorkingDirectory = UpdateDirectory };
            info.ArgumentList.Add("-c");
            info.ArgumentList.Add("nohup /bin/sh " + ShellQuote(script) + " >/dev/null 2>&1 &");
            Process.Start(info);
        }
    }

    /// <summary>Lê (e apaga) o aviso deixado pela atualização anterior. Nulo se não houve.</summary>
    public string? ConsumeUpdatedMarker()
    {
        var marker = Path.Combine(UpdateDirectory, MarkerName);
        try
        {
            if (!File.Exists(marker))
                return null;

            var version = File.ReadAllText(marker).Trim();
            File.Delete(marker);
            CleanupOldFiles();
            return version.Length == 0 ? null : version;
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            return null;
        }
    }

    /// <summary>Lê o JSON da API de releases do GitHub.</summary>
    public static ReleaseInfo ParseRelease(string json)
    {
        using var document = JsonDocument.Parse(json);
        var root = document.RootElement;
        var tag = root.GetProperty("tag_name").GetString() ?? string.Empty;
        if (!TryParseVersion(tag, out var version))
            throw new BackupExecutionException("A versão publicada é inválida: " + tag);

        var assets = new List<ReleaseAsset>();
        if (root.TryGetProperty("assets", out var list) && list.ValueKind == JsonValueKind.Array)
        {
            foreach (var asset in list.EnumerateArray())
            {
                var digest = asset.TryGetProperty("digest", out var digestElement) && digestElement.ValueKind == JsonValueKind.String
                    ? digestElement.GetString()
                    : null;
                assets.Add(new ReleaseAsset(
                    asset.GetProperty("name").GetString() ?? string.Empty,
                    asset.GetProperty("browser_download_url").GetString() ?? string.Empty,
                    asset.TryGetProperty("size", out var size) && size.TryGetInt64(out var bytes) ? bytes : 0,
                    digest is not null && digest.StartsWith("sha256:", StringComparison.OrdinalIgnoreCase) ? digest[7..] : null));
            }
        }

        DateTimeOffset? published = root.TryGetProperty("published_at", out var date) && date.ValueKind == JsonValueKind.String
                                    && DateTimeOffset.TryParse(date.GetString(), System.Globalization.CultureInfo.InvariantCulture, System.Globalization.DateTimeStyles.AssumeUniversal, out var parsed)
            ? parsed
            : null;
        return new ReleaseInfo(
            tag,
            version,
            root.TryGetProperty("name", out var name) ? name.GetString() ?? tag : tag,
            root.TryGetProperty("body", out var body) ? body.GetString() ?? string.Empty : string.Empty,
            root.TryGetProperty("html_url", out var url) ? url.GetString() ?? string.Empty : string.Empty,
            published,
            assets);
    }

    /// <summary>Lê "v1.2.3" ou "1.2.3".</summary>
    public static bool TryParseVersion(string? text, out Version version)
    {
        version = new Version(0, 0, 0);
        var clean = (text ?? string.Empty).Trim().TrimStart('v', 'V');
        var dash = clean.IndexOfAny(['-', '+']);
        if (dash >= 0)
            clean = clean[..dash];
        if (!Version.TryParse(clean, out var parsed))
            return false;

        version = new Version(parsed.Major, parsed.Minor, Math.Max(0, parsed.Build));
        return true;
    }

    /// <summary>Escolhe o .zip deste sistema (ex.: CloudBackupPortable-win-x64-v1.4.0.zip).</summary>
    public static ReleaseAsset? PickPackage(ReleaseInfo release, string runtimeId) =>
        release.Assets.FirstOrDefault(asset =>
            asset.Name.EndsWith(".zip", StringComparison.OrdinalIgnoreCase)
            && asset.Name.Contains("-" + runtimeId, StringComparison.OrdinalIgnoreCase));

    /// <summary>Lê um SHA256SUMS.txt ("hash  nome" por linha).</summary>
    public static IReadOnlyDictionary<string, string> ParseSums(string text)
    {
        var sums = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (var line in text.Split(['\r', '\n'], StringSplitOptions.RemoveEmptyEntries))
        {
            var parts = line.Trim().TrimStart('﻿').Split(' ', 2, StringSplitOptions.RemoveEmptyEntries);
            if (parts.Length == 2 && parts[0].Length == 64)
                sums[parts[1].Trim().TrimStart('*')] = parts[0];
        }

        return sums;
    }

    /// <summary>Pasta do pacote que tem o executável (a raiz ou uma única subpasta).</summary>
    public static string? FindPackageRoot(string extracted)
    {
        static bool HasExecutable(string folder) =>
            File.Exists(Path.Combine(folder, "CloudBackup.exe")) || File.Exists(Path.Combine(folder, "CloudBackup"));

        if (HasExecutable(extracted))
            return extracted;

        var children = Directory.GetDirectories(extracted);
        return children.Length == 1 && HasExecutable(children[0]) ? children[0] : null;
    }

    /// <summary>Extrai o ZIP sem deixar nenhuma entrada sair da pasta de destino.</summary>
    public static void ExtractSafely(string zipPath, string destination)
    {
        var root = Path.GetFullPath(destination);
        Directory.CreateDirectory(root);
        var prefix = root.EndsWith(Path.DirectorySeparatorChar) ? root : root + Path.DirectorySeparatorChar;
        using var archive = ZipFile.OpenRead(zipPath);
        foreach (var entry in archive.Entries)
        {
            var target = Path.GetFullPath(Path.Combine(root, entry.FullName.Replace('\\', '/')));
            if (!target.StartsWith(prefix, OperatingSystem.IsWindows() ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal))
                throw new BackupExecutionException("O pacote tem um caminho inválido: " + entry.FullName);

            if (entry.FullName.EndsWith('/') || entry.FullName.EndsWith('\\'))
            {
                Directory.CreateDirectory(target);
                continue;
            }

            Directory.CreateDirectory(Path.GetDirectoryName(target)!);
            entry.ExtractToFile(target, overwrite: true);
        }
    }

    /// <summary>Script do Windows que troca os arquivos depois que o app fecha.</summary>
    public static string BuildWindowsScript(int processId, string source, string target, string executable, string rollback, string log, string marker, string version)
    {
        static string Q(string value) => "'" + value.Replace("'", "''", StringComparison.Ordinal) + "'";
        var keep = string.Join(",", UserDataNames.Select(Q));
        return $$"""
            # Gerado pelo CloudBackup. Troca os arquivos do programa e preserva os dados do usuário.
            $ErrorActionPreference = 'Stop'
            $source = {{Q(source)}}
            $target = {{Q(target)}}
            $exe = {{Q(executable)}}
            $rollback = {{Q(rollback)}}
            $log = {{Q(log)}}
            $marker = {{Q(marker)}}
            $version = {{Q(version)}}
            $keep = @({{keep}})
            function Write-UpdateLog([string]$message) {
                Add-Content -LiteralPath $log -Value ((Get-Date -Format 'yyyy-MM-dd HH:mm:ss') + ' [update] ' + $message) -Encoding utf8
            }
            function Copy-Item-Into([string]$from, [string]$to) {
                if (Test-Path -LiteralPath $from -PathType Container) {
                    New-Item -ItemType Directory -Force -Path $to | Out-Null
                    Get-ChildItem -LiteralPath $from -Force | ForEach-Object { Copy-Item-Into $_.FullName (Join-Path $to $_.Name) }
                } else {
                    for ($try = 1; ; $try++) {
                        try { Copy-Item -LiteralPath $from -Destination $to -Force; break }
                        catch { if ($try -ge 15) { throw }; Start-Sleep -Seconds 2 }
                    }
                }
            }
            $process = Get-Process -Id {{processId}} -ErrorAction SilentlyContinue
            if ($process -and -not $process.WaitForExit(600000)) {
                Write-UpdateLog 'O CloudBackup não fechou em 10 minutos. Atualização cancelada; nada foi alterado.'
                exit 1
            }
            Start-Sleep -Milliseconds 800
            $items = Get-ChildItem -LiteralPath $source -Force | Where-Object { $keep -notcontains $_.Name }
            try {
                New-Item -ItemType Directory -Force -Path $rollback | Out-Null
                foreach ($item in $items) {
                    $current = Join-Path $target $item.Name
                    if (Test-Path -LiteralPath $current) { Copy-Item-Into $current (Join-Path $rollback $item.Name) }
                }
                foreach ($item in $items) { Copy-Item-Into $item.FullName (Join-Path $target $item.Name) }
                Set-Content -LiteralPath $marker -Value $version -Encoding utf8
                Write-UpdateLog ('Atualizado para a versão ' + $version + '.')
            } catch {
                Write-UpdateLog ('Falha ao atualizar: ' + $_.Exception.Message + ' Restaurando a versão anterior.')
                Get-ChildItem -LiteralPath $rollback -Force -ErrorAction SilentlyContinue | ForEach-Object { Copy-Item-Into $_.FullName (Join-Path $target $_.Name) }
            }
            Start-Process -FilePath $exe -WorkingDirectory $target
            """;
    }

    /// <summary>Script do Linux que troca os arquivos depois que o app fecha.</summary>
    public static string BuildUnixScript(int processId, string source, string target, string executable, string rollback, string log, string marker, string version)
    {
        var keep = string.Join("|", UserDataNames);
        return $$"""
            #!/bin/sh
            # Gerado pelo CloudBackup. Troca os arquivos do programa e preserva os dados do usuário.
            SRC={{ShellQuote(source)}}
            DST={{ShellQuote(target)}}
            EXE={{ShellQuote(executable)}}
            RB={{ShellQuote(rollback)}}
            LOG={{ShellQuote(log)}}
            MARKER={{ShellQuote(marker)}}
            log() { echo "$(date '+%Y-%m-%d %H:%M:%S') [update] $1" >> "$LOG"; }
            i=0
            while kill -0 {{processId}} 2>/dev/null; do
              sleep 1; i=$((i+1))
              if [ "$i" -ge 600 ]; then log "O CloudBackup não fechou em 10 minutos. Atualização cancelada."; exit 1; fi
            done
            sleep 1
            mkdir -p "$RB"
            ok=1
            for f in "$SRC"/* "$SRC"/.[!.]*; do
              [ -e "$f" ] || continue
              name=$(basename "$f")
              case "$name" in {{keep}}) continue;; esac
              [ -e "$DST/$name" ] && cp -a "$DST/$name" "$RB/" 2>/dev/null
            done
            for f in "$SRC"/* "$SRC"/.[!.]*; do
              [ -e "$f" ] || continue
              name=$(basename "$f")
              case "$name" in {{keep}}) continue;; esac
              cp -a "$f" "$DST/" || { ok=0; break; }
            done
            if [ "$ok" -eq 1 ]; then
              chmod +x "$EXE" 2>/dev/null
              echo {{ShellQuote(version)}} > "$MARKER"
              log "Atualizado para a versão {{version}}."
            else
              log "Falha ao atualizar. Restaurando a versão anterior."
              cp -a "$RB"/. "$DST/" 2>/dev/null
            fi
            cd "$DST" && nohup "$EXE" >/dev/null 2>&1 &
            """;
    }

    /// <summary>Aspas simples seguras para sh.</summary>
    public static string ShellQuote(string value) => "'" + value.Replace("'", "'\\''", StringComparison.Ordinal) + "'";

    /// <summary>SHA-256 em hexadecimal minúsculo.</summary>
    public static async Task<string> Sha256Async(string path, CancellationToken cancellationToken)
    {
        await using var stream = File.OpenRead(path);
        var hash = await SHA256.HashDataAsync(stream, cancellationToken).ConfigureAwait(false);
        return Convert.ToHexString(hash).ToLowerInvariant();
    }

    private async Task<string?> ReadSumFromReleaseAsync(ReleaseInfo release, string packageName, CancellationToken cancellationToken)
    {
        var sumsAsset = release.Assets.FirstOrDefault(asset => asset.Name.Equals("SHA256SUMS.txt", StringComparison.OrdinalIgnoreCase));
        if (sumsAsset is null)
            return null;

        var text = await _http.GetStringAsync(sumsAsset.DownloadUrl, cancellationToken).ConfigureAwait(false);
        return ParseSums(text).TryGetValue(packageName, out var hash) ? hash : null;
    }

    private async Task DownloadFileAsync(string url, string destination, long expectedSize, IProgress<double>? progress, CancellationToken cancellationToken)
    {
        if (!Uri.TryCreate(url, UriKind.Absolute, out var uri) || uri.Scheme != Uri.UriSchemeHttps
            || !(uri.Host.EndsWith("github.com", StringComparison.OrdinalIgnoreCase) || uri.Host.EndsWith("githubusercontent.com", StringComparison.OrdinalIgnoreCase)))
        {
            throw new BackupExecutionException("O pacote de atualização não vem do endereço oficial. Por segurança, nada foi baixado.");
        }

        var partial = destination + ".part";
        using (var response = await _http.GetAsync(uri, HttpCompletionOption.ResponseHeadersRead, cancellationToken).ConfigureAwait(false))
        {
            response.EnsureSuccessStatusCode();
            var total = response.Content.Headers.ContentLength ?? expectedSize;
            await using var input = await response.Content.ReadAsStreamAsync(cancellationToken).ConfigureAwait(false);
            await using var output = new FileStream(partial, FileMode.Create, FileAccess.Write, FileShare.None, 81920, useAsync: true);
            var buffer = new byte[81920];
            long done = 0;
            int read;
            while ((read = await input.ReadAsync(buffer, cancellationToken).ConfigureAwait(false)) > 0)
            {
                await output.WriteAsync(buffer.AsMemory(0, read), cancellationToken).ConfigureAwait(false);
                done += read;
                if (total > 0)
                    progress?.Report(Math.Clamp(done / (double)total, 0, 1));
            }
        }

        if (expectedSize > 0 && new FileInfo(partial).Length != expectedSize)
        {
            File.Delete(partial);
            throw new BackupExecutionException("O download do pacote veio incompleto. Tente de novo.");
        }

        File.Move(partial, destination, overwrite: true);
    }

    private static void EnsureWritable(string folder)
    {
        var probe = Path.Combine(folder, ".cloudbackup-write-test-" + Guid.NewGuid().ToString("N"));
        try
        {
            File.WriteAllText(probe, "ok");
            File.Delete(probe);
        }
        catch (Exception exception) when (exception is UnauthorizedAccessException or IOException)
        {
            throw new BackupExecutionException("Sem permissão para gravar na pasta do programa. " + Elevation.PermissionHint(folder), exception);
        }
    }

    private void CleanupOldFiles()
    {
        try
        {
            foreach (var directory in Directory.EnumerateDirectories(UpdateDirectory))
            {
                if (Directory.GetCreationTimeUtc(directory) < DateTime.UtcNow.AddDays(-7) || Path.GetFileName(directory).StartsWith('v'))
                    Directory.Delete(directory, recursive: true);
            }
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
        }
    }

    private static string SafeFileName(string name)
    {
        var invalid = Path.GetInvalidFileNameChars();
        var clean = new string(name.Select(character => invalid.Contains(character) ? '_' : character).ToArray());
        return string.IsNullOrWhiteSpace(clean) ? "update.zip" : clean;
    }

    private static HttpClient CreateClient()
    {
        var client = new HttpClient { Timeout = TimeSpan.FromMinutes(10) };
        client.DefaultRequestHeaders.UserAgent.Add(new ProductInfoHeaderValue("CloudBackupPortable-Updater", CurrentVersion.ToString(3)));
        client.DefaultRequestHeaders.Accept.Add(new MediaTypeWithQualityHeaderValue("application/vnd.github+json"));
        return client;
    }
}
