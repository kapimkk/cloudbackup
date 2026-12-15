using System.Net;
using CloudBackup.Domain.Abstractions;
using Google;

namespace CloudBackup.Infrastructure.GoogleDrive;

/// <summary>
/// Repete chamadas do Drive em 429 e 5xx, com espera crescente.
/// </summary>
internal static class GoogleApiRetry
{
    private static readonly int[] DelaysSeconds = [1, 2, 4, 8, 16];

    public static async Task<T> ExecuteAsync<T>(
        Func<Task<T>> action,
        ILoggerService logger,
        CancellationToken cancellationToken)
    {
        for (var attempt = 0; ; attempt++)
        {
            try
            {
                return await action().ConfigureAwait(false);
            }
            catch (Exception exception) when (IsTransient(exception) && attempt < DelaysSeconds.Length)
            {
                var delay = TimeSpan.FromSeconds(DelaysSeconds[attempt]);
                await logger.LogWarningAsync(
                        $"Chamada ao Google Drive falhou de forma transitória ({Describe(exception)}). Nova tentativa em {DelaysSeconds[attempt]}s.",
                        cancellationToken)
                    .ConfigureAwait(false);
                await Task.Delay(delay, cancellationToken).ConfigureAwait(false);
            }
        }
    }

    public static bool IsTransient(Exception exception)
    {
        var status = StatusCode(exception);
        return status == HttpStatusCode.TooManyRequests || (int)status >= 500;
    }

    private static string Describe(Exception exception)
    {
        var status = StatusCode(exception);
        return status == 0 ? exception.GetType().Name : ((int)status).ToString(System.Globalization.CultureInfo.InvariantCulture);
    }

    private static HttpStatusCode StatusCode(Exception exception)
    {
        return exception switch
        {
            GoogleApiException google => google.HttpStatusCode,
            HttpRequestException => HttpStatusCode.ServiceUnavailable,
            _ => 0
        };
    }
}
