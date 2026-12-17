using Google.Apis.Json;
using Google.Apis.Util.Store;

namespace CloudBackup.Infrastructure.Security;

/// <summary>
/// Igual ao <see cref="FileDataStore"/> do Google (mesmos nomes de arquivo em tokens/), mas cada token é
/// gravado cifrado pelo cofre. Tokens antigos em texto continuam sendo lidos.
/// </summary>
public sealed class EncryptedFileDataStore(string directory, SecretVault? vault = null) : IDataStore
{
    private readonly SemaphoreSlim _gate = new(1, 1);

    /// <summary>Pasta dos tokens.</summary>
    public string Directory { get; } = directory;

    private SecretVault? Vault => vault ?? SecretVault.Current;

    /// <inheritdoc />
    public async Task StoreAsync<T>(string key, T value)
    {
        ArgumentException.ThrowIfNullOrEmpty(key);
        var json = NewtonsoftJsonSerializer.Instance.Serialize(value);
        await _gate.WaitAsync().ConfigureAwait(false);
        try
        {
            SecureFile.WriteAllText(PathFor<T>(key), json, Vault);
        }
        finally
        {
            _gate.Release();
        }
    }

    /// <inheritdoc />
    public async Task DeleteAsync<T>(string key)
    {
        ArgumentException.ThrowIfNullOrEmpty(key);
        await _gate.WaitAsync().ConfigureAwait(false);
        try
        {
            var path = PathFor<T>(key);
            if (File.Exists(path))
                File.Delete(path);
        }
        finally
        {
            _gate.Release();
        }
    }

    /// <inheritdoc />
    public async Task<T> GetAsync<T>(string key)
    {
        ArgumentException.ThrowIfNullOrEmpty(key);
        await _gate.WaitAsync().ConfigureAwait(false);
        try
        {
            var path = PathFor<T>(key);
            if (!File.Exists(path))
                return default!;

            var json = SecureFile.ReadAllText(path, Vault);
            return NewtonsoftJsonSerializer.Instance.Deserialize<T>(json);
        }
        finally
        {
            _gate.Release();
        }
    }

    /// <inheritdoc />
    public async Task ClearAsync()
    {
        await _gate.WaitAsync().ConfigureAwait(false);
        try
        {
            if (System.IO.Directory.Exists(Directory))
            {
                System.IO.Directory.Delete(Directory, recursive: true);
                System.IO.Directory.CreateDirectory(Directory);
            }
        }
        finally
        {
            _gate.Release();
        }
    }

    private string PathFor<T>(string key) =>
        Path.Combine(Directory, FileDataStore.GenerateStoredKey(key, typeof(T)));
}
