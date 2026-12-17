using CloudBackup.Application.Dtos;
using CloudBackup.Application.UseCases;
using CloudBackup.Domain.Abstractions;
using CloudBackup.Domain.Configuration;
using CloudBackup.Domain.Enums;
using CloudBackup.Infrastructure.GoogleDrive;
using CloudBackup.Infrastructure.Portability;
using CloudBackup.UI.Services;
using CloudBackup.UI.ViewModels;

namespace CloudBackup.Tests.UI;

public sealed class CloudConfigViewModelTests : IDisposable
{
    private readonly string _root = Path.Combine(Path.GetTempPath(), "cb-cloud-" + Guid.NewGuid().ToString("N"));

    public CloudConfigViewModelTests()
    {
        Directory.CreateDirectory(_root);
    }

    [Fact]
    public async Task Test_saves_the_form_before_calling_google()
    {
        var json = Path.Combine(_root, "client_secret.json");
        await File.WriteAllTextAsync(json, "{}");
        var store = new MemoryConfiguration();
        var cloud = new RecordingCloud(store);
        var activity = new UiActivity();
        var viewModel = new CloudConfigViewModel(
            new ConfigSectionStore(store, store),
            new IdleDesktop(),
            new PortablePaths(_root),
            cloud,
            activity);
        await viewModel.LoadAsync();
        viewModel.SelectedAuthType = FieldOptions.AuthTypes.Single(option => option.Value == AuthType.OAuthDesktop);
        viewModel.CredentialsFilePath = "client_secret.json";
        viewModel.CopyCredentialIntoPortableFolder = true;
        viewModel.TargetFolderId = "https://drive.google.com/drive/u/0/folders/1AbCdEfGhIjKlMnOpQrStUvWxYz012345";
        viewModel.UploadFolderName = "Backups Empresa";

        await viewModel.TestConnectionCommand.ExecuteAsync(null);

        Assert.Equal(AuthType.OAuthDesktop, store.Config.GoogleDrive.AuthType);
        Assert.Equal("credentials/client_secret.json", store.Config.GoogleDrive.CredentialsFilePath);
        Assert.Equal("1AbCdEfGhIjKlMnOpQrStUvWxYz012345", store.Config.GoogleDrive.TargetFolderId);
        Assert.Equal(1, cloud.TestCalls);
        Assert.Contains("pessoa@gmail.com", activity.Message, StringComparison.Ordinal);
        Assert.False(activity.IsError);
    }

