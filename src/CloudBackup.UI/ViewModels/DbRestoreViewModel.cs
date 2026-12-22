using System.Collections.ObjectModel;
using System.Globalization;
using CloudBackup.Domain.Abstractions;
using CloudBackup.Domain.Database;
using CloudBackup.Domain.Exceptions;
using CloudBackup.Infrastructure.Portability;
using CloudBackup.UI.Services;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace CloudBackup.UI.ViewModels;

/// <summary>Arquivo de backup encontrado na pasta restaurados/.</summary>
/// <param name="Path">Caminho completo.</param>
/// <param name="Label">Nome e data para a lista.</param>
public sealed record RecentDumpFile(string Path, string Label);

/// <summary>
/// Ferramenta Restaurar banco: escolhe o backup, o servidor PostgreSQL e o destino (banco existente ou
/// novo), confirma e restaura com cópia de segurança e opção de cancelar.
/// </summary>
public partial class DbRestoreViewModel : ObservableObject
{
    private static readonly string[] Listed = [".dump", ".backup", ".bak", ".tar", ".sql", ".pgdump", ".zip"];

    private readonly IDatabaseRestoreService _restore;
    private readonly ConfigSectionStore _store;
    private readonly IDesktopInteraction _desktop;
    private readonly UiActivity _activity;
    private readonly PortablePaths _paths;
    private readonly IDriveRestoreService? _drive;

    /// <summary>Cria a tela.</summary>
    public DbRestoreViewModel(
        IDatabaseRestoreService restore,
        ConfigSectionStore store,
        IDesktopInteraction desktop,
        UiActivity activity,
        PortablePaths paths,
        IDriveRestoreService? drive = null)
    {
        _drive = drive;
        _restore = restore;
        _store = store;
        _desktop = desktop;
        _activity = activity;
        _paths = paths;
        _activity.PropertyChanged += (_, args) =>
        {
            if (args.PropertyName == nameof(UiActivity.IsRunning))
                RefreshCommands();
        };
    }

    /// <summary>Arquivo de backup escolhido.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasFile))]
    private string _dumpPath = string.Empty;

    /// <summary>O que foi reconhecido no arquivo.</summary>
    [ObservableProperty]
    private string _fileDescription = "Escolha um backup: .dump, .backup, .tar, .sql ou o .zip gerado pelo CloudBackup.";

    /// <summary>Arquivo reconhecido.</summary>
    [ObservableProperty]
    private bool _fileIsValid;

    /// <summary>Dumps dentro do ZIP.</summary>
    public ObservableCollection<string> ArchiveEntries { get; } = [];

    /// <summary>O ZIP tem mais de um backup.</summary>
    [ObservableProperty]
    private bool _hasManyEntries;

