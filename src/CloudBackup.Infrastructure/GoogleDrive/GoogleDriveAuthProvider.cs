using CloudBackup.Domain.Abstractions;
using CloudBackup.Domain.Configuration;
using CloudBackup.Domain.Enums;
using CloudBackup.Domain.Exceptions;
using CloudBackup.Infrastructure.Portability;
using Google.Apis.Auth.OAuth2;
using Google.Apis.Auth.OAuth2.Flows;
using Google.Apis.Auth.OAuth2.Responses;
using Google.Apis.Drive.v3;
using Google.Apis.Http;
using Google.Apis.Util.Store;

namespace CloudBackup.Infrastructure.GoogleDrive;

/// <summary>
/// Cria a credencial do Google Drive a partir de um arquivo na pasta portátil.
/// </summary>
public sealed class GoogleDriveAuthProvider(PortablePaths paths, ILoggerService logger, OAuthBrowserChoice? browser = null) : IGoogleDriveAuthProvider
{
    /// <summary>Identificador fixo do token OAuth desta aplicação.</summary>
    public const string OAuthUserId = "cloudbackup-portable";

    /// <summary>
    /// Mensagem exigida quando o modo headless ainda não tem refresh token.
    /// </summary>
    public const string OAuthTokenMissingMessage =
        "OAuth token not found. Open the application in GUI mode once to authorize your Google account.";

    /// <inheritdoc />
    public string TokensDirectory => paths.TokensDirectory;

    /// <inheritdoc />
    public async Task<IConfigurableHttpClientInitializer> AuthorizeAsync(
        GoogleDriveSettings settings,
        bool allowInteractive,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(settings);
        var credentialPath = PortableCredentialPath.Resolve(paths.RootDirectory, settings.CredentialsFilePath);
        if (!File.Exists(credentialPath))
        {
            throw new BackupExecutionException(
                $"Arquivo de credenciais do Google Drive não encontrado: {credentialPath}");
        }

        if (settings.AuthType == AuthType.ServiceAccount)
            return await CreateServiceAccountAsync(credentialPath, cancellationToken).ConfigureAwait(false);

        return await CreateOAuthAsync(credentialPath, allowInteractive, cancellationToken).ConfigureAwait(false);
    }

    private async Task<IConfigurableHttpClientInitializer> CreateServiceAccountAsync(
        string credentialPath,
        CancellationToken cancellationToken)
    {
        try
        {
            var credential = await CredentialFactory.FromFileAsync<GoogleCredential>(credentialPath, cancellationToken)
                .ConfigureAwait(false);
            return credential.CreateScoped(DriveService.ScopeConstants.Drive);
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (BackupExecutionException)
        {
            throw;
        }
        catch (Exception exception)
        {
            await logger.LogErrorAsync(
                    $"Falha ao ler a conta de serviço em '{credentialPath}'. {exception.GetType().Name}.",
                    cancellationToken: cancellationToken)
                .ConfigureAwait(false);
            throw new BackupExecutionException(
                $"Não foi possível ler a conta de serviço em '{credentialPath}'. Confira se o arquivo é uma chave JSON de conta de serviço.");
        }
    }

    private async Task<IConfigurableHttpClientInitializer> CreateOAuthAsync(
        string credentialPath,
        bool allowInteractive,
        CancellationToken cancellationToken)
    {
        var store = new FileDataStore(TokensDirectory, fullPath: true);
        if (!allowInteractive && !await HasRefreshTokenAsync(store).ConfigureAwait(false))
        {
            await logger.LogErrorAsync(OAuthTokenMissingMessage, cancellationToken: cancellationToken).ConfigureAwait(false);
            throw new BackupExecutionException(OAuthTokenMissingMessage);
        }

        try
        {
            await using var stream = new FileStream(
                credentialPath,
                FileMode.Open,
                FileAccess.Read,
                FileShare.Read,
                bufferSize: 4096,
                FileOptions.Asynchronous);
            var secrets = GoogleClientSecrets.FromStream(stream).Secrets;
            // select_account: o Google sempre mostra a lista de contas, em vez de entrar direto
            // na conta já aberta no navegador. consent: devolve um refresh token novo.
            var flow = new GoogleAuthorizationCodeFlow(new GoogleAuthorizationCodeFlow.Initializer
            {
                ClientSecrets = secrets,
                Scopes = [DriveService.ScopeConstants.Drive],
                DataStore = store,
                Prompt = "select_account consent",
                LoginHint = string.IsNullOrWhiteSpace(browser?.Profile?.Email) ? null : browser.Profile.Email
            });
            var installed = new AuthorizationCodeInstalledApp(flow, new ChromeProfileCodeReceiver(browser));
            return await installed.AuthorizeAsync(OAuthUserId, cancellationToken).ConfigureAwait(false);
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (BackupExecutionException)
        {
            throw;
        }
        catch (Exception exception)
        {
            await logger.LogErrorAsync(
                    $"Falha na autorização OAuth. {exception.GetType().Name}.",
                    cancellationToken: cancellationToken)
                .ConfigureAwait(false);
            throw new BackupExecutionException(
                "Não foi possível autorizar a conta Google. Confira o client_secret.json e conclua o login no navegador.");
        }
    }

    /// <inheritdoc />
    public async Task ForgetOAuthTokenAsync(CancellationToken cancellationToken = default)
    {
        if (!Directory.Exists(TokensDirectory))
            return;

        await new FileDataStore(TokensDirectory, fullPath: true).ClearAsync().ConfigureAwait(false);
        await logger.LogInformationAsync("Autorização da conta Google removida deste computador (pasta tokens).", cancellationToken)
            .ConfigureAwait(false);
    }

    private static async Task<bool> HasRefreshTokenAsync(FileDataStore store)
    {
        var token = await store.GetAsync<TokenResponse>(OAuthUserId).ConfigureAwait(false);
        return !string.IsNullOrWhiteSpace(token?.RefreshToken);
    }
}
