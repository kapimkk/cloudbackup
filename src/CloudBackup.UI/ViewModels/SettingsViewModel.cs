using System.ComponentModel;
using CloudBackup.Application.Dtos;
using CloudBackup.Domain.Abstractions;
using CloudBackup.Domain.Configuration;
using CloudBackup.Domain.Database;
using CloudBackup.Infrastructure.Database;
using CloudBackup.Infrastructure.GoogleDrive;
using CloudBackup.Infrastructure.Portability;
using CloudBackup.UI.Services;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace CloudBackup.UI.ViewModels;

/// <summary>
/// Caminhos, programas e PostgreSQL local. Salvar grava o config.json e os comandos.
/// </summary>
public partial class SettingsViewModel : ObservableObject
{
    private readonly ConfigSectionStore _store;
    private readonly IDesktopInteraction _desktop;
    private readonly PortablePaths _paths;
    private readonly IDbCommandTemplateProvider _templates;
    private readonly EngineCatalog _catalog;
    private readonly JobsViewModel _jobs;
    private readonly CloudConfigViewModel _cloud;
    private readonly UiActivity _activity;
    private bool _applyingFolder;

    /// <summary>Cria a aba de configurações.</summary>
    public SettingsViewModel(
        ConfigSectionStore store,
        IDesktopInteraction desktop,
        PortablePaths paths,
        IDbCommandTemplateProvider templates,
        EngineCatalog catalog,
        JobsViewModel jobs,
        CloudConfigViewModel cloud,
        UiActivity activity)
    {
        _store = store;
        _desktop = desktop;
        _paths = paths;
        _templates = templates;
        _catalog = catalog;
        _jobs = jobs;
        _cloud = cloud;
        _activity = activity;
        _activity.PropertyChanged += OnActivityChanged;
    }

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

    /// <summary>JSON da conta Google.</summary>
    [ObservableProperty]
    private string _credentialsFilePath = string.Empty;

    /// <summary>Copia o JSON escolhido para credentials/.</summary>
    [ObservableProperty]
    private bool _copyCredentialIntoPortableFolder = true;

    /// <summary>ID da pasta no Drive.</summary>
    [ObservableProperty]
    private string _targetFolderId = string.Empty;

    /// <summary>Projeto Google Cloud.</summary>
    [ObservableProperty]
    private string _projectId = string.Empty;

    /// <summary>E-mail da conta de serviço.</summary>
    [ObservableProperty]
    private string _clientEmail = string.Empty;

    /// <summary>Identificador da chave.</summary>
    [ObservableProperty]
    private string _privateKeyId = string.Empty;