    /// <summary>Backup escolhido dentro do ZIP.</summary>
    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(RestoreCommand))]
    private string? _selectedEntry;

    /// <summary>O ZIP tem senha.</summary>
    [ObservableProperty]
    private bool _needsPassword;

    /// <summary>Senha do ZIP; vazia usa as senhas salvas nos backups.</summary>
    [ObservableProperty]
    private string _zipPassword = string.Empty;

    /// <summary>Backups de banco que estão no Drive.</summary>
    public ObservableCollection<RemoteBackupRow> DriveFiles { get; } = [];

    /// <summary>Há backups do Drive na lista.</summary>
    public bool HasDriveFiles => DriveFiles.Count > 0;

    /// <summary>Backup do Drive escolhido.</summary>
    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(UseDriveFileCommand))]
    private RemoteBackupRow? _selectedDriveFile;

    /// <summary>Texto ao lado de Buscar no Drive.</summary>
    [ObservableProperty]
    private string _driveStatus = "Mostra os backups de todos os computadores desta pasta.";

    /// <summary>Lista os backups de banco do Drive.</summary>
    [RelayCommand(CanExecute = nameof(CanUseDrive))]
    private async Task FindOnDriveAsync()
    {
        _activity.IsRunning = true;
        _activity.Info("Buscando backups no Google Drive...");
        var cancellation = _activity.BeginCancellable();
        try
        {
            var files = await _drive!.ListBackupsAsync(cancellation);
            DriveFiles.Clear();
            foreach (var file in files.Where(IsDatabaseBackup))
                DriveFiles.Add(new RemoteBackupRow { File = file });

            SelectedDriveFile = null;
            DriveStatus = DriveFiles.Count == 0
                ? "Nenhum backup de banco nesta pasta do Drive."
                : $"{DriveFiles.Count} backup(s). Escolha um e clique em Baixar e usar.";
            _activity.Info(DriveStatus);
        }
        catch (OperationCanceledException)
        {
            _activity.Info("Busca cancelada.");
        }
        catch (Exception exception)
        {
            DriveStatus = "Não foi possível listar: " + exception.Message;
            _activity.Error(DriveStatus + " Confira 1. Google Drive.");
        }
        finally
        {
            _activity.EndCancellable();
            _activity.IsRunning = false;
            OnPropertyChanged(nameof(HasDriveFiles));
        }
    }

    /// <summary>Baixa o backup escolhido (se ainda não estiver aqui) e já o deixa selecionado.</summary>
    [RelayCommand(CanExecute = nameof(CanUseDriveFile))]
    private async Task UseDriveFileAsync()
    {
        var file = SelectedDriveFile!.File;
        _activity.IsRunning = true;
        _activity.Info("Baixando " + file.Name + "...");
        var cancellation = _activity.BeginCancellable();
        try
        {
            var (target, alreadyThere) = await RemoteBackupDownloader.ChooseTargetAsync(
                file, Path.Combine(_paths.RootDirectory, "restaurados"), cancellation);
            if (!alreadyThere)
            {
                var progress = new Progress<double>(value => _activity.Progress($"Baixando {file.Name}: {value:P0}"));
                await _drive!.DownloadAsync(file, target, progress, cancellation);
            }

            RefreshRecentFiles();
            NewDatabaseName = string.Empty;
            DumpPath = string.Empty;
            DumpPath = target;
            if (FileIsValid)
                _activity.Success("Backup pronto e conferido. Escolha o banco de destino abaixo e clique em Restaurar banco.");
            else
                _activity.Error(FileDescription);
        }
        catch (OperationCanceledException)
        {
            _activity.Info("Download cancelado.");
        }
        catch (Exception exception)
        {
            _activity.Error("O download falhou: " + exception.Message);
        }
        finally
        {
            _activity.EndCancellable();
            _activity.IsRunning = false;
        }
    }

    /// <summary>Backups marcados como de arquivos ficam fora; os antigos, sem marca, aparecem.</summary>
    private static bool IsDatabaseBackup(RemoteBackupFile file) =>
        file.Kind != RemoteBackupFile.FilesKind && Listed.Contains(Path.GetExtension(file.Name), StringComparer.OrdinalIgnoreCase);

    private bool CanUseDrive() => _drive is not null && IsIdle();

    private bool CanUseDriveFile() => CanUseDrive() && SelectedDriveFile is not null;

    /// <summary>Backups já baixados do Drive (pasta restaurados/).</summary>
    public ObservableCollection<RecentDumpFile> RecentFiles { get; } = [];

    /// <summary>Há backups baixados para escolher.</summary>
    public bool HasRecentFiles => RecentFiles.Count > 0;

    /// <summary>Escolha na lista de baixados.</summary>
    [ObservableProperty]
    private RecentDumpFile? _selectedRecent;

    /// <summary>Host do PostgreSQL.</summary>
    [ObservableProperty]
    private string _host = "localhost";

    /// <summary>Porta.</summary>
    [ObservableProperty]
    private decimal? _port = 5432;

    private int PortNumber => Port is { } value and >= 1 and <= 65535 ? (int)value : 5432;

    /// <summary>Usuário.</summary>
    [ObservableProperty]
    private string _username = "postgres";

    /// <summary>Senha (não é salva por esta tela).</summary>
    [ObservableProperty]
    private string _password = string.Empty;

    /// <summary>Bancos do servidor.</summary>
    public ObservableCollection<string> Databases { get; } = [];

    /// <summary>Texto ao lado do botão de listar.</summary>
    [ObservableProperty]
    private string _databasesStatus = "Clique em Conectar e listar bancos.";

    /// <summary>Restaurar num banco que já existe.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(UseNewDatabase))]
    [NotifyCanExecuteChangedFor(nameof(RestoreCommand))]
    private bool _useExistingDatabase = true;

    /// <summary>Criar um banco novo.</summary>
    public bool UseNewDatabase
    {
        get => !UseExistingDatabase;
        set => UseExistingDatabase = !value;
    }

    /// <summary>Banco existente escolhido.</summary>
    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(RestoreCommand))]
    private string? _selectedDatabase;

    /// <summary>Nome do banco novo.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(NewNameProblem))]
    [NotifyCanExecuteChangedFor(nameof(RestoreCommand))]
    private string _newDatabaseName = string.Empty;

    /// <summary>Problema do nome novo.</summary>
    public string NewNameProblem => NewDatabaseName.Length == 0 ? string.Empty : DatabaseNames.Validate(NewDatabaseName);

    /// <summary>Guardar cópia do banco atual antes (banco existente).</summary>
    [ObservableProperty]
    private bool _safetyBackup = true;

    /// <summary>Apagar os objetos do backup antes de recriar (banco existente).</summary>
    [ObservableProperty]
    private bool _cleanExisting = true;

    /// <summary>Ignorar dono e permissões gravados no backup.</summary>
    [ObservableProperty]
    private bool _skipOwnership = true;

    /// <summary>Tudo ou nada.</summary>
    [ObservableProperty]
    private bool _singleTransaction = true;

    /// <summary>Último resultado.</summary>
    [ObservableProperty]
    private string _resultText = string.Empty;

    /// <summary>Último resultado foi sucesso.</summary>
    [ObservableProperty]
    private bool _resultSucceeded;

    /// <summary>Há arquivo.</summary>
    public bool HasFile => DumpPath.Length > 0;

    /// <summary>Carrega a conexão de Configurações e a lista de baixados.</summary>
    public async Task LoadAsync()
    {
        var (config, _) = await _store.LoadAsync();
        if (config?.Workspace is { } workspace)
        {
            if (!string.IsNullOrWhiteSpace(workspace.PostgresHost))
                Host = workspace.PostgresHost;
            if (workspace.PostgresPort is > 0 and <= 65535)
                Port = workspace.PostgresPort;
            if (!string.IsNullOrWhiteSpace(workspace.PostgresUsername))
                Username = workspace.PostgresUsername;
            if (Password.Length == 0)
                Password = workspace.PostgresPassword ?? string.Empty;
        }

        RefreshRecentFiles();
    }

    /// <summary>Relê a pasta restaurados/.</summary>
    public void RefreshRecentFiles()
    {
        RecentFiles.Clear();
        var folder = Path.Combine(_paths.RootDirectory, "restaurados");
        if (Directory.Exists(folder))
        {
            var files = new DirectoryInfo(folder)
                .EnumerateFiles("*", SearchOption.AllDirectories)
                .Where(file => Listed.Contains(file.Extension, StringComparer.OrdinalIgnoreCase))
                .OrderByDescending(file => file.LastWriteTime)
                .Take(30);
            foreach (var file in files)
            {
                RecentFiles.Add(new RecentDumpFile(file.FullName,
                    file.Name + "  ·  " + file.LastWriteTime.ToString("dd/MM/yyyy HH:mm", CultureInfo.CurrentCulture)));
            }
        }

        OnPropertyChanged(nameof(HasRecentFiles));
    }

    partial void OnSelectedRecentChanged(RecentDumpFile? value)
    {
        if (value is not null)
            DumpPath = value.Path;
    }

    partial void OnDumpPathChanged(string value) => InspectFile();

    /// <summary>Escolhe o arquivo de backup.</summary>
    [RelayCommand]
    private async Task PickFileAsync()
    {
        var files = await _desktop.PickFilesAsync();
        if (files.Count > 0)
            DumpPath = files[0];
    }

    private void InspectFile()
    {
        ArchiveEntries.Clear();
        SelectedEntry = null;
        HasManyEntries = false;
        FileIsValid = false;
        NeedsPassword = false;
        if (string.IsNullOrWhiteSpace(DumpPath))
        {
            FileDescription = "Escolha um backup: .dump, .backup, .tar, .sql ou o .zip gerado pelo CloudBackup.";
            RefreshCommands();
            return;
        }

        try
        {
            var inspection = _restore.Inspect(DumpPath.Trim().Trim('"'));
            FileDescription = inspection.Description;
            FileIsValid = inspection.Format != DumpFormat.Unknown;
            NeedsPassword = inspection.NeedsPassword;
            foreach (var entry in inspection.Entries)
                ArchiveEntries.Add(entry);
            HasManyEntries = ArchiveEntries.Count > 1;
            SelectedEntry = ArchiveEntries.Count == 1 ? ArchiveEntries[0] : null;
            if (FileIsValid && NewDatabaseName.Length == 0)
                NewDatabaseName = DatabaseNames.Suggest(SelectedEntry ?? DumpPath);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            FileDescription = "Não foi possível ler o arquivo: " + exception.Message;
        }

        RefreshCommands();
    }

    private PostgresConnection Connection() => new(Host.Trim(), PortNumber, Username.Trim(), Password);

    /// <summary>Conecta e lista os bancos.</summary>
    [RelayCommand(CanExecute = nameof(IsIdle))]
    private async Task ListDatabasesAsync()
    {
        DatabasesStatus = "Conectando...";
        try
        {
            var names = await _restore.ListDatabasesAsync(Connection());
            var keep = SelectedDatabase;
            Databases.Clear();
            foreach (var name in names)
                Databases.Add(name);
            SelectedDatabase = keep is not null && Databases.Contains(keep) ? keep : null;
            DatabasesStatus = names.Count == 0
                ? "Conectado. Não há bancos de usuário: use Criar banco novo."
                : $"Conectado. {names.Count} banco(s).";
        }
        catch (BackupExecutionException exception)
        {
            DatabasesStatus = exception.Message;
        }
    }

    private bool IsIdle() => !_activity.IsRunning;

    private string TargetName => UseExistingDatabase ? SelectedDatabase ?? string.Empty : NewDatabaseName.Trim();

    private bool CanRestore() =>
        IsIdle()
        && FileIsValid
        && (ArchiveEntries.Count == 0 || SelectedEntry is not null)
        && TargetName.Length > 0
        && DatabaseNames.Validate(TargetName).Length == 0;

    /// <summary>Confirma e restaura.</summary>
    [RelayCommand(CanExecute = nameof(CanRestore))]
    private async Task RestoreAsync()
    {
        var target = TargetName;
        var file = Path.GetFileName(SelectedEntry ?? DumpPath);
        var where = $"{Username.Trim()}@{Host.Trim()}:{PortNumber}";
        string message;
        string confirm;
        if (UseExistingDatabase)
        {
            message = $"Restaurar {file} no banco EXISTENTE '{target}' ({where}).\n\n"
                + (CleanExisting
                    ? "As tabelas e demais objetos que estão no backup serão apagados e recriados com os dados do backup. Dados atuais desses objetos serão substituídos.\n\n"
                    : "Os objetos do backup serão criados por cima do que existe; objetos que já existem podem dar erro.\n\n")
                + (SafetyBackup
                    ? "Antes, uma cópia do banco atual será guardada em backup/antes-de-restaurar."
                    : "ATENÇÃO: sem cópia de segurança, não há como desfazer.");
            confirm = "Substituir os dados de '" + target + "'";
        }
        else
        {
            message = $"Criar o banco '{target}' em {where} e restaurar {file} nele.";
            confirm = "Criar e restaurar";
        }

        var choice = await _desktop.ChooseAsync("Confirmar restauração", message, [confirm, "Cancelar"]);
        if (choice != 0)
            return;

        var request = new DatabaseRestoreRequest
        {
            Connection = Connection(),
            DumpPath = DumpPath.Trim().Trim('"'),
            ArchiveEntry = SelectedEntry,
            ArchivePassword = ZipPassword,
            TargetDatabase = target,
            CreateDatabase = UseNewDatabase,
            CleanExisting = CleanExisting,
            SkipOwnership = SkipOwnership,
            SingleTransaction = SingleTransaction,
            SafetyBackup = SafetyBackup
        };

        _activity.IsRunning = true;
        ResultText = string.Empty;
        _activity.Info("Restaurando o banco '" + target + "'...");
        var cancellation = _activity.BeginCancellable();
        try
        {
            var progress = new Progress<string>(text => _activity.Progress(text));
            var result = await _restore.RestoreAsync(request, progress, cancellation);
            ResultSucceeded = result.Succeeded;
            ResultText = result.Message;
            if (result.Succeeded)
            {
                _activity.Success(result.Message);
                if (UseNewDatabase && !Databases.Contains(target))
                    Databases.Add(target);
            }
            else
            {
                _activity.Error(result.Message);
            }
        }
        finally
        {
            _activity.EndCancellable();
            _activity.IsRunning = false;
        }
    }

    partial void OnSelectedEntryChanged(string? value)
    {
        if (value is not null && UseNewDatabase)
            NewDatabaseName = DatabaseNames.Suggest(value);
    }

    private void RefreshCommands()
    {
        RestoreCommand.NotifyCanExecuteChanged();
        ListDatabasesCommand.NotifyCanExecuteChanged();
        FindOnDriveCommand.NotifyCanExecuteChanged();
        UseDriveFileCommand.NotifyCanExecuteChanged();
    }
}
