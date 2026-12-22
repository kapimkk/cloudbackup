using System.ComponentModel;
using CloudBackup.Application.Dtos;
using CloudBackup.Domain.Abstractions;
using CloudBackup.Domain.Configuration;
using CloudBackup.Domain.Database;
using CloudBackup.Infrastructure.Database;
using CloudBackup.Infrastructure.GoogleDrive;
using CloudBackup.Infrastructure.Portability;
using CloudBackup.Infrastructure.Security;
using CloudBackup.UI.Services;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace CloudBackup.UI.ViewModels;

/// <summary>
/// Caminhos, programas e PostgreSQL local. Salvar grava o config.json e os comandos.
/// </summary>
public partial class SettingsViewModel : ObservableObject, IUnsavedChanges
{
    private readonly ConfigSectionStore _store;
    private readonly IDesktopInteraction _desktop;
    private readonly PortablePaths _paths;
    private readonly IDbCommandTemplateProvider _templates;
    private readonly EngineCatalog _catalog;
    private readonly JobsViewModel _jobs;
    private readonly UiActivity _activity;

    /// <summary>Cria a aba de configurações.</summary>
    public SettingsViewModel(
        ConfigSectionStore store,
        IDesktopInteraction desktop,
        PortablePaths paths,
        IDbCommandTemplateProvider templates,
        EngineCatalog catalog,
        JobsViewModel jobs,
        CommandTemplatesViewModel commandTemplates,
        UiActivity activity,
        SecretVault? vault = null,
        IVaultDialogs? vaultDialogs = null)
    {
        _vault = vault;
        _vaultDialogs = vaultDialogs;
        CommandTemplates = commandTemplates;
        _store = store;
        _desktop = desktop;
        _paths = paths;
        _templates = templates;
        _catalog = catalog;
        _jobs = jobs;
        _activity = activity;
        _activity.PropertyChanged += OnActivityChanged;
    }

    private readonly SecretVault? _vault;
    private readonly IVaultDialogs? _vaultDialogs;

    /// <summary>A pasta está protegida por senha mestra.</summary>
    public bool HasVault => _vault?.Exists == true;

    /// <summary>Situação do cofre.</summary>
    public string VaultStatusText => HasVault
        ? (_vault!.IsUnlocked
            ? "Protegido por senha mestra e desbloqueado neste computador. Tokens do Google, credenciais e senhas de banco ficam cifrados com AES-256-GCM; arquivo alterado não abre."
            : "Protegido por senha mestra, mas trancado neste computador.")
        : "Ainda sem senha mestra: feche e abra o programa para criá-la.";

    /// <summary>Troca a senha mestra.</summary>
    [RelayCommand(CanExecute = nameof(CanUseVault))]
    private async Task ChangeMasterPasswordAsync()
    {
        if (_vaultDialogs is null)
            return;

        if (await _vaultDialogs.ShowAsync(VaultMode.ChangePassword))
            _activity.Success("Senha mestra trocada. Os computadores já desbloqueados continuam funcionando.");
    }

    /// <summary>Esquece o desbloqueio deste computador e fecha o programa.</summary>
    [RelayCommand(CanExecute = nameof(CanUseVault))]
    private async Task LockThisComputerAsync()
    {
        var choice = await _desktop.ChooseAsync(
            "Trancar este computador",
            "Este computador vai esquecer o desbloqueio e o programa vai fechar. Até alguém digitar a senha mestra de novo aqui, "
            + "o backup agendado NÃO roda neste computador. Use ao entregar ou vender o computador.",
            ["Trancar e fechar", "Cancelar"]);
        if (choice != 0)
            return;

        _vault!.ForgetThisMachine();
        _desktop.CloseMainWindow();
    }

    private bool CanUseVault() => HasVault && _vault!.IsUnlocked && !_activity.IsRunning;

    /// <summary>Pasta do executável.</summary>
    public string PortableRoot => _paths.RootDirectory;

    /// <summary>Caminho de config.json.</summary>
    public string ConfigFilePath => _paths.ConfigFilePath;

