using System.ComponentModel;
using CloudBackup.Domain.Abstractions;
using CloudBackup.Domain.Configuration;
using CloudBackup.Domain.Enums;
using CloudBackup.Domain.Exceptions;
using CloudBackup.Infrastructure.GoogleDrive;
using CloudBackup.Infrastructure.Portability;
using CloudBackup.UI.Services;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace CloudBackup.UI.ViewModels;

/// <summary>
/// Conta, arquivo de credenciais e pasta de destino no Google Drive.
/// </summary>
public partial class CloudConfigViewModel : ObservableObject
{
    private readonly ConfigSectionStore _store;
    private readonly IDesktopInteraction _desktop;
    private readonly PortablePaths _paths;
    private readonly ICloudStorageService _cloud;
    private readonly UiActivity _activity;
    private bool _applyingFolder;

    /// <summary>Cria o módulo do Google Drive.</summary>
    public CloudConfigViewModel(
        ConfigSectionStore store,
        IDesktopInteraction desktop,
        PortablePaths paths,
        ICloudStorageService cloud,
        UiActivity activity)
    {
        _store = store;
        _desktop = desktop;
        _paths = paths;
        _cloud = cloud;
        _activity = activity;
        _activity.PropertyChanged += OnActivityChanged;
    }

    /// <summary>Opções de autenticação.</summary>
    public IReadOnlyList<EnumOption<AuthType>> AuthTypes => FieldOptions.AuthTypes;

    /// <summary>Autenticação selecionada.</summary>
    [ObservableProperty]
    private EnumOption<AuthType> _selectedAuthType = FieldOptions.AuthTypes[0];

    /// <summary>Caminho gravado no config.json, relativo quando a cópia fica na pasta portátil.</summary>
    [ObservableProperty]
    private string _credentialsFilePath = string.Empty;

    /// <summary>ID da pasta de destino.</summary>
    [ObservableProperty]
    private string _targetFolderId = string.Empty;

    /// <summary>Copia o JSON escolhido para credentials/.</summary>
    [ObservableProperty]
    private bool _copyCredentialIntoPortableFolder = true;

    /// <summary>Verdadeiro depois da leitura.</summary>
    [ObservableProperty]
    private bool _hasLoaded;

    /// <summary>Há um resultado de teste para mostrar.</summary>
    [ObservableProperty]
    private bool _hasConnectionResult;

    /// <summary>O último teste conectou.</summary>
    [ObservableProperty]
    private bool _connectionSucceeded;

    /// <summary>O último teste falhou.</summary>
    public bool ConnectionFailed => HasConnectionResult && !ConnectionSucceeded;

    /// <summary>E-mail da conta ou o detalhe do erro.</summary>
    [ObservableProperty]
    private string _connectionDetail = string.Empty;

    /// <summary>O botão de autorizar só aparece no OAuth.</summary>
    public bool IsOAuthSelected => SelectedAuthType.Value == AuthType.OAuthDesktop;

    /// <summary>Texto curto do modo escolhido.</summary>
    public string AuthHelp => IsOAuthSelected
        ? "Use o client_secret.json de um aplicativo desktop. Autorize uma vez nesta janela. O token fica em tokens/, ao lado do executável. O --run só funciona depois dessa autorização."
        : "Use a chave JSON de uma conta de serviço. O backup sobe sem abrir o navegador, inclusive no --run. Compartilhe a pasta de destino com o e-mail da conta de serviço.";

    /// <summary>Lê a seção do Google Drive.</summary>
    public async Task LoadAsync()
    {
        var (config, error) = await _store.LoadAsync();
        if (config is null)
        {
            HasLoaded = false;
            RefreshCommands();
            _activity.Error(error ?? "Não foi possível carregar o Google Drive.");
            return;
        }

        SelectedAuthType = FieldOptions.ForAuth(config.GoogleDrive.AuthType);
        CredentialsFilePath = config.GoogleDrive.CredentialsFilePath;
        _applyingFolder = true;
        TargetFolderId = config.GoogleDrive.TargetFolderId;
        _applyingFolder = false;
        HasLoaded = true;
        HasConnectionResult = false;
        RefreshCommands();
    }

    /// <summary>Escolhe o JSON e, se marcado, copia para a pasta portátil.</summary>
    [RelayCommand(CanExecute = nameof(CanEdit))]
    private async Task PickCredentialsAsync()
    {
        try
        {
            var selected = await _desktop.PickJsonAsync();
            if (string.IsNullOrWhiteSpace(selected))
                return;

            CredentialsFilePath = NormalizeCredential(selected);
            _activity.Info(CopyCredentialIntoPortableFolder
                ? "Credencial pronta em credentials/. Salve para gravar o caminho."
                : "Caminho da credencial atualizado. Salve para gravar config.json.");
        }
        catch (Exception exception) when (exception is BackupExecutionException or IOException or UnauthorizedAccessException)
        {
            _activity.Error(exception.Message);
        }
    }

    /// <summary>Grava autenticação, credencial e pasta.</summary>
    [RelayCommand(CanExecute = nameof(CanEdit))]
    private async Task SaveAsync()
    {
        try
        {
            _activity.IsRunning = true;
            _activity.Info("Salvando o Google Drive em config.json...");
            if (await PersistFormAsync())
                _activity.Success("Configuração do Google Drive gravada.");
        }
        finally
        {
            _activity.IsRunning = false;
        }
    }

    /// <summary>Grava o formulário e abre o navegador no OAuth, ou confere a conta de serviço.</summary>
    [RelayCommand(CanExecute = nameof(CanEdit))]
    private async Task AuthorizeAsync()
    {
        await RunSavedCloudAsync(
            "Salvando e autorizando a conta Google...",
            async () =>
            {
                var result = await _cloud.AuthorizeAccountAsync();
                return (result.Success, result.Message);
            });
    }

