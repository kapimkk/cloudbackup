using CloudBackup.Domain.Configuration;
using CloudBackup.Domain.Enums;
using CloudBackup.Domain.Exceptions;
using CloudBackup.Infrastructure.GoogleDrive;
using CloudBackup.Infrastructure.Portability;
using CloudBackup.Tests.Support;

namespace CloudBackup.Tests.GoogleDrive;

public sealed class GoogleDriveAuthProviderTests : TempWorkspace
{
    [Fact]
    public async Task Forgetting_the_account_removes_the_saved_token()
    {
        Directory.CreateDirectory(Paths.TokensDirectory);
        var token = Path.Combine(Paths.TokensDirectory, "Google.Apis.Auth.OAuth2.Responses.TokenResponse-" + GoogleDriveAuthProvider.OAuthUserId);
        await File.WriteAllTextAsync(token, "{\"refresh_token\":\"x\"}");
        var provider = new GoogleDriveAuthProvider(Paths, new RecordingLogger());

        await provider.ForgetOAuthTokenAsync();

        Assert.False(File.Exists(token));
        await provider.ForgetOAuthTokenAsync();
    }

    [Fact]
    public void Folder_not_found_names_the_connected_account_and_the_way_out()
    {
        var oauth = GoogleDriveStorageService.FolderNotVisible("antiga@gmail.com", "pasta123", AuthType.OAuthDesktop);
        var service = GoogleDriveStorageService.FolderNotVisible("robo@projeto.iam.gserviceaccount.com", "pasta123", AuthType.ServiceAccount);

        Assert.Contains("antiga@gmail.com", oauth, StringComparison.Ordinal);
        Assert.Contains("pasta123", oauth, StringComparison.Ordinal);
        Assert.Contains("Trocar conta Google", oauth, StringComparison.Ordinal);
        Assert.Contains("Compartilhe", service, StringComparison.Ordinal);
    }

    [Fact]
    public void Relative_credential_path_stays_inside_the_portable_root()
    {
        var resolved = PortableCredentialPath.Resolve(Root, "credentials/service-account.json");

        Assert.Equal(Path.GetFullPath(Path.Combine(Root, "credentials", "service-account.json")), resolved);
    }

    [Fact]
    public async Task Headless_oauth_without_a_token_fails_before_opening_a_browser()
    {
        var secret = Path.Combine(Root, "client_secret.json");
        await File.WriteAllTextAsync(secret, "{}");
        var provider = new GoogleDriveAuthProvider(Paths, new RecordingLogger());
        var settings = new GoogleDriveSettings
        {
            AuthType = AuthType.OAuthDesktop,
            CredentialsFilePath = secret
        };

        var exception = await Assert.ThrowsAsync<BackupExecutionException>(() =>
            provider.AuthorizeAsync(settings, allowInteractive: false));

        Assert.Equal(GoogleDriveAuthProvider.OAuthTokenMissingMessage, exception.Message);
    }

    [Fact]
    public async Task Missing_service_account_file_fails_with_the_resolved_path()
    {
        var provider = new GoogleDriveAuthProvider(Paths, new RecordingLogger());
        var settings = new GoogleDriveSettings
        {
            AuthType = AuthType.ServiceAccount,
            CredentialsFilePath = "credentials/service-account.json"
        };

        var exception = await Assert.ThrowsAsync<BackupExecutionException>(() =>
            provider.AuthorizeAsync(settings, allowInteractive: false));

        Assert.Contains("service-account.json", exception.Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Invalid_service_account_json_does_not_hang()
    {
        var file = Path.Combine(Root, "credentials", "service-account.json");
        Directory.CreateDirectory(Path.GetDirectoryName(file)!);
        await File.WriteAllTextAsync(file, """{ "type": "not-a-google-credential" }""");
        var provider = new GoogleDriveAuthProvider(Paths, new RecordingLogger());
        var settings = new GoogleDriveSettings
        {
            AuthType = AuthType.ServiceAccount,
            CredentialsFilePath = "credentials/service-account.json"
        };

        var exception = await Assert.ThrowsAsync<BackupExecutionException>(() =>
            provider.AuthorizeAsync(settings, allowInteractive: false));

        Assert.Contains("conta de serviço", exception.Message, StringComparison.OrdinalIgnoreCase);
    }
}