    /// <summary>Caminho de db_commands.json.</summary>
    public string CommandsFilePath => _paths.DbCommandsFilePath;

    /// <summary>Pasta de logs.</summary>
    public string LogsDirectory => _paths.LogsDirectory;

    /// <summary>Pasta de tokens.</summary>
    public string TokensDirectory => _paths.TokensDirectory;

    /// <summary>Pasta de credenciais.</summary>
    public string CredentialsDirectory => _paths.CredentialsDirectory;

    /// <summary>Editor do db_commands.json.</summary>
    public CommandTemplatesViewModel CommandTemplates { get; }

    /// <summary>Avisar quando um backup automático falhar.</summary>
    [ObservableProperty]
    private bool _notifyOnFailure = true;

    /// <summary>Avisar também quando der certo.</summary>
    [ObservableProperty]
    private bool _notifyOnSuccess;

    /// <summary>Avisar quando outra máquina da pasta parar de mandar backup.</summary>
    [ObservableProperty]
    private bool _notifyOnLateMachine = true;

    /// <summary>Dias sem backup para considerar atraso.</summary>
    [ObservableProperty]
    private decimal? _lateAfterDays = 2;

    /// <summary>Gravar senhas cifradas (Windows).</summary>
    [ObservableProperty]
    private bool _protectPasswords = true;

    /// <summary>O sistema sabe cifrar senhas.</summary>
    public bool CanProtectPasswords => true;

    /// <summary>A opção de prender as senhas a este Windows existe (DPAPI).</summary>
    public bool CanBindToWindows => CloudBackup.Infrastructure.Security.SecretProtector.IsSupported;

    /// <summary>As senhas abrem em qualquer computador para onde a pasta for levada.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ProtectionHelp))]
    private bool _passwordsTravelWithFolder = true;

    /// <summary>Texto sobre a proteção conforme a escolha.</summary>
    public string ProtectionHelp => !ProtectPasswords
        ? "As senhas ficam em texto no config.json. Guarde a pasta com cuidado."
        : PasswordsTravelWithFolder || !CanBindToWindows
            ? "Pasta portátil: as senhas ficam cifradas com a chave credentials/senhas.key, que vai junto com a pasta. Copie a pasta inteira para outro computador e tudo abre sem digitar de novo. Quem tiver a pasta inteira consegue abrir as senhas, então guarde-a como guardaria as senhas."
            : "As senhas só abrem neste usuário do Windows. Se levar a pasta para outro computador, terá de digitar as senhas de novo.";

    partial void OnProtectPasswordsChanged(bool value) => OnPropertyChanged(nameof(ProtectionHelp));

    private string _saved = string.Empty;

    /// <inheritdoc />
    public string SectionName => "Configurações";

    /// <inheritdoc />
    public bool HasUnsavedChanges => HasLoaded && _saved.Length > 0 && Snapshot() != _saved;

    /// <inheritdoc />
    public async Task<bool> SaveChangesAsync()
    {
        await SaveAsync();
        return !HasUnsavedChanges;
    }

    private string Snapshot() => string.Join("\u001f", PgDumpPath, PsqlPath, MySqlDumpPath, MySqlPath, PostgresHost, PostgresPort, PostgresUsername, PostgresPassword, NotifyOnFailure, NotifyOnSuccess, NotifyOnLateMachine, LateAfterDays, ProtectPasswords, PasswordsTravelWithFolder);

    /// <summary>pg_dump.</summary>
    [ObservableProperty]
    private string _pgDumpPath = string.Empty;

    /// <summary>psql.</summary>
    [ObservableProperty]
    private string _psqlPath = string.Empty;

    /// <summary>mysqldump.</summary>
    [ObservableProperty]
    private string _mySqlDumpPath = string.Empty;

    /// <summary>mysql.</summary>
    [ObservableProperty]
    private string _mySqlPath = string.Empty;

    /// <summary>Host local.</summary>
    [ObservableProperty]
    private string _postgresHost = "localhost";

