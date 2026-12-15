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
        viewModel.TargetFolderId = "https://drive.google.com/drive/u/0/folders/1_IVVHbzuviEXnDmOIPyhWe5Q_Ma1zT6";

        await viewModel.TestConnectionCommand.ExecuteAsync(null);

        Assert.Equal(AuthType.OAuthDesktop, store.Config.GoogleDrive.AuthType);
        Assert.Equal("credentials/client_secret.json", store.Config.GoogleDrive.CredentialsFilePath);
        Assert.Equal("1_IVVHbzuviEXnDmOIPyhWe5Q_Ma1zT6", store.Config.GoogleDrive.TargetFolderId);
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
    }
}
