using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Serialization;
using CloudBackup.Domain.Exceptions;

namespace CloudBackup.Infrastructure.Serialization;

/// <summary>
/// Leitura e gravação JSON indentada, com troca atômica do arquivo final.
/// </summary>
internal static class JsonFileStore
{
    /// <summary>
    /// Opções comuns: indentação, camelCase nas propriedades e nomes de enum como no código.
    /// O codificador relaxado mantém acentos legíveis. Aspas continuam escapadas porque o JSON exige.
    /// </summary>
    public static JsonSerializerOptions Options { get; } = CreateOptions();

    /// <summary>Lê um documento JSON. Falha se o conteúdo não for um objeto.</summary>
    public static async Task<T> ReadAsync<T>(string path, CancellationToken cancellationToken)
    {
        try
        {
            await using var stream = new FileStream(
                path,
                FileMode.Open,
                FileAccess.Read,
                FileShare.Read,
                bufferSize: 4096,
                FileOptions.Asynchronous);

            var value = await JsonSerializer.DeserializeAsync<T>(stream, Options, cancellationToken).ConfigureAwait(false);
            if (value is null)
            {
                throw new ConfigurationException(
                    $"O arquivo '{path}' está vazio ou não contém um objeto JSON válido. Ele não foi sobrescrito.");
            }

            return value;
        }
        catch (ConfigurationException)
        {
            throw;
        }
        catch (JsonException exception)
        {
            throw new ConfigurationException(
                $"O arquivo '{path}' não é um JSON válido. Ele não foi sobrescrito.",
                exception);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            throw new ConfigurationException($"Não foi possível ler '{path}'.", exception);
        }
    }

    /// <summary>
    /// Grava em um arquivo temporário na mesma pasta e só então substitui o destino.
    /// </summary>
    public static async Task WriteAtomicAsync<T>(string path, T value, CancellationToken cancellationToken)
    {
        var directory = Path.GetDirectoryName(path);
        if (string.IsNullOrEmpty(directory))
            directory = Directory.GetCurrentDirectory();

        Directory.CreateDirectory(directory);

        // Nome único para duas instâncias não disputarem o mesmo temporário.
        var tempPath = Path.Combine(
            directory,
            Path.GetFileName(path) + "." + Guid.NewGuid().ToString("N") + ".tmp");

        try
        {
            await using (var stream = new FileStream(
                tempPath,
                FileMode.CreateNew,
                FileAccess.Write,
                FileShare.None,
                bufferSize: 4096,
                FileOptions.Asynchronous))
            {
                await JsonSerializer.SerializeAsync(stream, value, Options, cancellationToken).ConfigureAwait(false);
                await stream.FlushAsync(cancellationToken).ConfigureAwait(false);
                stream.Flush(flushToDisk: true);
            }

            TryRestrictToCurrentUser(tempPath);
            // Outro processo (a janela e o agendador, por exemplo) pode estar trocando o mesmo arquivo agora.
            for (var attempt = 1; ; attempt++)
            {
                try
                {
                    File.Move(tempPath, path, overwrite: true);
                    break;
                }
                catch (Exception exception) when (attempt < 8 && exception is IOException or UnauthorizedAccessException)
                {
                    await Task.Delay(25 * attempt, cancellationToken).ConfigureAwait(false);
                }
            }

            TryRestrictToCurrentUser(path);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            TryDelete(tempPath);
            throw new ConfigurationException($"Não foi possível gravar '{path}'.", exception);
        }
    }

    private static JsonSerializerOptions CreateOptions()
    {
        var options = new JsonSerializerOptions
        {
            WriteIndented = true,
            PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
            PropertyNameCaseInsensitive = true,
            Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
            ReadCommentHandling = JsonCommentHandling.Skip,
            AllowTrailingCommas = true,
            DefaultIgnoreCondition = JsonIgnoreCondition.Never
        };

        options.Converters.Add(new ScheduleFrequencyJsonConverter());
        options.Converters.Add(new JsonStringEnumConverter());
        return options;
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

    private static void TryRestrictToCurrentUser(string path)
    {
        if (OperatingSystem.IsWindows())
            return;

        try
        {
            File.SetUnixFileMode(path, UnixFileMode.UserRead | UnixFileMode.UserWrite);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or PlatformNotSupportedException)
        {
            // A restrição é defesa extra. A gravação do JSON já foi concluída.
        }
    }
}
