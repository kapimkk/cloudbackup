using System.Net;
using CloudBackup.Domain.Abstractions;

namespace CloudBackup.Infrastructure.Portability;

/// <summary>
/// Espera a internet voltar antes do backup agendado. Quando o Windows acorda o computador para a tarefa,
/// o Wi-Fi leva alguns segundos para reconectar e o envio ao Drive falharia logo no começo.
/// </summary>
public static class NetworkReadiness
{
    /// <summary>Endereço consultado para saber se a internet respondeu.</summary>
    public const string ProbeHost = "www.googleapis.com";

    /// <summary>
    /// Devolve verdadeiro assim que <paramref name="probe"/> responder; falso quando o tempo acabar
    /// (o backup segue e o erro do envio aparece no log normalmente).
    /// </summary>
    public static async Task<bool> WaitAsync(
        ILoggerService logger,
        TimeSpan maximum,
        TimeSpan step,
        Func<CancellationToken, Task<bool>>? probe = null,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(logger);
        probe ??= ResolvesAsync;
        var started = DateTimeOffset.UtcNow;
        var warned = false;
        while (true)
        {
            if (await probe(cancellationToken).ConfigureAwait(false))
            {
                if (warned)
                {
                    await logger.LogInformationAsync(
                            "Internet disponível depois de " + (int)(DateTimeOffset.UtcNow - started).TotalSeconds + " s.",
                            cancellationToken)
                        .ConfigureAwait(false);
                }

                return true;
            }

            if (DateTimeOffset.UtcNow - started >= maximum)
            {
                await logger.LogWarningAsync(
                        "Sem internet depois de " + (int)maximum.TotalSeconds + " s. O backup segue mesmo assim; o envio ao Drive pode falhar.",
                        cancellationToken)
                    .ConfigureAwait(false);
                return false;
            }

            if (!warned)
            {
                warned = true;
                await logger.LogInformationAsync("Aguardando a internet (o computador pode ter acabado de acordar)...", cancellationToken)
                    .ConfigureAwait(false);
            }

            await Task.Delay(step, cancellationToken).ConfigureAwait(false);
        }
    }

    private static async Task<bool> ResolvesAsync(CancellationToken cancellationToken)
    {
        try
        {
            using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            timeout.CancelAfter(TimeSpan.FromSeconds(10));
            var addresses = await Dns.GetHostAddressesAsync(ProbeHost, timeout.Token).ConfigureAwait(false);
            return addresses.Length > 0;
        }
        catch (Exception exception) when (exception is System.Net.Sockets.SocketException or OperationCanceledException && !cancellationToken.IsCancellationRequested)
        {
            return false;
        }
    }
}