    [Fact]
    public async Task Authorize_does_not_call_google_when_the_json_is_missing()
    {
        var store = new MemoryConfiguration();
        var cloud = new RecordingCloud(store);
        var activity = new UiActivity();
        var viewModel = new CloudConfigViewModel(
            new ConfigSectionStore(store, store),
            new IdleDesktop(),
            new PortablePaths(_root),
            cloud,
            activity);
        await viewModel.LoadAsync();
        viewModel.CredentialsFilePath = "credentials/nao-existe.json";
        viewModel.UploadFolderName = "Backups Empresa";

        await viewModel.AuthorizeCommand.ExecuteAsync(null);

        Assert.Equal(0, cloud.AuthorizeCalls);
        Assert.Contains("Não encontrei", activity.Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Typed_service_account_is_written_to_chaves_json_and_used()
    {
        var store = new MemoryConfiguration();
        var cloud = new RecordingCloud(store);
        var activity = new UiActivity();
        var paths = new PortablePaths(_root);
        var viewModel = new CloudConfigViewModel(
            new ConfigSectionStore(store, store),
            new IdleDesktop(),
            paths,
            cloud,
            activity);
        await viewModel.LoadAsync();
        viewModel.SelectedAuthType = FieldOptions.AuthTypes.Single(option => option.Value == AuthType.ServiceAccount);
        viewModel.UseManualKey = true;
        viewModel.ClientEmail = "backup@projeto.iam.gserviceaccount.com";
        viewModel.PrivateKey = "-----BEGIN PRIVATE KEY-----\nabc\n-----END PRIVATE KEY-----\n";
        viewModel.TargetFolderId = "pasta123";
        viewModel.UploadFolderName = "Backups Empresa";

        await viewModel.SaveCommand.ExecuteAsync(null);

        Assert.False(activity.IsError, activity.Message);
        Assert.True(File.Exists(paths.ServiceAccountFilePath));
        Assert.Equal(AuthType.ServiceAccount, store.Config.GoogleDrive.AuthType);
        Assert.Equal("credentials/chaves.json", store.Config.GoogleDrive.CredentialsFilePath);
        Assert.Equal("projeto", viewModel.ProjectId);
    }

    [Fact]
    public async Task Typed_service_account_requires_email_and_key()
    {
        var store = new MemoryConfiguration();
        var activity = new UiActivity();
        var viewModel = new CloudConfigViewModel(
            new ConfigSectionStore(store, store),
            new IdleDesktop(),
            new PortablePaths(_root),
            new RecordingCloud(store),
            activity);
        await viewModel.LoadAsync();
        viewModel.SelectedAuthType = FieldOptions.AuthTypes.Single(option => option.Value == AuthType.ServiceAccount);
        viewModel.UseManualKey = true;

        await viewModel.SaveCommand.ExecuteAsync(null);

        Assert.True(activity.IsError);
        Assert.Equal(string.Empty, store.Config.GoogleDrive.CredentialsFilePath);
    }

    [Fact]
    public async Task OAuth_without_token_reports_missing_authorization()
    {
        var store = new MemoryConfiguration();
        store.Config.GoogleDrive.AuthType = AuthType.OAuthDesktop;
        store.Config.GoogleDrive.CredentialsFilePath = "credentials/client_secret.json";
        store.Config.GoogleDrive.TargetFolderId = "pasta123";
        store.Config.GoogleDrive.Upload.FolderName = "Backups Empresa";
        var viewModel = new CloudConfigViewModel(
            new ConfigSectionStore(store, store),
            new IdleDesktop(),
            new PortablePaths(_root),
            new RecordingCloud(store),
            new UiActivity());

        await viewModel.LoadAsync();
        Assert.False(viewModel.IsReady);
        Assert.Contains("autorizar", viewModel.AccountStatus, StringComparison.Ordinal);

        Directory.CreateDirectory(Path.Combine(_root, "tokens"));
        await File.WriteAllTextAsync(Path.Combine(_root, "tokens", "token"), "{}");
        viewModel.RefreshTokenState();
        Assert.True(viewModel.IsReady);
    }

    private static string FakeClient(string id) =>
        "{\"installed\":{\"client_id\":\"" + id + "-teste.apps.googleusercontent.com\",\"client_secret\":\"segredo-falso\",\"redirect_uris\":[\"http://localhost\"]}}";

    private async Task<(CloudConfigViewModel ViewModel, MemoryConfiguration Store, RecordingCloud Cloud, UiActivity Activity, IdleDesktop Desktop)> OAuthFormAsync(
        int choice = 0, bool withToken = true, OAuthBrowserChoice? browser = null, ChromeState? chrome = null)
    {
        var credentials = Path.Combine(_root, "credentials");
        Directory.CreateDirectory(credentials);
        await File.WriteAllTextAsync(Path.Combine(credentials, "client_secret_111.json"), FakeClient("111"));
        await File.WriteAllTextAsync(Path.Combine(credentials, "client_secret_222.json"), FakeClient("222"));
        var tokens = Path.Combine(_root, "tokens");
        if (withToken)
        {
            Directory.CreateDirectory(tokens);
            await File.WriteAllTextAsync(Path.Combine(tokens, "token"), "{}");
        }

        var store = new MemoryConfiguration();
        store.Config.GoogleDrive.AuthType = AuthType.OAuthDesktop;
        store.Config.GoogleDrive.CredentialsFilePath = "credentials/client_secret_111.json";
        store.Config.GoogleDrive.TargetFolderId = "pastaContaNova";
        store.Config.GoogleDrive.AccountEmail = "antiga@gmail.com";
        store.Config.GoogleDrive.Upload.FolderName = "Backups";
        store.Config.GoogleDrive.Upload.FolderId = "pastaDaContaAntiga";
        var cloud = new RecordingCloud(store, tokens);
        var activity = new UiActivity();
        var desktop = new IdleDesktop { Choice = choice };
        var viewModel = new CloudConfigViewModel(
            new ConfigSectionStore(store, store), desktop, new PortablePaths(_root), cloud, activity,
            browser: browser, detectChrome: () => chrome ?? ChromeState.None);
        await viewModel.LoadAsync();
        return (viewModel, store, cloud, activity, desktop);
    }

    [Fact]
    public async Task Switch_account_signs_out_asks_for_the_account_and_shows_the_new_one()
    {
        var (viewModel, store, cloud, activity, desktop) = await OAuthFormAsync(choice: 0);
        Assert.Contains("antiga@gmail.com", viewModel.ConnectedAccountText, StringComparison.Ordinal);
        cloud.Email = "nova@gmail.com";

        await viewModel.SwitchAccountCommand.ExecuteAsync(null);

        Assert.Contains("antiga@gmail.com", Assert.Single(desktop.Questions), StringComparison.Ordinal);
        Assert.Equal(1, cloud.SignOuts);
        Assert.Equal(1, cloud.AuthorizeCalls);
        Assert.Equal(1, cloud.TestCalls);
        Assert.False(activity.IsError, activity.Message);
        Assert.Equal("nova@gmail.com", store.Config.GoogleDrive.AccountEmail);
        Assert.Equal(string.Empty, store.Config.GoogleDrive.Upload.FolderId);
        Assert.Contains("nova@gmail.com", viewModel.ConnectedAccountText, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Cancelled_switch_keeps_the_current_account()
    {
        var (viewModel, store, cloud, _, _) = await OAuthFormAsync(choice: 1);

        await viewModel.SwitchAccountCommand.ExecuteAsync(null);

        Assert.Equal(0, cloud.SignOuts);
        Assert.Equal(0, cloud.AuthorizeCalls);
        Assert.Equal("antiga@gmail.com", store.Config.GoogleDrive.AccountEmail);
        Assert.Equal("pastaDaContaAntiga", store.Config.GoogleDrive.Upload.FolderId);
    }

    [Fact]
    public async Task Wrong_account_after_authorizing_is_reported_with_the_account_email()
    {
        var (viewModel, _, cloud, activity, _) = await OAuthFormAsync();
        cloud.FolderError = "A conta conectada (antiga@gmail.com) não encontra a pasta do Drive pastaContaNova. Clique em Trocar conta Google.";

        await viewModel.AuthorizeCommand.ExecuteAsync(null);

        Assert.True(activity.IsError);
        Assert.Contains("Trocar conta Google", activity.Message, StringComparison.Ordinal);
        Assert.False(viewModel.IsReady);
    }

    [Fact]
    public async Task Choosing_another_credential_json_discards_the_old_authorization()
    {
        var (viewModel, store, cloud, _, _) = await OAuthFormAsync();
        viewModel.CredentialsFilePath = "credentials/client_secret_222.json";

        await viewModel.SaveCommand.ExecuteAsync(null);

        Assert.Equal(1, cloud.SignOuts);
        Assert.Equal(string.Empty, store.Config.GoogleDrive.AccountEmail);
        Assert.Equal(string.Empty, store.Config.GoogleDrive.Upload.FolderId);
        Assert.False(viewModel.HasOAuthToken);
        Assert.Contains("autorizar", viewModel.AccountStatus, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Saving_with_the_same_credential_keeps_the_authorization()
    {
        var (viewModel, _, cloud, _, _) = await OAuthFormAsync();

        await viewModel.SaveCommand.ExecuteAsync(null);

        Assert.Equal(0, cloud.SignOuts);
        Assert.True(viewModel.HasOAuthToken);
    }

    [Fact]
    public async Task Abandoned_google_login_times_out_and_buttons_work_again()
    {
        var (viewModel, _, cloud, activity, _) = await OAuthFormAsync(withToken: false);
        cloud.HangOnAuthorize = true;
        viewModel.CloudTimeout = TimeSpan.FromMilliseconds(100);

        await viewModel.AuthorizeCommand.ExecuteAsync(null);

        Assert.True(activity.IsError);
        Assert.Contains("não terminou", activity.Message, StringComparison.Ordinal);
        Assert.False(activity.IsRunning);
        Assert.False(activity.CanCancel);
        Assert.True(viewModel.AuthorizeCommand.CanExecute(null));

        cloud.HangOnAuthorize = false;
        await viewModel.AuthorizeCommand.ExecuteAsync(null);
        Assert.False(activity.IsError, activity.Message);
        Assert.Equal(2, cloud.AuthorizeCalls);
    }

    [Fact]
    public async Task Cancel_button_stops_a_google_login_that_went_wrong()
    {
        var (viewModel, _, cloud, activity, _) = await OAuthFormAsync(withToken: false);
        cloud.HangOnAuthorize = true;

        var running = viewModel.AuthorizeCommand.ExecuteAsync(null);
        for (var wait = 0; wait < 200 && !activity.CanCancel; wait++)
            await Task.Delay(10);
        Assert.True(activity.CancelCommand.CanExecute(null));
        activity.CancelCommand.Execute(null);
        await running;

        Assert.True(activity.IsError);
        Assert.Contains("cancelado", activity.Message, StringComparison.Ordinal);
        Assert.False(activity.IsRunning);
        Assert.True(viewModel.AuthorizeCommand.CanExecute(null));
    }

    private static ChromeState TwoOpenProfiles() => new(
        @"C:\Chrome\chrome.exe",
        [new ChromeProfile("Default", "Pessoal", "pessoal@gmail.com"), new ChromeProfile("Profile 2", "Trabalho", "trabalho@empresa.com")],
        ["Default", "Profile 2"],
        true);

    [Fact]
    public async Task Two_open_chrome_profiles_ask_which_one_opens_the_login()
    {
        var browser = new OAuthBrowserChoice();
        var (viewModel, _, cloud, activity, desktop) = await OAuthFormAsync(choice: 1, withToken: false, browser: browser, chrome: TwoOpenProfiles());

        await viewModel.AuthorizeCommand.ExecuteAsync(null);

        Assert.Single(desktop.Questions);
        Assert.Equal("Profile 2", browser.Profile?.Directory);
        Assert.Equal(@"C:\Chrome\chrome.exe", browser.ChromePath);
        Assert.Equal(1, cloud.AuthorizeCalls);
        Assert.False(activity.IsError, activity.Message);
    }

    [Fact]
    public async Task Cancelling_the_profile_question_does_not_open_the_login()
    {
        var browser = new OAuthBrowserChoice();
        var (viewModel, _, cloud, activity, _) = await OAuthFormAsync(choice: 3, withToken: false, browser: browser, chrome: TwoOpenProfiles());

        await viewModel.AuthorizeCommand.ExecuteAsync(null);

        Assert.Equal(0, cloud.AuthorizeCalls);
        Assert.False(activity.IsRunning);
    }

    [Fact]
    public async Task Single_open_chrome_is_used_without_asking_and_authorized_account_needs_no_browser()
    {
        var browser = new OAuthBrowserChoice();
        var chrome = TwoOpenProfiles() with { OpenDirectories = ["Profile 2"] };
        var (viewModel, _, _, _, desktop) = await OAuthFormAsync(withToken: false, browser: browser, chrome: chrome);

        await viewModel.AuthorizeCommand.ExecuteAsync(null);

        Assert.Empty(desktop.Questions);
        Assert.Equal("Profile 2", browser.Profile?.Directory);

        var already = new OAuthBrowserChoice();
        var (authorized, _, _, _, asked) = await OAuthFormAsync(withToken: true, browser: already, chrome: TwoOpenProfiles());
        await authorized.AuthorizeCommand.ExecuteAsync(null);
        Assert.Empty(asked.Questions);
        Assert.Null(already.ChromePath);
    }

    public void Dispose()
    {
        if (Directory.Exists(_root))
            Directory.Delete(_root, recursive: true);
    }

    private sealed class MemoryConfiguration : ILoadConfigurationUseCase, ISaveConfigurationUseCase
    {
        public AppConfigDto Config { get; } = new();

        public int Saves { get; private set; }

        public Task<LoadConfigurationResult> ExecuteAsync(CancellationToken cancellationToken = default)
            => Task.FromResult(LoadConfigurationResult.Ok(Config, "config.json"));

        public Task<SaveConfigurationResult> ExecuteAsync(AppConfigDto config, CancellationToken cancellationToken = default)
        {
            Config.GoogleDrive.AuthType = config.GoogleDrive.AuthType;
            Config.GoogleDrive.CredentialsFilePath = config.GoogleDrive.CredentialsFilePath;
            Config.GoogleDrive.TargetFolderId = config.GoogleDrive.TargetFolderId;
            Config.GoogleDrive.AccountEmail = config.GoogleDrive.AccountEmail;
            Config.GoogleDrive.Upload = new UploadSettingsDto
            {
                FolderName = config.GoogleDrive.Upload.FolderName,
                FolderId = config.GoogleDrive.Upload.FolderId,
                SubfolderPerComputer = config.GoogleDrive.Upload.SubfolderPerComputer,
                SubfolderPerType = config.GoogleDrive.Upload.SubfolderPerType,
                SubfolderPerJob = config.GoogleDrive.Upload.SubfolderPerJob,
                SubfolderPerMonth = config.GoogleDrive.Upload.SubfolderPerMonth
            };
            Saves++;
            return Task.FromResult(SaveConfigurationResult.Ok());
        }
    }

    private sealed class RecordingCloud(MemoryConfiguration store, string? tokens = null) : ICloudStorageService
    {
        public int TestCalls { get; private set; }

        public int SignOuts { get; private set; }

        public string Email { get; set; } = "pessoa@gmail.com";

        public string? FolderError { get; set; }

        public Task<(bool Success, string Message)> SignOutAsync(CancellationToken cancellationToken = default)
        {
            SignOuts++;
            if (tokens is not null && Directory.Exists(tokens))
                Directory.Delete(tokens, recursive: true);
            return Task.FromResult((true, "desconectada"));
        }

        public int AuthorizeCalls { get; private set; }

        public Task UploadAsync(string localFilePath, BackupJob job, CancellationToken cancellationToken = default, IProgress<double>? progress = null)
            => Task.CompletedTask;

        public Task ApplyRetentionPolicyAsync(BackupJob job, CancellationToken cancellationToken = default)
            => Task.CompletedTask;

        public Task<(bool IsValid, string AccountEmail, string ErrorMessage)> TestConnectionAsync(CancellationToken cancellationToken = default)
        {
            TestCalls++;
            if (string.IsNullOrWhiteSpace(store.Config.GoogleDrive.CredentialsFilePath))
                return Task.FromResult((false, string.Empty, "O caminho do arquivo de credenciais do Google Drive não foi informado."));

            return FolderError is null
                ? Task.FromResult((true, Email, string.Empty))
                : Task.FromResult((false, Email, FolderError));
        }

        public bool HangOnAuthorize { get; set; }

        public async Task<(bool Success, string Message)> AuthorizeAccountAsync(CancellationToken cancellationToken = default)
        {
            AuthorizeCalls++;
            if (HangOnAuthorize)
                await Task.Delay(Timeout.Infinite, cancellationToken);

            if (tokens is not null)
            {
                Directory.CreateDirectory(tokens);
                File.WriteAllText(Path.Combine(tokens, "token"), "{}");
            }

            return (true, "autorizado");
        }
    }

    private sealed class IdleDesktop : IDesktopInteraction
    {
        public Task<IReadOnlyList<string>> PickFoldersAsync() => Task.FromResult<IReadOnlyList<string>>([]);

        public Task<IReadOnlyList<string>> PickFilesAsync() => Task.FromResult<IReadOnlyList<string>>([]);

        public Task<string?> PickJsonAsync() => Task.FromResult<string?>(null);

        public Task<string?> PickProgramAsync() => Task.FromResult<string?>(null);

        public void OpenFolder(string path)
        {
        }

        public Task<string?> PickFolderAsync(string title) => Task.FromResult<string?>(null);

        public void CloseMainWindow()
        {
        }

        public int Choice { get; init; }

        public List<string> Questions { get; } = [];

        public Task<int> ChooseAsync(string title, string message, IReadOnlyList<string> buttons)
        {
            Questions.Add(message);
            return Task.FromResult(Choice);
        }
    }

    private sealed class FakeFolders(UploadFolderCheck check) : IDriveUploadFolderService
    {
        public List<string> Checked { get; } = [];

        public List<string> Created { get; } = [];

        public Task<UploadFolderCheck> CheckUploadFolderAsync(string folderName, CancellationToken cancellationToken = default)
        {
            Checked.Add(folderName);
            return Task.FromResult(check);
        }

        public Task<string> CreateUploadFolderAsync(string folderName, CancellationToken cancellationToken = default)
        {
            Created.Add(folderName);
            return Task.FromResult("nova-" + folderName);
        }
    }

    private async Task<(CloudConfigViewModel ViewModel, MemoryConfiguration Store, UiActivity Activity)> ServiceAccountFormAsync(
        IdleDesktop desktop, IDriveUploadFolderService folders, string folderName)
    {
        var store = new MemoryConfiguration();
        var activity = new UiActivity();
        var viewModel = new CloudConfigViewModel(
            new ConfigSectionStore(store, store), desktop, new PortablePaths(_root), new RecordingCloud(store), activity, folders);
        await viewModel.LoadAsync();
        viewModel.SelectedAuthType = FieldOptions.AuthTypes.Single(option => option.Value == AuthType.ServiceAccount);
        viewModel.UseManualKey = true;
        viewModel.ClientEmail = "backup@projeto.iam.gserviceaccount.com";
        viewModel.PrivateKey = "-----BEGIN PRIVATE KEY-----\nabc\n-----END PRIVATE KEY-----\n";
        viewModel.TargetFolderId = "pasta123";
        viewModel.UploadFolderName = folderName;
        return (viewModel, store, activity);
    }

    [Fact]
    public async Task Upload_folder_name_is_required()
    {
        var folders = new FakeFolders(new UploadFolderCheck(false, null, null, 0, false));
        var (viewModel, store, activity) = await ServiceAccountFormAsync(new IdleDesktop(), folders, "   ");

        await viewModel.SaveCommand.ExecuteAsync(null);

        Assert.True(activity.IsError);
        Assert.Contains("Configuração de envio", activity.Message, StringComparison.Ordinal);
        Assert.Equal(0, store.Saves);
        Assert.False(viewModel.IsReady);
    }

    [Fact]
    public async Task New_upload_folder_is_created_and_linked()
    {
        var folders = new FakeFolders(new UploadFolderCheck(false, null, null, 0, false));
        var desktop = new IdleDesktop();
        var (viewModel, store, activity) = await ServiceAccountFormAsync(desktop, folders, "Backups Empresa");
        viewModel.SubfolderPerType = true;

        await viewModel.SaveCommand.ExecuteAsync(null);

        Assert.False(activity.IsError, activity.Message);
        Assert.Empty(desktop.Questions);
        Assert.Equal(["Backups Empresa"], folders.Created);
        Assert.Equal("nova-Backups Empresa", store.Config.GoogleDrive.Upload.FolderId);
        Assert.True(store.Config.GoogleDrive.Upload.SubfolderPerType);
        Assert.True(viewModel.UploadFolderLinked);
        Assert.False(viewModel.HasUnsavedChanges);
    }

    [Fact]
    public async Task Same_name_asks_and_uses_the_existing_folder_when_confirmed()
    {
        var folders = new FakeFolders(new UploadFolderCheck(true, "existente", DateTimeOffset.Now.AddDays(-3), 1, false));
        var desktop = new IdleDesktop { Choice = 0 };
        var (viewModel, store, activity) = await ServiceAccountFormAsync(desktop, folders, "Backups");

        await viewModel.SaveCommand.ExecuteAsync(null);

        Assert.False(activity.IsError, activity.Message);
        var question = Assert.Single(desktop.Questions);
        Assert.Contains("\"Backups\"", question, StringComparison.Ordinal);
        Assert.Empty(folders.Created);
        Assert.Equal("existente", store.Config.GoogleDrive.Upload.FolderId);
    }

    [Fact]
    public async Task Same_name_refused_keeps_the_previous_configuration()
    {
        var folders = new FakeFolders(new UploadFolderCheck(true, "existente", null, 2, true));
        var desktop = new IdleDesktop { Choice = 1 };
        var (viewModel, store, activity) = await ServiceAccountFormAsync(desktop, folders, "Backups");

        await viewModel.SaveCommand.ExecuteAsync(null);

        Assert.True(activity.IsError);
        Assert.Contains("outro nome", activity.Message, StringComparison.Ordinal);
        Assert.Empty(folders.Created);
        Assert.Equal(string.Empty, store.Config.GoogleDrive.Upload.FolderName);
        Assert.Equal(string.Empty, store.Config.GoogleDrive.Upload.FolderId);
        Assert.True(viewModel.HasUnsavedChanges);
    }

    [Fact]
    public async Task Renaming_the_upload_folder_checks_the_drive_again()
    {
        var folders = new FakeFolders(new UploadFolderCheck(false, null, null, 0, false));
        var (viewModel, store, _) = await ServiceAccountFormAsync(new IdleDesktop(), folders, "Primeira");
        await viewModel.SaveCommand.ExecuteAsync(null);
        viewModel.SubfolderPerMonth = true;
        await viewModel.SaveCommand.ExecuteAsync(null);

        viewModel.UploadFolderName = "Segunda";
        await viewModel.SaveCommand.ExecuteAsync(null);

        Assert.Equal(["Primeira", "Segunda"], folders.Checked);
        Assert.Equal("nova-Segunda", store.Config.GoogleDrive.Upload.FolderId);
    }
}
