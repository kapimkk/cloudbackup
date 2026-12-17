using Google.Apis.Auth.OAuth2;
using Google.Apis.Http;

namespace CloudBackup.Infrastructure.GoogleDrive;

/// <summary>
/// Autentica conta de serviço ou OAuth de desktop sem sair da pasta portátil.
/// </summary>
public interface IGoogleDriveAuthProvider
{
    /// <summary>Pasta <c>tokens</c> ao lado do executável.</summary>
    string TokensDirectory { get; }

    /// <summary>
    /// Produz a credencial do modo configurado.
    /// No modo sem interface, o OAuth sem token gravado falha na hora.
    /// </summary>
    Task<IConfigurableHttpClientInitializer> AuthorizeAsync(
        CloudBackup.Domain.Configuration.GoogleDriveSettings settings,
        bool allowInteractive,
        CancellationToken cancellationToken = default);

    /// <summary>Apaga o token OAuth gravado em <see cref="TokensDirectory"/>.</summary>
    Task ForgetOAuthTokenAsync(CancellationToken cancellationToken = default);
}
