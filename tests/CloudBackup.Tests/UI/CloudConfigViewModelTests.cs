using CloudBackup.Application.Dtos;
using CloudBackup.Application.UseCases;
using CloudBackup.Domain.Abstractions;
using CloudBackup.Domain.Configuration;
using CloudBackup.Domain.Enums;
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

    private sealed class RecordingCloud(MemoryConfiguration store) : ICloudStorageService
    {
        public int TestCalls { get; private set; }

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

            return Task.FromResult((true, "pessoa@gmail.com", string.Empty));
        }

        public Task<(bool Success, string Message)> AuthorizeAccountAsync(CancellationToken cancellationToken = default)
        {
            AuthorizeCalls++;
            return Task.FromResult((true, "autorizado"));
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
