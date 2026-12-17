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
    private readonly IDriveUploadFolderService? _folders;
    private readonly OAuthBrowserChoice? _browser;
    private readonly Func<ChromeState> _detectChrome;
    private bool _applyingFolder;
    private UploadSettings _confirmedUpload = new();

    /// <summary>Cria o módulo do Google Drive.</summary>
    public CloudConfigViewModel(
        ConfigSectionStore store,
        IDesktopInteraction desktop,
        PortablePaths paths,
        ICloudStorageService cloud,
        UiActivity activity,
        IDriveUploadFolderService? folders = null,
        OAuthBrowserChoice? browser = null,
        Func<ChromeState>? detectChrome = null)
    {
        _folders = folders;
        _browser = browser;
        _detectChrome = detectChrome ?? ChromeProfiles.Detect;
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

    private string Snapshot() => string.Join("\u001f", SelectedAuthType.Value, CredentialsFilePath, TargetFolderId, UseManualKey, ClientEmail, PrivateKey, ProjectId, PrivateKeyId, OAuthClientId, OAuthClientSecret,
        UploadFolderName.Trim(), SubfolderPerComputer, SubfolderPerType, SubfolderPerJob, SubfolderPerMonth);

    /// <summary>Nome da pasta que o CloudBackup cria dentro da pasta de destino. Obrigatório.</summary>
    [ObservableProperty]
    private string _uploadFolderName = string.Empty;

    /// <summary>Subpasta com o nome deste computador.</summary>
    [ObservableProperty]
    private bool _subfolderPerComputer;

    /// <summary>Subpastas Arquivos e Bancos de dados.</summary>
    [ObservableProperty]
    private bool _subfolderPerType;

    /// <summary>Uma subpasta para cada backup.</summary>
    [ObservableProperty]
    private bool _subfolderPerJob;

    /// <summary>Uma subpasta por mês.</summary>
    [ObservableProperty]
    private bool _subfolderPerMonth;

    /// <summary>Situação da pasta de envio no Drive.</summary>
    [ObservableProperty]
    private string _uploadFolderStatus = string.Empty;

    /// <summary>A pasta de envio já foi criada ou confirmada no Drive.</summary>
    [ObservableProperty]
    private bool _uploadFolderLinked;

    /// <summary>Nome deste computador, usado na subpasta por computador.</summary>
    public string ComputerName { get; } = GoogleDriveStorageService.ComputerName;

    /// <summary>Texto do checkbox por computador.</summary>
    public string ComputerOptionText => "Uma pasta com o nome deste computador (" + ComputerName + "). Útil quando vários computadores enviam para o mesmo Drive.";

    /// <summary>Problema no nome digitado, ou vazio.</summary>
    public string UploadFolderError => HasLoaded ? UploadFolderLayout.ValidateFolderName(UploadFolderName) ?? string.Empty : string.Empty;

    /// <summary>Há problema no nome.</summary>
    public bool HasUploadFolderError => UploadFolderError.Length > 0;

    /// <summary>Exemplo de onde um arquivo vai ficar.</summary>
    public string UploadPreview => "Pasta do Drive / " + UploadFolderLayout.Preview(CurrentUpload(), ComputerName, DateTimeOffset.Now);

    private UploadSettings CurrentUpload() => new()
    {
        FolderName = UploadFolderName.Trim(),
        FolderId = SameFolderName(UploadFolderName, _confirmedUpload.FolderName) ? _confirmedUpload.FolderId : string.Empty,
        SubfolderPerComputer = SubfolderPerComputer,
        SubfolderPerType = SubfolderPerType,
        SubfolderPerJob = SubfolderPerJob,
        SubfolderPerMonth = SubfolderPerMonth
    };

    private static bool SameFolderName(string? left, string? right) =>
        string.Equals(left?.Trim() ?? string.Empty, right?.Trim() ?? string.Empty, StringComparison.Ordinal);

    private static UploadSettings Copy(UploadSettings? source) => new()
    {
        FolderName = source?.FolderName ?? string.Empty,
        FolderId = source?.FolderId ?? string.Empty,
        SubfolderPerComputer = source?.SubfolderPerComputer ?? false,
        SubfolderPerType = source?.SubfolderPerType ?? false,
        SubfolderPerJob = source?.SubfolderPerJob ?? false,
        SubfolderPerMonth = source?.SubfolderPerMonth ?? false
    };

    private static UploadSettings FromDto(CloudBackup.Application.Dtos.UploadSettingsDto? dto) => new()
    {
        FolderName = dto?.FolderName?.Trim() ?? string.Empty,
        FolderId = dto?.FolderId?.Trim() ?? string.Empty,
        SubfolderPerComputer = dto?.SubfolderPerComputer ?? false,
        SubfolderPerType = dto?.SubfolderPerType ?? false,
        SubfolderPerJob = dto?.SubfolderPerJob ?? false,
        SubfolderPerMonth = dto?.SubfolderPerMonth ?? false
    };

    private static CloudBackup.Application.Dtos.UploadSettingsDto ToDto(UploadSettings settings) => new()
    {
        FolderName = settings.FolderName,
        FolderId = settings.FolderId,
        SubfolderPerComputer = settings.SubfolderPerComputer,
        SubfolderPerType = settings.SubfolderPerType,
        SubfolderPerJob = settings.SubfolderPerJob,
        SubfolderPerMonth = settings.SubfolderPerMonth
    };

    partial void OnUploadFolderNameChanged(string value) => NotifyUpload();

    partial void OnSubfolderPerComputerChanged(bool value) => NotifyUpload();

    partial void OnSubfolderPerTypeChanged(bool value) => NotifyUpload();

    partial void OnSubfolderPerJobChanged(bool value) => NotifyUpload();

    partial void OnSubfolderPerMonthChanged(bool value) => NotifyUpload();

    private void NotifyUpload()
    {
        OnPropertyChanged(nameof(UploadPreview));
        OnPropertyChanged(nameof(UploadFolderError));
        OnPropertyChanged(nameof(HasUploadFolderError));
        RefreshUploadStatus();
        NotifyStatus();
    }

    private void RefreshUploadStatus()
    {
        var name = UploadFolderName.Trim();
        UploadFolderLinked = name.Length > 0 && SameFolderName(name, _confirmedUpload.FolderName) && _confirmedUpload.FolderId.Length > 0;
        if (name.Length == 0)
            UploadFolderStatus = "Obrigatório. Sem este nome nenhum backup é enviado.";
        else if (UploadFolderLinked)
            UploadFolderStatus = "Pasta \"" + name + "\" ligada no Drive.";
        else
            UploadFolderStatus = "Ao salvar, o CloudBackup confere se \"" + name + "\" já existe no Drive e cria a pasta.";
    }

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
            if (UploadFolderLayout.ValidateFolderName(UploadFolderName) is not null)
                return "Falta a configuração de envio (nome da pasta).";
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
        && UploadFolderLayout.ValidateFolderName(UploadFolderName) is null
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
        _savedCredentialsPath = config.GoogleDrive.CredentialsFilePath ?? string.Empty;
        ConnectedAccount = config.GoogleDrive.AccountEmail ?? string.Empty;
        _applyingFolder = true;
        TargetFolderId = config.GoogleDrive.TargetFolderId;
        _savedTargetFolderId = config.GoogleDrive.TargetFolderId;
        _applyingFolder = false;
        _confirmedUpload = FromDto(config.GoogleDrive.Upload);
        UploadFolderName = _confirmedUpload.FolderName;
        SubfolderPerComputer = _confirmedUpload.SubfolderPerComputer;
        SubfolderPerType = _confirmedUpload.SubfolderPerType;
        SubfolderPerJob = _confirmedUpload.SubfolderPerJob;
        SubfolderPerMonth = _confirmedUpload.SubfolderPerMonth;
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
        NotifyUpload();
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
            async cancellationToken =>
            {
                var result = await _cloud.AuthorizeAccountAsync(cancellationToken);
                if (!result.Success || !IsOAuthSelected)
                    return (result.Success, result.Message);

                // Logo depois de autorizar, confere a conta escolhida e a pasta: conta errada aparece já aqui.
                return await TestAndRememberAccountAsync(cancellationToken, "Conta autorizada. ");
            });
    }

    /// <summary>
    /// Decide onde abrir o login: no único Chrome aberto, ou pergunta qual perfil quando há mais de um.
    /// Falso quando o usuário cancela a escolha.
    /// </summary>
    private async Task<bool> ChooseBrowserAsync()
    {
        if (_browser is null)
            return true;

        var state = _detectChrome();
        var decision = ChromeProfiles.Decide(state);
        _browser.ChromePath = state.ExecutablePath;
        _browser.Profile = decision.Profile;
        if (decision.Kind != BrowserDecisionKind.Ask)
            return true;

        var buttons = decision.Candidates.Select(profile => profile.Label).ToList();
        buttons.Add("Navegador padrão");
        buttons.Add("Cancelar");
        var message = state.OpenDirectories.Count > 1
            ? "Há mais de um perfil do Chrome aberto. Em qual deles o login do Google deve abrir?"
            : "O Chrome tem mais de um perfil. Em qual deles o login do Google deve abrir?";
        var choice = await _desktop.ChooseAsync(
            "Abrir o login do Google em qual perfil?",
            message + " Depois, na página do Google, escolha a conta dona da pasta do Drive.",
            buttons);
        if (choice < 0 || choice == buttons.Count - 1)
            return false;

        _browser.Profile = choice < decision.Candidates.Count ? decision.Candidates[choice] : null;
        return true;
    }

    private string BrowserOpeningMessage() => _browser?.Profile is { } profile
        ? "Abrindo o login do Google no Chrome, perfil " + profile.Label + "."
        : "Abrindo o login do Google no navegador padrão.";

    /// <summary>Tempo máximo esperando o login no navegador ou o Google responder.</summary>
    public TimeSpan CloudTimeout { get; set; } = TimeSpan.FromMinutes(5);

    private async Task<(bool Success, string Message)> TestAndRememberAccountAsync(CancellationToken cancellationToken, string prefix = "")
    {
        var test = await _cloud.TestConnectionAsync(cancellationToken);
        if (!string.IsNullOrWhiteSpace(test.AccountEmail))
            await RememberAccountAsync(test.AccountEmail);

        var message = test.IsValid
            ? prefix + "Conectado como " + test.AccountEmail + "."
            : string.IsNullOrWhiteSpace(test.ErrorMessage)
                ? "A conexão com o Google Drive falhou."
                : test.ErrorMessage;
        return (test.IsValid, message);
    }

    private async Task RememberAccountAsync(string email)
    {
        ConnectedAccount = email.Trim();
        var (config, _) = await _store.LoadAsync();
        if (config is null || string.Equals(config.GoogleDrive.AccountEmail, ConnectedAccount, StringComparison.OrdinalIgnoreCase))
            return;

        config.GoogleDrive.AccountEmail = ConnectedAccount;
        await _store.SaveAsync(config);
    }

    /// <summary>Conta Google conectada (último teste), ou vazio.</summary>
    [ObservableProperty]
    private string _connectedAccount = string.Empty;

    /// <summary>Linha da conta conectada.</summary>
    public string ConnectedAccountText => ConnectedAccount.Length > 0
        ? "Conta Google conectada: " + ConnectedAccount
        : HasOAuthToken ? "Conta autorizada. Clique em Testar conexão para ver qual é." : "Nenhuma conta Google conectada neste computador.";

    partial void OnConnectedAccountChanged(string value) => OnPropertyChanged(nameof(ConnectedAccountText));

    private string _savedCredentialsPath = string.Empty;

    /// <summary>
    /// Desconecta a conta Google deste computador e abre o navegador para escolher outra.
    /// A pasta de envio é conferida de novo na conta nova.
    /// </summary>
    [RelayCommand(CanExecute = nameof(CanSwitchAccount))]
    private async Task SwitchAccountAsync()
    {
        var current = ConnectedAccount.Length > 0 ? "a conta " + ConnectedAccount : "a conta Google atual";
        var choice = await _desktop.ChooseAsync(
            "Trocar conta Google",
            "Isto desconecta " + current + " deste computador e abre o navegador para você escolher a outra conta.\n\n"
            + "Antes, confira em 3. Pasta do Drive o link ou ID de uma pasta da conta nova (ou compartilhada com ela). "
            + "A pasta dos backups é procurada ou criada de novo na conta nova. Seus backups e o agendamento continuam iguais.",
            ["Trocar de conta", "Cancelar"]);
        if (choice != 0)
            return;

        var signedOut = await _cloud.SignOutAsync();
        if (!signedOut.Success)
        {
            _activity.Error(signedOut.Message);
            return;
        }

        var (config, _) = await _store.LoadAsync();
        if (config is not null)
        {
            config.GoogleDrive.AccountEmail = string.Empty;
            config.GoogleDrive.Upload.FolderId = string.Empty;
            await _store.SaveAsync(config);
        }

        _confirmedUpload.FolderId = string.Empty;
        ConnectedAccount = string.Empty;
        HasConnectionResult = false;
        RefreshTokenState();
        RefreshUploadStatus();
        await AuthorizeAsync();
    }

    private bool CanSwitchAccount() => CanEdit() && IsOAuthSelected;

    /// <summary>Grava o formulário e testa a credencial e a pasta.</summary>
    [RelayCommand(CanExecute = nameof(CanEdit))]
    private async Task TestConnectionAsync()
    {
        await RunSavedCloudAsync(
            "Salvando e testando a conexão com o Google Drive...",
            async cancellationToken =>
            {
                return await TestAndRememberAccountAsync(cancellationToken);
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

        var folderProblem = UploadFolderLayout.ValidateFolderName(UploadFolderName);
        if (folderProblem is not null)
        {
            _activity.Error("Configuração de envio: " + folderProblem);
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

            var credentialChanged = IsOAuthSelected
                && _savedCredentialsPath.Length > 0
                && !string.Equals(_savedCredentialsPath.Trim(), CredentialsFilePath.Trim(), StringComparison.OrdinalIgnoreCase);
            config.GoogleDrive.AuthType = SelectedAuthType.Value;
            config.GoogleDrive.CredentialsFilePath = CredentialsFilePath.Trim();
            if (credentialChanged)
            {
                // A autorização gravada é do JSON anterior (outro projeto ou outra conta) e não serve mais.
                RefreshTokenState();
                if (HasOAuthToken)
                    await _cloud.SignOutAsync();
                config.GoogleDrive.AccountEmail = string.Empty;
                config.GoogleDrive.Upload.FolderId = string.Empty;
                _confirmedUpload.FolderId = string.Empty;
                ConnectedAccount = string.Empty;
            }
            config.GoogleDrive.TargetFolderId = GoogleDriveFolderReference.ExtractFolderId(TargetFolderId);
            TargetFolderId = config.GoogleDrive.TargetFolderId;
            var previousUpload = Copy(_confirmedUpload);
            if (!string.Equals(previousUpload.FolderName, string.Empty, StringComparison.Ordinal)
                && !SameFolderName(config.GoogleDrive.TargetFolderId, _savedTargetFolderId))
            {
                // Outra pasta de destino: a pasta de envio precisa ser conferida de novo lá.
                previousUpload.FolderId = string.Empty;
            }

            config.GoogleDrive.Upload = ToDto(CurrentUpload());
            if (credentialChanged || !SameFolderName(config.GoogleDrive.TargetFolderId, _savedTargetFolderId))
                config.GoogleDrive.Upload.FolderId = string.Empty;
            var saved = await _store.SaveAsync(config);
            if (!saved.Success)
            {
                _activity.Error(string.IsNullOrWhiteSpace(saved.Message) ? "Não foi possível gravar config.json." : saved.Message);
                return false;
            }

            _confirmedUpload = FromDto(config.GoogleDrive.Upload);
            _savedTargetFolderId = config.GoogleDrive.TargetFolderId;
            _savedCredentialsPath = config.GoogleDrive.CredentialsFilePath;
            HasLoaded = true;
            RefreshTokenState();
            if (credentialChanged)
                _activity.Info("Credencial trocada: a autorização anterior foi descartada. Clique em Autorizar no navegador e escolha a conta.");
            if (CanQueryDrive && !await EnsureUploadFolderAsync(previousUpload))
                return false;

            RefreshUploadStatus();
            _saved = Snapshot();
            return true;
        }
        catch (Exception exception) when (exception is BackupExecutionException or IOException or UnauthorizedAccessException)
        {
            _activity.Error(exception.Message);
            return false;
        }
    }

    private string _savedTargetFolderId = string.Empty;

    /// <summary>Dá para falar com o Drive sem abrir o navegador.</summary>
    private bool CanQueryDrive => _folders is not null && (IsServiceAccountSelected || HasOAuthToken);

    /// <summary>
    /// Confere a pasta de envio no Drive quando ela ainda não está ligada: se já existe uma pasta com o
    /// mesmo nome, pede confirmação para usá-la; senão, cria. Falso quando o usuário prefere outro nome.
    /// </summary>
    private async Task<bool> EnsureUploadFolderAsync(UploadSettings previousUpload)
    {
        if (_folders is null || _confirmedUpload.FolderId.Length > 0 || !_confirmedUpload.IsConfigured)
            return true;

        var name = _confirmedUpload.FolderName;
        try
        {
            var check = await _folders.CheckUploadFolderAsync(name);
            string folderId;
            string done;
            if (check.Exists && check.FolderId is not null)
            {
                var when = check.CreatedTime?.ToLocalTime().ToString("dd/MM/yyyy 'às' HH:mm", System.Globalization.CultureInfo.GetCultureInfo("pt-BR")) ?? "data desconhecida";
                var origin = check.CreatedByCloudBackup ? "criada pelo CloudBackup" : "criada fora do CloudBackup";
                var many = check.SameNameCount > 1
                    ? $" Há {check.SameNameCount} pastas com esse nome; será usada a mais antiga."
                    : string.Empty;
                var choice = await _desktop.ChooseAsync(
                    "Já existe uma pasta com esse nome",
                    $"Na pasta de destino do Drive já existe a pasta \"{name}\" ({origin}, em {when}).{many}\n\n"
                    + "Se usar a mesma pasta, os novos backups ficam junto com o que já está nela. Para separar, escolha outro nome.",
                    ["Usar a pasta existente", "Escolher outro nome"]);
                if (choice != 0)
                {
                    await RestoreUploadAsync(previousUpload);
                    UploadFolderStatus = "Escolha outro nome para a pasta de envio e salve de novo.";
                    _activity.Error("A pasta \"" + name + "\" já existe no Drive. Escolha outro nome e salve de novo.");
                    return false;
                }

                folderId = check.FolderId;
                done = "Usando a pasta existente \"" + name + "\" no Drive.";
            }
            else
            {
                folderId = await _folders.CreateUploadFolderAsync(name);
                done = "Pasta \"" + name + "\" criada no Drive.";
            }

            var (config, error) = await _store.LoadAsync();
            if (config is null)
            {
                _activity.Error(error ?? "Não foi possível reler config.json.");
                return false;
            }

            config.GoogleDrive.Upload.FolderId = folderId;
            var saved = await _store.SaveAsync(config);
            if (!saved.Success)
            {
                _activity.Error(string.IsNullOrWhiteSpace(saved.Message) ? "Não foi possível gravar config.json." : saved.Message);
                return false;
            }

            _confirmedUpload = FromDto(config.GoogleDrive.Upload);
            RefreshUploadStatus();
            _activity.Info(done);
            return true;
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (Exception exception)
        {
            // Sem conexão agora: fica salvo e a pasta é conferida no Testar conexão ou no primeiro envio.
            UploadFolderStatus = "Salvo. A pasta será conferida no Drive quando a conexão funcionar (" + exception.Message + ")";
            return true;
        }
    }

    private async Task RestoreUploadAsync(UploadSettings previousUpload)
    {
        var (config, _) = await _store.LoadAsync();
        if (config is null)
            return;

        config.GoogleDrive.Upload = ToDto(previousUpload);
        await _store.SaveAsync(config);
        _confirmedUpload = Copy(previousUpload);
    }

    private async Task RunSavedCloudAsync(string start, Func<CancellationToken, Task<(bool Success, string Message)>> action)
    {
        try
        {
            _activity.IsRunning = true;
            _activity.Info(start);
            HasConnectionResult = false;
            if (!await PersistFormAsync())
                return;

            RefreshTokenState();
            var browser = IsOAuthSelected && !HasOAuthToken;
            if (browser && !await ChooseBrowserAsync())
            {
                _activity.Info("Autorização cancelada antes de abrir o navegador.");
                return;
            }

            if (browser)
            {
                _activity.Info(BrowserOpeningMessage()
                    + " Conclua o login lá. Se der errado ou você fechar a aba, clique em Cancelar aqui para tentar de novo.");
            }

            var cancellationToken = _activity.BeginCancellable(CloudTimeout);
            (bool Success, string Message) result;
            try
            {
                result = await action(cancellationToken);
            }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
            {
                RefreshTokenState();
                _activity.Error(_activity.CancelledByUser
                    ? (browser ? "Login no Google cancelado. Clique em Autorizar no navegador para tentar de novo." : "Operação do Google Drive cancelada.")
                    : (browser
                        ? "O login no Google não terminou em " + (int)CloudTimeout.TotalMinutes + " minutos. Clique em Autorizar no navegador para tentar de novo."
                        : "O Google Drive não respondeu em " + (int)CloudTimeout.TotalMinutes + " minutos. Confira a internet e tente de novo."));
                return;
            }
            finally
            {
                _activity.EndCancellable();
            }

            ConnectionSucceeded = result.Success;
            ConnectionDetail = result.Message;
            HasConnectionResult = true;
            RefreshTokenState();
            if (result.Success && CanQueryDrive && !await EnsureUploadFolderAsync(Copy(_confirmedUpload)))
                return;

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

    partial void OnHasOAuthTokenChanged(bool value)
    {
        OnPropertyChanged(nameof(ConnectedAccountText));
        NotifyStatus();
    }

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
        SwitchAccountCommand.NotifyCanExecuteChanged();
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
        SwitchAccountCommand.NotifyCanExecuteChanged();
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
