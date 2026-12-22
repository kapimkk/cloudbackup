using System.Net;
using System.Text;
using System.Text.Json;
using CloudBackup.Domain.Abstractions;
using CloudBackup.Domain.Configuration;
using CloudBackup.Infrastructure.GoogleDrive;
using CloudBackup.Infrastructure.Portability;
using Google.Apis.Http;

namespace CloudBackup.Tests.Support;

/// <summary>Drive de mentira na camada HTTP: envio em blocos com sessão, lista, download e exclusão.</summary>
internal sealed class FakeDrive : HttpMessageHandler
{
    private readonly Dictionary<string, MemoryStream> _sessions = [];

    public List<object> Files { get; } = [];

    public Dictionary<string, byte[]> Contents { get; } = [];

    public List<string> Deleted { get; } = [];

    public int SessionsOpened { get; private set; }

    public long BytesReceived { get; private set; }

    /// <summary>Chamado depois de cada bloco guardado; devolver uma resposta simula a queda.</summary>
    public Func<int, HttpResponseMessage?>? AfterChunk { get; set; }

    public byte[]? Uploaded { get; private set; }

    public string LastMetadata { get; private set; } = string.Empty;

    private int _chunks;

    public void ExpireSessions() => _sessions.Clear();

    protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var path = request.RequestUri!.AbsolutePath;
        if (path.StartsWith("/sessao/", StringComparison.Ordinal))
            return await ReceiveAsync(request, path, cancellationToken);

        if (request.Method == HttpMethod.Post && path.StartsWith("/upload/", StringComparison.Ordinal))
        {
            SessionsOpened++;
            await using var body = await request.Content!.ReadAsStreamAsync(cancellationToken);
            Stream plain = request.Content.Headers.ContentEncoding.Contains("gzip")
                ? new System.IO.Compression.GZipStream(body, System.IO.Compression.CompressionMode.Decompress)
                : body;
            using var reader = new StreamReader(plain);
            LastMetadata = await reader.ReadToEndAsync(cancellationToken);
            var id = "/sessao/" + SessionsOpened;
            _sessions[id] = new MemoryStream();
            var opened = new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent(string.Empty) };
            opened.Headers.Location = new Uri("https://www.googleapis.com" + id);
            return opened;
        }

        if (request.Method == HttpMethod.Delete)
        {
            Deleted.Add(path.Split('/')[^1]);
            return new HttpResponseMessage(HttpStatusCode.NoContent);
        }

        if (path.EndsWith("/files", StringComparison.Ordinal))
            return Json(new { files = Files });

        var fileId = path.Split('/')[^1];
        if (Contents.TryGetValue(fileId, out var content) && request.RequestUri.Query.Contains("alt=media", StringComparison.Ordinal))
            return new HttpResponseMessage(HttpStatusCode.OK) { Content = new ByteArrayContent(content) };

        return Json(new { id = fileId, mimeType = DriveFileQuery.FolderMimeType, trashed = false });
    }

    private async Task<HttpResponseMessage> ReceiveAsync(HttpRequestMessage request, string id, CancellationToken cancellationToken)
    {
        if (!_sessions.TryGetValue(id, out var stored))
            return new HttpResponseMessage(HttpStatusCode.NotFound) { Content = new StringContent("{}", Encoding.UTF8, "application/json") };

        var range = request.Content!.Headers.ContentRange!;
        if (range.From is long from)
        {
            Assert.Equal(stored.Length, from);
            var bytes = await request.Content.ReadAsByteArrayAsync(cancellationToken);
            stored.Position = stored.Length;
            stored.Write(bytes);
            BytesReceived += bytes.Length;
            if (AfterChunk?.Invoke(++_chunks) is { } failure)
                return failure;
        }

        if (stored.Length < range.Length)
        {
            var more = new HttpResponseMessage((HttpStatusCode)308) { Content = new StringContent(string.Empty) };
            if (stored.Length > 0)
                more.Headers.TryAddWithoutValidation("Range", "bytes=0-" + (stored.Length - 1));
            return more;
        }

        Uploaded = stored.ToArray();
        var md5 = Convert.ToHexString(System.Security.Cryptography.MD5.HashData(Uploaded)).ToLowerInvariant();
        return Json(new { id = "novo", name = "x", size = stored.Length.ToString(), md5Checksum = md5 });
    }

    private static HttpResponseMessage Json(object value) =>
        new(HttpStatusCode.OK) { Content = new StringContent(JsonSerializer.Serialize(value), Encoding.UTF8, "application/json") };

    /// <summary>Um arquivo da lista.</summary>
    public static object File(string id, string name, DateTimeOffset created, string? installation = null, string? machine = null, string jobId = "job", string? md5 = null, long size = 10)
    {
        var properties = new Dictionary<string, string> { [DriveFileQuery.JobIdProperty] = jobId };
        if (machine is not null)
            properties[DriveFileQuery.MachineProperty] = machine;
        if (installation is not null)
            properties[DriveFileQuery.InstallationProperty] = installation;
        return new { id, name, createdTime = created.UtcDateTime.ToString("yyyy-MM-ddTHH:mm:ss.fffZ"), appProperties = properties, size = size.ToString(), md5Checksum = md5 };
    }

    /// <summary>Serviço ligado a este Drive.</summary>
    public GoogleDriveStorageService Service(IConfigService config, ILoggerService logger, PortablePaths paths, string installation = "esta") =>
        new(config, new NoAuth(paths), new Headless(), logger, new FixedIdentity(installation, Environment.MachineName), new UploadSessionStore(paths))
        {
            HttpClientFactory = new Factory(this)
        };

    public static InMemoryConfigService Config()
    {
        var config = new InMemoryConfigService();
        config.Config.GoogleDrive.TargetFolderId = "destino";
        config.Config.GoogleDrive.Upload = new UploadSettings { FolderName = "Backups", FolderId = "envio", SubfolderPerComputer = false, SubfolderPerType = false, SubfolderPerJob = false, SubfolderPerMonth = false };
        return config;
    }

    private sealed class Factory(FakeDrive drive) : HttpClientFactory
    {
        protected override HttpMessageHandler CreateHandler(CreateHttpClientArgs args) => new Shared(drive);
    }

    // O serviço descarta o transporte a cada chamada; o Drive de mentira continua o mesmo.
    private sealed class Shared(FakeDrive drive) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken) =>
            drive.SendAsync(request, cancellationToken);
    }

    private sealed class Headless : IRuntimeContext
    {
        public bool AllowInteractiveAuthorization => false;
    }

    private sealed class NoAuth(PortablePaths paths) : IGoogleDriveAuthProvider, IConfigurableHttpClientInitializer
    {
        public string TokensDirectory => paths.TokensDirectory;

        public Task<IConfigurableHttpClientInitializer> AuthorizeAsync(GoogleDriveSettings settings, bool allowInteractive, CancellationToken cancellationToken = default) =>
            Task.FromResult<IConfigurableHttpClientInitializer>(this);

        public Task ForgetOAuthTokenAsync(CancellationToken cancellationToken = default) => Task.CompletedTask;

        public void Initialize(ConfigurableHttpClient httpClient)
        {
        }
    }
}

internal sealed record FixedIdentity(string Id, string ComputerName) : IInstallationIdentity;