    /// <summary>Porta local.</summary>
    [ObservableProperty]
    private decimal? _postgresPort = 5432;

    /// <summary>Usuário local.</summary>
    [ObservableProperty]
    private string _postgresUsername = "postgres";

    /// <summary>Senha local.</summary>
    [ObservableProperty]
    private string _postgresPassword = string.Empty;

    /// <summary>Verdadeiro depois da leitura.</summary>
    [ObservableProperty]
    private bool _hasLoaded;

    /// <summary>Lê os caminhos e o PostgreSQL local.</summary>
    public async Task LoadAsync()
    {
        var (config, error) = await _store.LoadAsync();
        if (config is null)
        {
            HasLoaded = false;
            RefreshCommands();
            _activity.Error(error ?? "Não foi possível carregar as configurações.");
            return;
        }

        var workspace = config.Workspace ?? new WorkspaceSettingsDto();
        var located = DatabaseToolLocator.Locate();
        PgDumpPath = string.IsNullOrWhiteSpace(workspace.PgDumpPath) ? located.PgDumpPath ?? string.Empty : workspace.PgDumpPath;
        PsqlPath = string.IsNullOrWhiteSpace(workspace.PsqlPath) ? located.PsqlPath ?? string.Empty : workspace.PsqlPath;
        MySqlDumpPath = string.IsNullOrWhiteSpace(workspace.MySqlDumpPath) ? located.MySqlDumpPath ?? string.Empty : workspace.MySqlDumpPath;
        MySqlPath = string.IsNullOrWhiteSpace(workspace.MySqlPath) ? located.MySqlPath ?? string.Empty : workspace.MySqlPath;
        PostgresHost = workspace.PostgresHost;
        PostgresPort = workspace.PostgresPort;
        PostgresUsername = workspace.PostgresUsername;
        PostgresPassword = workspace.PostgresPassword;
        ProtectPasswords = workspace.ProtectPasswords;
        PasswordsTravelWithFolder = workspace.PasswordsTravelWithFolder;
        NotifyOnFailure = config.Notifications?.NotifyOnFailure ?? true;
        NotifyOnSuccess = config.Notifications?.NotifyOnSuccess ?? false;
        NotifyOnLateMachine = config.Notifications?.NotifyOnLateMachine ?? true;
        LateAfterDays = config.Notifications?.LateAfterDays ?? 2;
        HasLoaded = true;
        _saved = Snapshot();
        RefreshCommands();

        // A tela é montada antes de a senha mestra ser criada ou digitada; sem isto ficaria o estado antigo.
        OnPropertyChanged(nameof(HasVault));
        OnPropertyChanged(nameof(VaultStatusText));
        ChangeMasterPasswordCommand.NotifyCanExecuteChanged();
        LockThisComputerCommand.NotifyCanExecuteChanged();
        await CommandTemplates.LoadAsync();
    }

    /// <summary>Linha sobre o nível de permissão atual.</summary>
    public string PrivilegeText => CloudBackup.Infrastructure.Security.Elevation.IsElevated
        ? "O CloudBackup está aberto como " + CloudBackup.Infrastructure.Security.Elevation.PrivilegeName + ". Tarefas ativadas agora rodam com esse acesso."
        : "O CloudBackup está aberto como usuário comum. Para pastas do sistema (logs do PostgreSQL, IIS, /var/log), reabra como " + CloudBackup.Infrastructure.Security.Elevation.PrivilegeName + " e ative as tarefas de novo.";

    /// <summary>Oferece reabrir elevado.</summary>
    public bool CanOfferElevation => !CloudBackup.Infrastructure.Security.Elevation.IsElevated;

    /// <summary>Reabre como administrador (Windows) ou mostra o comando com sudo (Linux).</summary>
    [RelayCommand]
    private void RestartElevated()
    {
        if (CloudBackup.Infrastructure.Security.Elevation.TryRestartElevated(out var message))
        {
            _desktop.CloseMainWindow();
            return;
        }

        _activity.Error(message);
    }

