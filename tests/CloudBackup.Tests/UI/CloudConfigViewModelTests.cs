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

        public Task<LoadConfigurationResult> ExecuteAsync(CancellationToken cancellationToken = default)
            => Task.FromResult(LoadConfigurationResult.Ok(Config, "config.json"));

        public Task<SaveConfigurationResult> ExecuteAsync(AppConfigDto config, CancellationToken cancellationToken = default)
        {
            Config.GoogleDrive.AuthType = config.GoogleDrive.AuthType;
            Config.GoogleDrive.CredentialsFilePath = config.GoogleDrive.CredentialsFilePath;
            Config.GoogleDrive.TargetFolderId = config.GoogleDrive.TargetFolderId;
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

        public Task<int> ChooseAsync(string title, string message, IReadOnlyList<string> buttons) => Task.FromResult(0);
    }
}