    /// <summary>Chave privada colada na tela.</summary>
    [ObservableProperty]
    private string _privateKey = string.Empty;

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
        CredentialsFilePath = config.GoogleDrive.CredentialsFilePath;
        _applyingFolder = true;
        TargetFolderId = config.GoogleDrive.TargetFolderId;
        _applyingFolder = false;
        PgDumpPath = string.IsNullOrWhiteSpace(workspace.PgDumpPath) ? DatabaseToolLocator.Locate().PgDumpPath ?? string.Empty : workspace.PgDumpPath;
        PsqlPath = string.IsNullOrWhiteSpace(workspace.PsqlPath) ? DatabaseToolLocator.Locate().PsqlPath ?? string.Empty : workspace.PsqlPath;
        MySqlDumpPath = string.IsNullOrWhiteSpace(workspace.MySqlDumpPath) ? DatabaseToolLocator.Locate().MySqlDumpPath ?? string.Empty : workspace.MySqlDumpPath;
        MySqlPath = string.IsNullOrWhiteSpace(workspace.MySqlPath) ? DatabaseToolLocator.Locate().MySqlPath ?? string.Empty : workspace.MySqlPath;
        var account = ServiceAccountDocument.TryRead(_paths.ServiceAccountFilePath);
        if (account is not null)
        {
            ProjectId = account.ProjectId;
            ClientEmail = account.ClientEmail;
            PrivateKeyId = account.PrivateKeyId;
            PrivateKey = account.PrivateKey;
        }
        PostgresHost = workspace.PostgresHost;
        PostgresPort = workspace.PostgresPort;
        PostgresUsername = workspace.PostgresUsername;
        PostgresPassword = workspace.PostgresPassword;
        HasLoaded = true;
        RefreshCommands();
    }

    /// <summary>Escolhe o JSON da conta.</summary>
    [RelayCommand(CanExecute = nameof(CanEdit))]
    private async Task PickCredentialsAsync()
    {
        var selected = await _desktop.PickJsonAsync();
        if (!string.IsNullOrWhiteSpace(selected))
            CredentialsFilePath = selected;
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
        _activity.Info("Procura concluída. Salve para gravar os caminhos encontrados.");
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

            WriteAccountFile();
            config.GoogleDrive.CredentialsFilePath = StoreCredential(CredentialsFilePath);
            config.GoogleDrive.TargetFolderId = GoogleDriveFolderReference.ExtractFolderId(TargetFolderId);
            TargetFolderId = config.GoogleDrive.TargetFolderId;
            CredentialsFilePath = config.GoogleDrive.CredentialsFilePath;
            config.Workspace = new WorkspaceSettingsDto
            {
                PgDumpPath = PgDumpPath.Trim().Trim('"'),
                PsqlPath = PsqlPath.Trim().Trim('"'),
                MySqlDumpPath = MySqlDumpPath.Trim().Trim('"'),
                MySqlPath = MySqlPath.Trim().Trim('"'),
                PostgresHost = string.IsNullOrWhiteSpace(PostgresHost) ? "localhost" : PostgresHost.Trim(),
                PostgresPort = (int)port,
                PostgresUsername = string.IsNullOrWhiteSpace(PostgresUsername) ? "postgres" : PostgresUsername.Trim(),
                PostgresPassword = PostgresPassword ?? string.Empty
            };
            ApplyPostgres(config);
            var saved = await _store.SaveAsync(config);
            if (!saved.Success)
            {
                _activity.Error(saved.Message);
                return;
            }

            await UpdateCommandProgramsAsync(config.Workspace).ConfigureAwait(true);
            await _catalog.ReloadAsync().ConfigureAwait(true);
            await _jobs.LoadAsync().ConfigureAwait(true);
            await _cloud.LoadAsync().ConfigureAwait(true);
            HasLoaded = true;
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

    private async Task<string> PickProgramAsync(string current)
    {
        var selected = await _desktop.PickProgramAsync();
        return string.IsNullOrWhiteSpace(selected) ? current : selected;
    }

    private string StoreCredential(string configured)
    {
        if (string.IsNullOrWhiteSpace(configured))
            return string.Empty;

        var source = configured.Trim().Trim('"');
        if (!Path.IsPathRooted(source))
        {
            var combined = Path.Combine(_paths.RootDirectory, source.Replace('/', Path.DirectorySeparatorChar));
            if (File.Exists(combined))
                source = combined;
        }

        if (CopyCredentialIntoPortableFolder && File.Exists(source))
            return PortableCredentialImport.CopyIntoPortableFolder(_paths.RootDirectory, source);

        if (File.Exists(source))
            return PortableCredentialImport.ToConfiguredPath(_paths.RootDirectory, source);

        return configured.Trim().Replace('\\', '/');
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
        PickCredentialsCommand.NotifyCanExecuteChanged();
        PickPgDumpCommand.NotifyCanExecuteChanged();
        PickPsqlCommand.NotifyCanExecuteChanged();
        PickMySqlDumpCommand.NotifyCanExecuteChanged();
        PickMySqlCommand.NotifyCanExecuteChanged();
        DetectProgramsCommand.NotifyCanExecuteChanged();
    }

    private void WriteAccountFile()
    {
        var existing = ServiceAccountDocument.TryRead(_paths.ServiceAccountFilePath);
        var key = string.IsNullOrWhiteSpace(PrivateKey) ? existing?.PrivateKey ?? string.Empty : PrivateKey;
        if (string.IsNullOrWhiteSpace(ProjectId) && string.IsNullOrWhiteSpace(ClientEmail) && string.IsNullOrWhiteSpace(key))
            return;

        ServiceAccountDocument.Write(_paths.ServiceAccountFilePath, new ServiceAccountDocument.Fields
        {
            ProjectId = ProjectId,
            ClientEmail = ClientEmail,
            PrivateKeyId = PrivateKeyId,
            PrivateKey = key
        });
        CredentialsFilePath = "credentials/chaves.json";
    }
}