    /// <summary>Grava o formulário e testa a credencial e a pasta.</summary>
    [RelayCommand(CanExecute = nameof(CanEdit))]
    private async Task TestConnectionAsync()
    {
        await RunSavedCloudAsync(
            "Salvando e testando a conexão com o Google Drive...",
            async () =>
            {
                var result = await _cloud.TestConnectionAsync();
                var message = result.IsValid
                    ? "Conectado como " + result.AccountEmail + "."
                    : string.IsNullOrWhiteSpace(result.ErrorMessage)
                        ? "A conexão com o Google Drive falhou."
                        : result.ErrorMessage;
                return (result.IsValid, message);
            });
    }

    /// <summary>
    /// Grava o que está na tela antes de falar com o Google.
    /// Testar e autorizar usam o config.json, então o formulário precisa estar no disco.
    /// </summary>
    private async Task<bool> PersistFormAsync()
    {
        if (string.IsNullOrWhiteSpace(CredentialsFilePath))
        {
            _activity.Error("Escolha o arquivo JSON da credencial antes de continuar.");
            return false;
        }

        try
        {
            var prepared = NormalizeCredential(CredentialsFilePath);
            var absolute = ResolveExisting(prepared);
            if (!File.Exists(absolute))
            {
                _activity.Error("Não encontrei o arquivo de credenciais: " + prepared.Trim());
                return false;
            }

            CredentialsFilePath = prepared;
            var (config, error) = await _store.LoadAsync();
            if (config is null)
            {
                _activity.Error(error ?? "Não foi possível reler config.json.");
                return false;
            }

            config.GoogleDrive.AuthType = SelectedAuthType.Value;
            config.GoogleDrive.CredentialsFilePath = CredentialsFilePath.Trim();
            config.GoogleDrive.TargetFolderId = GoogleDriveFolderReference.ExtractFolderId(TargetFolderId);
            TargetFolderId = config.GoogleDrive.TargetFolderId;
            var saved = await _store.SaveAsync(config);
            if (!saved.Success)
            {
                _activity.Error(string.IsNullOrWhiteSpace(saved.Message) ? "Não foi possível gravar config.json." : saved.Message);
                return false;
            }

            HasLoaded = true;
            return true;
        }
        catch (Exception exception) when (exception is BackupExecutionException or IOException or UnauthorizedAccessException)
        {
            _activity.Error(exception.Message);
            return false;
        }
    }

    private async Task RunSavedCloudAsync(string start, Func<Task<(bool Success, string Message)>> action)
    {
        try
        {
            _activity.IsRunning = true;
            _activity.Info(start);
            HasConnectionResult = false;
            if (!await PersistFormAsync())
                return;

            var result = await action();
            if (result.Success)
                _activity.Success(result.Message);
            else
                _activity.Error(result.Message);
        }
        catch (OperationCanceledException)
        {
            _activity.Error("Operação do Google Drive cancelada.");
        }
        catch (Exception exception)
        {
            _activity.Error(exception.Message);
        }
        finally
        {
            _activity.IsRunning = false;
        }
    }

    partial void OnHasConnectionResultChanged(bool value) => OnPropertyChanged(nameof(ConnectionFailed));

    partial void OnConnectionSucceededChanged(bool value) => OnPropertyChanged(nameof(ConnectionFailed));

    partial void OnSelectedAuthTypeChanged(EnumOption<AuthType> value)
    {
        OnPropertyChanged(nameof(IsOAuthSelected));
        OnPropertyChanged(nameof(AuthHelp));
        AuthorizeCommand.NotifyCanExecuteChanged();
    }

    partial void OnTargetFolderIdChanged(string value)
    {
        if (_applyingFolder)
            return;

        var extracted = GoogleDriveFolderReference.ExtractFolderId(value);
        if (string.Equals(extracted, value, StringComparison.Ordinal))
            return;

        _applyingFolder = true;
        TargetFolderId = extracted;
        _applyingFolder = false;
    }

    private bool CanEdit() => HasLoaded && _activity.IsIdle;

    private void RefreshCommands()
    {
        SaveCommand.NotifyCanExecuteChanged();
        PickCredentialsCommand.NotifyCanExecuteChanged();
        AuthorizeCommand.NotifyCanExecuteChanged();
        TestConnectionCommand.NotifyCanExecuteChanged();
    }

    partial void OnCredentialsFilePathChanged(string value)
    {
        AuthorizeCommand.NotifyCanExecuteChanged();
        TestConnectionCommand.NotifyCanExecuteChanged();
    }

    private string NormalizeCredential(string configured)
    {
        var source = ResolveExisting(configured);
        if (CopyCredentialIntoPortableFolder && File.Exists(source))
            return PortableCredentialImport.CopyIntoPortableFolder(_paths.RootDirectory, source);

        if (File.Exists(source))
            return PortableCredentialImport.ToConfiguredPath(_paths.RootDirectory, source);

        return configured.Trim().Replace('\\', '/');
    }

    private string ResolveExisting(string configured)
    {
        if (!File.Exists(configured) && !Path.IsPathRooted(configured))
        {
            var combined = Path.Combine(_paths.RootDirectory, configured.Replace('/', Path.DirectorySeparatorChar));
            if (File.Exists(combined))
                return combined;
        }

        return configured;
    }

    private void OnActivityChanged(object? sender, PropertyChangedEventArgs args)
    {
        if (args.PropertyName != nameof(UiActivity.IsRunning))
            return;

        RefreshCommands();
    }
}
