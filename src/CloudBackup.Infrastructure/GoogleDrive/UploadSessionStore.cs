using CloudBackup.Infrastructure.Portability;
using CloudBackup.Infrastructure.Security;
using CloudBackup.Infrastructure.Serialization;

namespace CloudBackup.Infrastructure.GoogleDrive;

/// <summary>Um envio em andamento, com o endereço que o Google deu para continuá-lo.</summary>
public sealed class UploadSession
{
    /// <summary>Arquivo local.</summary>
    public string LocalFile { get; set; } = string.Empty;

    /// <summary>Tamanho do arquivo local.</summary>
    public long Length { get; set; }

    /// <summary>MD5 do arquivo local: se mudou, o envio recomeça.</summary>
    public string Md5 { get; set; } = string.Empty;

    /// <summary>Tarefa.</summary>
    public string JobId { get; set; } = string.Empty;

    /// <summary>Pasta do Drive configurada quando o envio começou.</summary>
    public string TargetFolderId { get; set; } = string.Empty;

    /// <summary>Endereço da sessão, cifrado quando há senha mestra.</summary>
    public string SessionUri { get; set; } = string.Empty;

    /// <summary>Início do envio.</summary>
    public DateTimeOffset StartedAt { get; set; }
}

/// <summary>
/// Guarda em <c>backup/envios-em-andamento.json</c> os envios que ainda não terminaram.
/// Falhas aqui só fazem o envio recomeçar do zero.
/// </summary>
public sealed class UploadSessionStore(PortablePaths paths)
{
    /// <summary>O Google mantém uma sessão por uma semana; um dia de folga.</summary>
    public static readonly TimeSpan Lifetime = TimeSpan.FromDays(6);

    private readonly SemaphoreSlim _gate = new(1, 1);

    /// <summary>Arquivo do controle.</summary>
    public string FilePath => Path.Combine(paths.BackupDirectory, "envios-em-andamento.json");

    /// <summary>Todos os envios guardados.</summary>
    public async Task<IReadOnlyList<UploadSession>> ReadAsync(CancellationToken cancellationToken = default)
    {
        try
        {
            return File.Exists(FilePath)
                ? await JsonFileStore.ReadAsync<List<UploadSession>>(FilePath, cancellationToken).ConfigureAwait(false)
                : [];
        }
        catch (Domain.Exceptions.ConfigurationException)
        {
            return [];
        }
    }

    /// <summary>Endereço para continuar este arquivo, ou nulo.</summary>
    public async Task<Uri?> FindAsync(string localFile, long length, string md5, string targetFolderId, CancellationToken cancellationToken)
    {
        var session = (await ReadAsync(cancellationToken).ConfigureAwait(false)).FirstOrDefault(item => SameFile(item.LocalFile, localFile));
        if (session is null
            || session.Length != length
            || !string.Equals(session.Md5, md5, StringComparison.OrdinalIgnoreCase)
            || !string.Equals(session.TargetFolderId, targetFolderId, StringComparison.Ordinal)
            || DateTimeOffset.Now - session.StartedAt > Lifetime)
        {
            return null;
        }

        var text = session.SessionUri;
        if (text.StartsWith(SecretVault.TextPrefix, StringComparison.Ordinal)
            && (SecretVault.Current is null || !SecretVault.Current.TryUnprotectText(text, out text)))
        {
            return null;
        }

        // Só endereços do próprio Google: o arquivo fica na pasta portátil e poderia ter sido alterado.
        return Uri.TryCreate(text, UriKind.Absolute, out var uri)
            && uri.Scheme == Uri.UriSchemeHttps
            && uri.Host.EndsWith(".googleapis.com", StringComparison.OrdinalIgnoreCase)
            ? uri
            : null;
    }

    /// <summary>Guarda ou troca o envio deste arquivo.</summary>
    public Task SaveAsync(UploadSession session)
    {
        ArgumentNullException.ThrowIfNull(session);
        if (SecretVault.Current is { IsUnlocked: true } vault)
            session.SessionUri = vault.ProtectText(session.SessionUri);

        return ChangeAsync(items =>
        {
            items.RemoveAll(item => SameFile(item.LocalFile, session.LocalFile));
            items.Add(session);
        });
    }

    /// <summary>Esquece o envio deste arquivo.</summary>
    public async Task RemoveAsync(string localFile)
    {
        if (File.Exists(FilePath))
            await ChangeAsync(items => items.RemoveAll(item => SameFile(item.LocalFile, localFile))).ConfigureAwait(false);
    }

    private async Task ChangeAsync(Action<List<UploadSession>> change)
    {
        await _gate.WaitAsync().ConfigureAwait(false);
        try
        {
            var items = (await ReadAsync().ConfigureAwait(false)).ToList();
            change(items);
            await JsonFileStore.WriteAtomicAsync(FilePath, items, CancellationToken.None).ConfigureAwait(false);
        }
        catch (Domain.Exceptions.ConfigurationException)
        {
            // Sem o controle, um envio interrompido apenas recomeça.
        }
        finally
        {
            _gate.Release();
        }
    }

    private static bool SameFile(string left, string right) => string.Equals(
        left,
        right,
        OperatingSystem.IsWindows() ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal);
}
