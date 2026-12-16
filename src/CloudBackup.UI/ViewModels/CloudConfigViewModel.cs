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
public partial class CloudConfigViewModel : ObservableObject, IUnsavedChanges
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

    /// <summary>Projeto Google Cloud da conta de serviço preenchida à mão.</summary>
    [ObservableProperty]
    private string _projectId = string.Empty;

    /// <summary>E-mail da conta de serviço preenchida à mão.</summary>
    [ObservableProperty]
    private string _clientEmail = string.Empty;

    /// <summary>Identificador da chave preenchida à mão.</summary>
    [ObservableProperty]
    private string _privateKeyId = string.Empty;

    /// <summary>Chave privada colada na tela.</summary>
    [ObservableProperty]
    private string _privateKey = string.Empty;

    /// <summary>Client ID do OAuth colado na tela.</summary>
    [ObservableProperty]
    private string _oAuthClientId = string.Empty;

    /// <summary>Client secret do OAuth colado na tela.</summary>
    [ObservableProperty]
    private string _oAuthClientSecret = string.Empty;

    /// <summary>Mostra os campos do OAuth digitado.</summary>
    public bool ShowManualOAuthFields => IsOAuthSelected && UseManualKey;

    private string _saved = string.Empty;

    /// <inheritdoc />
    public string SectionName => "Google Drive";

    /// <inheritdoc />
    public bool HasUnsavedChanges => HasLoaded && _saved.Length > 0 && Snapshot() != _saved;

    /// <inheritdoc />
    public Task<bool> SaveChangesAsync() => PersistFormAsync();

    private string Snapshot() => string.Join("\u001f", SelectedAuthType.Value, CredentialsFilePath, TargetFolderId, UseManualKey, ClientEmail, PrivateKey, ProjectId, PrivateKeyId, OAuthClientId, OAuthClientSecret);

    /// <summary>Usa os campos da tela em vez de um arquivo JSON baixado.</summary>
    [ObservableProperty]
    private bool _useManualKey;

    /// <summary>Já existe um token OAuth salvo em tokens/.</summary>
    [ObservableProperty]
    private bool _hasOAuthToken;

    /// <summary>O botão de autorizar só aparece no OAuth.</summary>
    public bool IsOAuthSelected => SelectedAuthType.Value == AuthType.OAuthDesktop;

    /// <summary>Os campos da conta de serviço só aparecem nesse modo.</summary>
    public bool IsServiceAccountSelected => SelectedAuthType.Value == AuthType.ServiceAccount;

    /// <summary>Mostra o seletor de arquivo quando a chave não é digitada.</summary>
    public bool ShowCredentialFilePicker => !UseManualKey;

    /// <summary>Mostra os campos da chave digitada.</summary>
    public bool ShowManualKeyFields => IsServiceAccountSelected && UseManualKey;

    /// <summary>Rótulo do arquivo de credencial conforme o modo.</summary>
    public string CredentialFileLabel => IsOAuthSelected
        ? "Arquivo client_secret (.json) baixado do Google Cloud"
        : "Arquivo da chave da conta de serviço (.json)";

    /// <summary>Texto curto do modo escolhido.</summary>
    public string AuthHelp => IsOAuthSelected
        ? "Use com uma conta Gmail comum. Escolha o client_secret.json de um aplicativo desktop e clique em Autorizar no navegador uma vez. Depois disso o backup roda sozinho, inclusive pelo agendamento."
        : "Use com Google Workspace. O backup sobe sem abrir o navegador. Compartilhe a pasta de destino com o e-mail da conta de serviço como Editor. Contas de serviço não têm espaço próprio no Gmail comum: nesse caso, use Minha conta Google.";

    /// <summary>Resumo do estado da conta para o topo da aba.</summary>
    public string AccountStatus
    {
        get
        {
            if (string.IsNullOrWhiteSpace(CredentialsFilePath) && !UseManualKey)
                return "Falta escolher a credencial.";
            if (string.IsNullOrWhiteSpace(TargetFolderId))
                return "Falta informar a pasta do Drive.";
            if (IsOAuthSelected && !HasOAuthToken)
                return "Falta autorizar no navegador.";
            if (HasConnectionResult)
                return ConnectionSucceeded ? "Conectado. " + ConnectionDetail : "Falhou: " + ConnectionDetail;
            return "Configurado. Clique em Testar conexão para conferir.";
        }
    }

    /// <summary>A conta parece pronta para enviar.</summary>
    public bool IsReady =>
        (!string.IsNullOrWhiteSpace(CredentialsFilePath) || UseManualKey)
        && !string.IsNullOrWhiteSpace(TargetFolderId)
        && (!IsOAuthSelected || HasOAuthToken)
        && !(HasConnectionResult && !ConnectionSucceeded);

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
        var account = ServiceAccountDocument.TryRead(_paths.ServiceAccountFilePath);
        if (account is not null)
        {
            ProjectId = account.ProjectId;
            ClientEmail = account.ClientEmail;
            PrivateKeyId = account.PrivateKeyId;
            PrivateKey = account.PrivateKey;
        }

        var oauth = OAuthClientDocument.TryRead(ResolveExisting(config.GoogleDrive.CredentialsFilePath ?? string.Empty))
            ?? OAuthClientDocument.TryRead(ManualOAuthFilePath);
        if (oauth is not null)
        {
            OAuthClientId = oauth.ClientId;
            OAuthClientSecret = oauth.ClientSecret;
        }

        UseManualKey = config.GoogleDrive.AuthType == AuthType.ServiceAccount
            ? IsSameFile(config.GoogleDrive.CredentialsFilePath, _paths.ServiceAccountFilePath)
            : IsSameFile(config.GoogleDrive.CredentialsFilePath, ManualOAuthFilePath);
        HasLoaded = true;
        HasConnectionResult = false;
        RefreshTokenState();
        RefreshCommands();
        _saved = Snapshot();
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
        if (UseManualKey && IsServiceAccountSelected && !TryWriteManualKey())
            return false;

        if (UseManualKey && IsOAuthSelected && !TryWriteManualOAuth())
            return false;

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
            _saved = Snapshot();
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
            ConnectionSucceeded = result.Success;
            ConnectionDetail = result.Message;
            HasConnectionResult = true;
            RefreshTokenState();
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

    partial void OnHasConnectionResultChanged(bool value)
    {
        OnPropertyChanged(nameof(ConnectionFailed));
        NotifyStatus();
    }

    partial void OnConnectionSucceededChanged(bool value)
    {
        OnPropertyChanged(nameof(ConnectionFailed));
        NotifyStatus();
    }

    partial void OnConnectionDetailChanged(string value) => NotifyStatus();

    partial void OnHasOAuthTokenChanged(bool value) => NotifyStatus();

    partial void OnUseManualKeyChanged(bool value)
    {
        OnPropertyChanged(nameof(ShowCredentialFilePicker));
        OnPropertyChanged(nameof(ShowManualKeyFields));
        OnPropertyChanged(nameof(ShowManualOAuthFields));
        NotifyStatus();
    }

    partial void OnSelectedAuthTypeChanged(EnumOption<AuthType> value)
    {
        OnPropertyChanged(nameof(IsOAuthSelected));
        OnPropertyChanged(nameof(IsServiceAccountSelected));
        OnPropertyChanged(nameof(ShowCredentialFilePicker));
        OnPropertyChanged(nameof(ShowManualKeyFields));
        OnPropertyChanged(nameof(CredentialFileLabel));
        OnPropertyChanged(nameof(ShowManualOAuthFields));
        OnPropertyChanged(nameof(AuthHelp));
        NotifyStatus();
        AuthorizeCommand.NotifyCanExecuteChanged();
    }

    partial void OnTargetFolderIdChanged(string value)
    {
        NotifyStatus();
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
        NotifyStatus();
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

    /// <summary>Relê a pasta tokens/ para saber se o OAuth já foi autorizado.</summary>
    public void RefreshTokenState()
    {
        try
        {
            HasOAuthToken = Directory.Exists(_paths.TokensDirectory)
                && Directory.EnumerateFiles(_paths.TokensDirectory).Any();
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            HasOAuthToken = false;
        }
    }

    private bool TryWriteManualKey()
    {
        var existing = ServiceAccountDocument.TryRead(_paths.ServiceAccountFilePath);
        var key = string.IsNullOrWhiteSpace(PrivateKey) ? existing?.PrivateKey ?? string.Empty : PrivateKey;
        if (string.IsNullOrWhiteSpace(ClientEmail) || string.IsNullOrWhiteSpace(key))
        {
            _activity.Error("Preencha pelo menos o e-mail da conta de serviço e a chave privada.");
            return false;
        }

        if (string.IsNullOrWhiteSpace(ProjectId))
            ProjectId = ProjectFromEmail(ClientEmail);

        try
        {
            ServiceAccountDocument.Write(_paths.ServiceAccountFilePath, new ServiceAccountDocument.Fields
            {
                ProjectId = ProjectId,
                ClientEmail = ClientEmail,
                PrivateKeyId = PrivateKeyId,
                PrivateKey = key
            });
        }
        catch (Exception exception) when (exception is BackupExecutionException or IOException or UnauthorizedAccessException or ArgumentException or InvalidOperationException)
        {
            _activity.Error("Não foi possível gravar credentials/chaves.json: " + exception.Message);
            return false;
        }

        CredentialsFilePath = PortableCredentialImport.ToConfiguredPath(_paths.RootDirectory, _paths.ServiceAccountFilePath);
        return true;
    }

    /// <summary>Extrai o projeto de nome@PROJETO.iam.gserviceaccount.com.</summary>
    public static string ProjectFromEmail(string email)
    {
        const string suffix = ".iam.gserviceaccount.com";
        var trimmed = email?.Trim() ?? string.Empty;
        var at = trimmed.IndexOf('@', StringComparison.Ordinal);
        if (at < 0 || !trimmed.EndsWith(suffix, StringComparison.OrdinalIgnoreCase))
            return string.Empty;

        return trimmed[(at + 1)..^suffix.Length];
    }

    private string ManualOAuthFilePath => Path.Combine(_paths.CredentialsDirectory, "client_secret.json");

    private bool TryWriteManualOAuth()
    {
        try
        {
            OAuthClientDocument.Write(ManualOAuthFilePath, new OAuthClientDocument.Fields(OAuthClientId, OAuthClientSecret, string.Empty));
        }
        catch (Exception exception) when (exception is BackupExecutionException or IOException or UnauthorizedAccessException)
        {
            _activity.Error("Não foi possível gravar credentials/client_secret.json: " + exception.Message);
            return false;
        }

        CredentialsFilePath = PortableCredentialImport.ToConfiguredPath(_paths.RootDirectory, ManualOAuthFilePath);
        return true;
    }

    private bool IsSameFile(string? configured, string expected)
    {
        if (string.IsNullOrWhiteSpace(configured))
            return false;

        var absolute = Path.IsPathRooted(configured)
            ? configured
            : Path.Combine(_paths.RootDirectory, configured.Replace('/', Path.DirectorySeparatorChar));
        return string.Equals(
            Path.GetFullPath(absolute),
            Path.GetFullPath(expected),
            OperatingSystem.IsWindows() ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal);
    }

    private void NotifyStatus()
    {
        OnPropertyChanged(nameof(AccountStatus));
        OnPropertyChanged(nameof(IsReady));
        StatusChanged?.Invoke(this, EventArgs.Empty);
    }

    /// <summary>Avisa a tela inicial que o estado da conta mudou.</summary>
    public event EventHandler? StatusChanged;

    private void OnActivityChanged(object? sender, PropertyChangedEventArgs args)
    {
        if (args.PropertyName != nameof(UiActivity.IsRunning))
            return;

        RefreshCommands();
    }
}