    /// <summary>Abre a pasta do aplicativo no gerenciador de arquivos.</summary>
    [RelayCommand]
    private void OpenPortableFolder()
    {
        try
        {
            _desktop.OpenFolder(_paths.RootDirectory);
        }
        catch (Exception exception)
        {
            _activity.Error("Não foi possível abrir a pasta: " + exception.Message);
        }
    }

    /// <summary>Escolhe pg_dump.</summary>
    [RelayCommand(CanExecute = nameof(CanEdit))]
    private async Task PickPgDumpAsync() => PgDumpPath = await PickProgramAsync(PgDumpPath);

    /// <summary>Escolhe psql.</summary>
    [RelayCommand(CanExecute = nameof(CanEdit))]
    private async Task PickPsqlAsync() => PsqlPath = await PickProgramAsync(PsqlPath);

    /// <summary>Escolhe mysqldump.</summary>
    [RelayCommand(CanExecute = nameof(CanEdit))]
    private async Task PickMySqlDumpAsync() => MySqlDumpPath = await PickProgramAsync(MySqlDumpPath);

    /// <summary>Escolhe mysql.</summary>
    [RelayCommand(CanExecute = nameof(CanEdit))]
    private async Task PickMySqlAsync() => MySqlPath = await PickProgramAsync(MySqlPath);

    /// <summary>Preenche os caminhos encontrados no Windows ou no Linux.</summary>
    [RelayCommand(CanExecute = nameof(CanEdit))]
    private void DetectPrograms()
    {
        var tools = DatabaseToolLocator.Locate();
        if (!string.IsNullOrWhiteSpace(tools.PgDumpPath))
            PgDumpPath = tools.PgDumpPath;
        if (!string.IsNullOrWhiteSpace(tools.PsqlPath))
            PsqlPath = tools.PsqlPath;
        if (!string.IsNullOrWhiteSpace(tools.MySqlDumpPath))
            MySqlDumpPath = tools.MySqlDumpPath;
        if (!string.IsNullOrWhiteSpace(tools.MySqlPath))
            MySqlPath = tools.MySqlPath;
        var found = new[] { tools.PgDumpPath, tools.PsqlPath, tools.MySqlDumpPath, tools.MySqlPath }
            .Count(path => !string.IsNullOrWhiteSpace(path));
        _activity.Info(found == 0
            ? "Nenhum programa encontrado nas pastas padrão. Escolha o arquivo manualmente ou deixe em branco para usar o PATH."
            : $"{found} programa(s) encontrado(s). Clique em Salvar configurações para gravar.");
    }

    /// <summary>Grava caminhos, PostgreSQL local e os programas usados nos comandos.</summary>
    [RelayCommand(CanExecute = nameof(CanEdit))]
    private async Task SaveAsync()
    {
        if (PostgresPort is not decimal port || port < 1 || port > 65535 || port != decimal.Truncate(port))
        {
            _activity.Error("A porta do PostgreSQL local precisa ser um inteiro entre 1 e 65535.");
            return;
        }

        try
        {
            _activity.IsRunning = true;
            _activity.Info("Salvando configurações...");
            var (config, error) = await _store.LoadAsync();
            if (config is null)
            {
                _activity.Error(error ?? "Não foi possível reler config.json.");
                return;
            }

            config.Workspace = new WorkspaceSettingsDto
            {
                PgDumpPath = PgDumpPath.Trim().Trim('"'),
                PsqlPath = PsqlPath.Trim().Trim('"'),
                MySqlDumpPath = MySqlDumpPath.Trim().Trim('"'),
                MySqlPath = MySqlPath.Trim().Trim('"'),
                PostgresHost = string.IsNullOrWhiteSpace(PostgresHost) ? "localhost" : PostgresHost.Trim(),
                PostgresPort = (int)port,
                PostgresUsername = string.IsNullOrWhiteSpace(PostgresUsername) ? "postgres" : PostgresUsername.Trim(),
                PostgresPassword = PostgresPassword ?? string.Empty,
                ProtectPasswords = ProtectPasswords,
                PasswordsTravelWithFolder = PasswordsTravelWithFolder
            };
            config.Notifications ??= new NotificationSettingsDto();
            config.Notifications.NotifyOnFailure = NotifyOnFailure;
            config.Notifications.NotifyOnSuccess = NotifyOnSuccess;
            config.Notifications.NotifyOnLateMachine = NotifyOnLateMachine;
            config.Notifications.LateAfterDays = (int)Math.Clamp(LateAfterDays ?? 2, 0, 365);
            ApplyPostgres(config);
            var saved = await _store.SaveAsync(config);
            if (!saved.Success)
            {
                _activity.Error(saved.Message);
                return;
            }

            await UpdateCommandProgramsAsync(config.Workspace).ConfigureAwait(true);
            await _catalog.ReloadAsync().ConfigureAwait(true);
            await _jobs.ApplyPostgresAsync(config.Workspace).ConfigureAwait(true);
            HasLoaded = true;
            _saved = Snapshot();
            _activity.Success("Configurações gravadas. As tarefas PostgreSQL usam este host, porta, usuário e senha.");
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

    private bool CanEdit() => HasLoaded && _activity.IsIdle;

    private async Task<string> PickProgramAsync(string current)
    {
        var selected = await _desktop.PickProgramAsync();
        return string.IsNullOrWhiteSpace(selected) ? current : selected;
    }

    private static void ApplyPostgres(AppConfigDto config)
    {
        var workspace = config.Workspace;
        foreach (var job in config.BackupJobs)
        {
            if (job.DatabaseConfig is null)
                continue;

            if (!job.DatabaseConfig.EngineKey.Equals("postgres", StringComparison.OrdinalIgnoreCase)
                && !job.DatabaseConfig.EngineKey.Equals("postgresql", StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            job.DatabaseConfig.Host = workspace.PostgresHost;
            job.DatabaseConfig.Port = workspace.PostgresPort;
            job.DatabaseConfig.Username = workspace.PostgresUsername;
            job.DatabaseConfig.Password = workspace.PostgresPassword;
        }
    }

    private async Task UpdateCommandProgramsAsync(WorkspaceSettingsDto workspace)
    {
        var commands = (await _templates.GetAllAsync().ConfigureAwait(true)).ToList();
        foreach (var command in commands)
        {
            if (command.EngineKey.Equals("postgres", StringComparison.OrdinalIgnoreCase)
                || command.EngineKey.Equals("postgresql", StringComparison.OrdinalIgnoreCase))
            {
                command.CommandTemplate = CommandExecutable.ReplaceLeading(command.CommandTemplate, "pg_dump", workspace.PgDumpPath);
                command.DiscoveryCommandTemplate = CommandExecutable.ReplaceLeading(command.DiscoveryCommandTemplate, "psql", workspace.PsqlPath);
            }
            else if (command.EngineKey.Equals("mysql", StringComparison.OrdinalIgnoreCase)
                || command.EngineKey.Equals("mariadb", StringComparison.OrdinalIgnoreCase))
            {
                command.CommandTemplate = CommandExecutable.ReplaceLeading(command.CommandTemplate, "mysqldump", workspace.MySqlDumpPath);
                command.DiscoveryCommandTemplate = CommandExecutable.ReplaceLeading(command.DiscoveryCommandTemplate, "mysql", workspace.MySqlPath);
            }
        }

        await _templates.SaveAsync(commands).ConfigureAwait(true);
    }

    private void OnActivityChanged(object? sender, PropertyChangedEventArgs args)
    {
        if (args.PropertyName != nameof(UiActivity.IsRunning))
            return;

        RefreshCommands();
    }

    private void RefreshCommands()
    {
        SaveCommand.NotifyCanExecuteChanged();
        PickPgDumpCommand.NotifyCanExecuteChanged();
        PickPsqlCommand.NotifyCanExecuteChanged();
        PickMySqlDumpCommand.NotifyCanExecuteChanged();
        PickMySqlCommand.NotifyCanExecuteChanged();
        DetectProgramsCommand.NotifyCanExecuteChanged();
    }
}
