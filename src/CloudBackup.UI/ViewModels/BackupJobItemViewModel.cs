using System.Collections.ObjectModel;
using System.Globalization;
using CloudBackup.Application.Database;
using CloudBackup.Application.Dtos;
using CloudBackup.Domain.Backups;
using CloudBackup.Domain.Configuration;
using CloudBackup.Domain.Enums;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace CloudBackup.UI.ViewModels;

/// <summary>
/// Tarefa editável na tela. A gravação acontece quando o operador salva.
/// </summary>
public partial class BackupJobItemViewModel : ObservableObject
{
    private bool _applying;
    private Func<BackupJobItemViewModel, Task>? _run;

    /// <summary>Identificador estável usado por --job.</summary>
    [ObservableProperty]
    private string _id = string.Empty;

    /// <summary>Nome da tarefa.</summary>
    [ObservableProperty]
    private string _name = string.Empty;

    /// <summary>Indica se a tarefa entra na execução sem --job.</summary>
    [ObservableProperty]
    private bool _isEnabled;

    /// <summary>Tipo selecionado no combo.</summary>
    [ObservableProperty]
    private EnumOption<BackupJobType> _selectedType = FieldOptions.JobTypes[0];

    /// <summary>Preferência de ZIP.</summary>
    [ObservableProperty]
    private bool _compressToZip = true;

    /// <summary>Mantém o arquivo em staging depois do envio.</summary>
    [ObservableProperty]
    private bool _keepLocalCopy;

    /// <summary>Coloca senha no ZIP antes de enviar.</summary>
    [ObservableProperty]
    private bool _encryptZip;

    /// <summary>Senha do ZIP.</summary>
    [ObservableProperty]
    private string _zipPassword = string.Empty;

    /// <summary>Repetição da senha, contra erro de digitação.</summary>
    [ObservableProperty]
    private string _zipPasswordConfirm = string.Empty;

    /// <summary>Mostra a senha digitada.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ZipPasswordMask))]
    private bool _showZipPassword;

    /// <summary>Caractere que esconde a senha.</summary>
    public char ZipPasswordMask => ShowZipPassword ? '\0' : '•';

    /// <summary>Tempo e espaço da última execução neste computador.</summary>
    [ObservableProperty]
    private string _lastRunText = string.Empty;

    /// <summary>Quantidade de backups mantidos no Drive.</summary>
    [ObservableProperty]
    private decimal? _retentionCount = 7;

    /// <summary>Motor escolhido no combo.</summary>
    [ObservableProperty]
    private EngineOption? _selectedEngine;

    /// <summary>Chave do motor gravada no JSON.</summary>
    [ObservableProperty]
    private string _engineKey = "postgres";

    /// <summary>Host do banco.</summary>
    [ObservableProperty]
    private string _host = "localhost";

    /// <summary>Porta do banco.</summary>
    [ObservableProperty]
    private decimal? _port = 5432;

    /// <summary>Nome antigo, espelhado no primeiro banco marcado.</summary>
    [ObservableProperty]
    private string _databaseName = string.Empty;

    /// <summary>Descobre todos os bancos na hora do backup.</summary>
    [ObservableProperty]
    private bool _backupAllDatabases;

    /// <summary>Nome digitado quando o servidor não responde.</summary>
    [ObservableProperty]
    private string _customDatabaseName = string.Empty;

    /// <summary>Usuário do banco.</summary>
    [ObservableProperty]
    private string _username = string.Empty;

    /// <summary>Senha do banco. Não entra na prévia nem no log.</summary>
    [ObservableProperty]
    private string _password = string.Empty;

    /// <summary>Argumentos extras.</summary>
    [ObservableProperty]
    private string _extraArgs = string.Empty;

    /// <summary>Caminhos de origem da tarefa de arquivos.</summary>
    public ObservableCollection<SourcePathItem> SourcePaths { get; } = [];

    /// <summary>Bancos conhecidos desta tarefa, marcados ou não.</summary>
    public ObservableCollection<DatabaseChoice> DatabaseChoices { get; } = [];

    /// <summary>Motores disponíveis para o combo.</summary>
    public IReadOnlyList<EngineOption> Engines { get; private set; } = [];

    /// <summary>Opções de tipo para o combo.</summary>
    public IReadOnlyList<EnumOption<BackupJobType>> TypeOptions => FieldOptions.JobTypes;

    /// <summary>Dispara só esta tarefa. O pai liga o comando depois de criar o item.</summary>
    public IAsyncRelayCommand RunCommand { get; private set; }

    /// <summary>Cria a tarefa com o comando de execução ainda vazio.</summary>
    public BackupJobItemViewModel()
    {
        RunCommand = new AsyncRelayCommand(() => _run?.Invoke(this) ?? Task.CompletedTask);
    }

    /// <summary>Verdadeiro quando a tarefa é de banco.</summary>
    public bool IsDatabaseJob => SelectedType.Value == BackupJobType.Database;

    /// <summary>Verdadeiro quando a tarefa é de arquivos.</summary>
    public bool IsFileJob => SelectedType.Value == BackupJobType.FilesAndFolders;

    /// <summary>Rótulo curto do tipo.</summary>
    public string TypeLabel => IsDatabaseJob ? "Banco" : "Arquivos";

    /// <summary>A lista de bancos aceita marcação.</summary>
    public bool CanSelectDatabases => !BackupAllDatabases;

    /// <summary>Opacidade da lista quando o backup de todos está ligado.</summary>
    public double DatabaseListOpacity => BackupAllDatabases ? 0.45 : 1;

    /// <summary>Comando resolvido, com a senha mascarada.</summary>
    public string CommandPreview => DatabaseCommandPreview.Build(
        SelectedEngine?.CommandTemplate,
        Host,
        Port?.ToString("0", CultureInfo.InvariantCulture),
        DatabaseName,
        Username,
        Password,
        ExtraArgs,
        BackupAllDatabases,
        SelectedDatabaseNames());

    /// <summary>Liga o botão Executar desta linha.</summary>
    public void BindRun(Func<BackupJobItemViewModel, Task> run)
    {
        ArgumentNullException.ThrowIfNull(run);
        _run = run;
    }

    /// <summary>Acrescenta um caminho, sem repetir o mesmo texto.</summary>
    public void AddPath(string path)
    {
        if (string.IsNullOrWhiteSpace(path))
            return;

        var trimmed = path.Trim();
        if (SourcePaths.Any(item => string.Equals(item.Path, trimmed, PathComparison)))
            return;

        SourcePaths.Add(new SourcePathItem(trimmed, this));
    }

    /// <summary>Monta a conexão usada para listar os bancos, sem a seleção.</summary>
    public DatabaseConfig ToConnectionConfig()
    {
        return new DatabaseConfig
        {
            EngineKey = EngineKey?.Trim() ?? string.Empty,
            Host = Host?.Trim() ?? string.Empty,
            Port = Port is decimal port ? (int)port : 0,
            Username = Username?.Trim() ?? string.Empty,
            Password = Password ?? string.Empty,
            ExtraArgs = ExtraArgs?.Trim() ?? string.Empty
        };
    }

    /// <summary>Inclui um banco marcado, sem repetir o nome.</summary>
    public void AddDatabase(string name)
    {
        var trimmed = name?.Trim() ?? string.Empty;
        if (trimmed.Length == 0)
            return;

        if (DatabaseChoices.Any(choice => choice.Name.Equals(trimmed, StringComparison.OrdinalIgnoreCase)))
            return;

        DatabaseChoices.Add(new DatabaseChoice(trimmed, isSelected: true, isEnabled: CanSelectDatabases, NotifyDatabasesChanged));
        SyncLegacyName();
        NotifyDatabasesChanged();
    }

    /// <summary>Acrescenta bancos descobertos e mantém os que já estavam marcados.</summary>
    public void MergeDiscoveredDatabases(IReadOnlyList<string> names)
    {
        foreach (var name in names)
        {
            var trimmed = name?.Trim() ?? string.Empty;
            if (trimmed.Length == 0)
                continue;

            if (DatabaseChoices.Any(choice => choice.Name.Equals(trimmed, StringComparison.OrdinalIgnoreCase)))
                continue;

            DatabaseChoices.Add(new DatabaseChoice(trimmed, isSelected: false, isEnabled: CanSelectDatabases, NotifyDatabasesChanged));
        }

        NotifyDatabasesChanged();
    }

    /// <summary>Marca ou desmarca todos os bancos da lista.</summary>
    public void SetAllDatabases(bool selected)
    {
        foreach (var choice in DatabaseChoices)
            choice.IsSelected = selected;

        SyncLegacyName();
        NotifyDatabasesChanged();
    }

    /// <summary>Atualiza o combo de motores e preserva a chave já gravada.</summary>
    public void SetEngines(IReadOnlyList<EngineOption> engines)
    {
        ArgumentNullException.ThrowIfNull(engines);

        // Cada tarefa tem as próprias opções: com a mesma instância em duas tarefas, trocar de tarefa
        // trocava a lista do combo sem avisar que a escolha mudou, e o campo ficava em branco.
        var list = engines.Select(engine => new EngineOption
        {
            Key = engine.Key,
            Label = engine.Label,
            CommandTemplate = engine.CommandTemplate
        }).ToList();
        if (!string.IsNullOrWhiteSpace(EngineKey)
            && list.All(engine => !engine.Key.Equals(EngineKey, StringComparison.OrdinalIgnoreCase)))
        {
            list.Insert(0, new EngineOption
            {
                Key = EngineKey,
                Label = EngineKey,
                CommandTemplate = string.Empty
            });
        }

        _applying = true;
        Engines = list;

        // A lista chega ao combo antes da escolha; na ordem inversa ele descarta um item que ainda não conhece.
        OnPropertyChanged(nameof(Engines));
        SelectedEngine = list.FirstOrDefault(engine => engine.Key.Equals(EngineKey, StringComparison.OrdinalIgnoreCase))
            ?? list.FirstOrDefault();
        _applying = false;
        OnPropertyChanged(nameof(CommandPreview));
    }

    /// <summary>Cria uma tarefa nova, desligada, ainda só na memória.</summary>
    public static BackupJobItemViewModel CreateNew()
    {
        return new BackupJobItemViewModel
        {
            Id = Guid.NewGuid().ToString("D"),
            Name = "Nova tarefa",
            IsEnabled = false,
            SelectedType = FieldOptions.ForJobType(BackupJobType.FilesAndFolders),
            CompressToZip = true,
            RetentionCount = 7
        };
    }

    /// <summary>Copia a tarefa com outro identificador.</summary>
    public BackupJobItemViewModel Duplicate()
    {
        var copy = new BackupJobItemViewModel
        {
            Id = Guid.NewGuid().ToString("D"),
            Name = string.IsNullOrWhiteSpace(Name) ? "Cópia" : Name.Trim() + " (cópia)",
            IsEnabled = IsEnabled,
            SelectedType = SelectedType,
            CompressToZip = CompressToZip,
            KeepLocalCopy = KeepLocalCopy,
            EncryptZip = EncryptZip,
            ZipPassword = ZipPassword,
            ZipPasswordConfirm = ZipPasswordConfirm,
            RetentionCount = RetentionCount,
            EngineKey = EngineKey,
            Host = Host,
            Port = Port,
            DatabaseName = DatabaseName,
            BackupAllDatabases = BackupAllDatabases,
            Username = Username,
            Password = Password,
            ExtraArgs = ExtraArgs
        };

        foreach (var path in SourcePaths)
            copy.AddPath(path.Path);

        foreach (var choice in DatabaseChoices)
        {
            if (choice.IsSelected)
                copy.AddDatabase(choice.Name);
            else
                copy.DatabaseChoices.Add(new DatabaseChoice(choice.Name, false, copy.CanSelectDatabases, copy.NotifyDatabasesChanged));
        }

        copy.SetEngines(Engines);
        return copy;
    }

    /// <summary>Reidrata a tarefa a partir do DTO carregado do disco.</summary>
    public static BackupJobItemViewModel FromDto(BackupJobDto dto)
    {
        var viewModel = new BackupJobItemViewModel
        {
            Id = dto.Id,
            Name = dto.Name,
            IsEnabled = dto.IsEnabled,
            SelectedType = FieldOptions.ForJobType(dto.Type),
            CompressToZip = dto.CompressToZip,
            KeepLocalCopy = dto.KeepLocalCopy,
            EncryptZip = dto.EncryptZip,
            ZipPassword = dto.ZipPassword,
            ZipPasswordConfirm = dto.ZipPassword,
            RetentionCount = dto.RetentionCount
        };

        foreach (var path in dto.SourcePaths ?? [])
            viewModel.AddPath(path);

        if (dto.DatabaseConfig is null)
            return viewModel;

        viewModel.EngineKey = dto.DatabaseConfig.EngineKey;
        viewModel.Host = dto.DatabaseConfig.Host;
        viewModel.Port = dto.DatabaseConfig.Port;
        viewModel.BackupAllDatabases = dto.DatabaseConfig.BackupAllDatabases;
        viewModel.DatabaseName = dto.DatabaseConfig.DatabaseName;
        var selected = dto.DatabaseConfig.SelectedDatabases ?? [];
        if (selected.Count == 0 && !string.IsNullOrWhiteSpace(dto.DatabaseConfig.DatabaseName))
            selected = [dto.DatabaseConfig.DatabaseName];

        foreach (var name in selected)
            viewModel.AddDatabase(name);

        viewModel.Username = dto.DatabaseConfig.Username;
        viewModel.Password = dto.DatabaseConfig.Password;
        viewModel.ExtraArgs = dto.DatabaseConfig.ExtraArgs;
        return viewModel;
    }

    /// <summary>
    /// Monta o DTO. Devolve a mensagem quando um número não pode ser gravado.
    /// </summary>
    public bool TryCreateDto(out BackupJobDto dto, out string? error)
    {
        if (RetentionCount is not decimal retention || retention < 0 || retention != decimal.Truncate(retention))
        {
            dto = new BackupJobDto();
            error = $"A retenção da tarefa '{DisplayName()}' precisa ser um número inteiro a partir de zero.";
            return false;
        }

        if (EncryptZip)
        {
            var problem = ZipPasswordRules.Validate(ZipPassword);
            if (problem.Length == 0 && !string.Equals(ZipPassword, ZipPasswordConfirm, StringComparison.Ordinal))
                problem = "As duas senhas do ZIP estão diferentes.";
            if (problem.Length > 0)
            {
                dto = new BackupJobDto();
                error = $"Tarefa '{DisplayName()}': {problem}";
                return false;
            }
        }

        DatabaseConfigDto? database = null;
        if (IsDatabaseJob)
        {
            if (Port is not decimal port || port < 1 || port > 65535 || port != decimal.Truncate(port))
            {
                dto = new BackupJobDto();
                error = $"A porta da tarefa '{DisplayName()}' precisa ser um inteiro entre 1 e 65535.";
                return false;
            }

            var selectedDatabases = SelectedDatabaseNames();
            database = new DatabaseConfigDto
            {
                EngineKey = EngineKey.Trim(),
                Host = Host.Trim(),
                Port = (int)port,
                DatabaseName = selectedDatabases.FirstOrDefault() ?? string.Empty,
                BackupAllDatabases = BackupAllDatabases,
                SelectedDatabases = selectedDatabases,
                Username = Username.Trim(),
                Password = Password,
                ExtraArgs = ExtraArgs.Trim()
            };
        }

        dto = new BackupJobDto
        {
            Id = Id.Trim(),
            Name = Name.Trim(),
            IsEnabled = IsEnabled,
            Type = SelectedType.Value,
            SourcePaths = SourcePaths
                .Select(item => item.Path.Trim())
                .Where(path => path.Length > 0)
                .Distinct(PathComparer)
                .ToList(),
            DatabaseConfig = database,
            CompressToZip = CompressToZip,
            KeepLocalCopy = KeepLocalCopy,
            EncryptZip = EncryptZip,
            ZipPassword = ZipPassword,
            RetentionCount = (int)retention
        };
        error = null;
        return true;
    }

    partial void OnSelectedTypeChanged(EnumOption<BackupJobType> value)
    {
        OnPropertyChanged(nameof(IsDatabaseJob));
        OnPropertyChanged(nameof(IsFileJob));
        OnPropertyChanged(nameof(TypeLabel));
    }

    partial void OnSelectedEngineChanged(EngineOption? value)
    {
        if (value is null || _applying)
            return;

        var previousKey = EngineKey;
        var previousPort = Port;
        EngineKey = value.Key;
        if (DefaultPort(previousKey) is int oldDefault
            && previousPort == oldDefault
            && DefaultPort(value.Key) is int newDefault)
        {
            Port = newDefault;
        }

        OnPropertyChanged(nameof(CommandPreview));
    }

    partial void OnHostChanged(string value) => OnPropertyChanged(nameof(CommandPreview));

    partial void OnPortChanged(decimal? value) => OnPropertyChanged(nameof(CommandPreview));

    partial void OnDatabaseNameChanged(string value) => OnPropertyChanged(nameof(CommandPreview));

    partial void OnUsernameChanged(string value) => OnPropertyChanged(nameof(CommandPreview));

    partial void OnPasswordChanged(string value) => OnPropertyChanged(nameof(CommandPreview));

    partial void OnExtraArgsChanged(string value) => OnPropertyChanged(nameof(CommandPreview));

    partial void OnBackupAllDatabasesChanged(bool value)
    {
        foreach (var choice in DatabaseChoices)
            choice.IsEnabled = !value;

        OnPropertyChanged(nameof(CanSelectDatabases));
        OnPropertyChanged(nameof(DatabaseListOpacity));
        OnPropertyChanged(nameof(CommandPreview));
    }

    private List<string> SelectedDatabaseNames()
    {
        return DatabaseChoices.Where(choice => choice.IsSelected).Select(choice => choice.Name).ToList();
    }

    private void SyncLegacyName()
    {
        DatabaseName = SelectedDatabaseNames().FirstOrDefault() ?? string.Empty;
    }

    private void NotifyDatabasesChanged()
    {
        SyncLegacyName();
        OnPropertyChanged(nameof(CommandPreview));
    }

    private string DisplayName()
    {
        return string.IsNullOrWhiteSpace(Name) ? Id : Name.Trim();
    }

    private static int? DefaultPort(string? key)
    {
        return key?.Trim().ToLowerInvariant() switch
        {
            "postgres" or "postgresql" => 5432,
            "mysql" or "mariadb" => 3306,
            _ => null
        };
    }

    private static StringComparison PathComparison => OperatingSystem.IsWindows()
        ? StringComparison.OrdinalIgnoreCase
        : StringComparison.Ordinal;

    private static IEqualityComparer<string> PathComparer => OperatingSystem.IsWindows()
        ? StringComparer.OrdinalIgnoreCase
        : StringComparer.Ordinal;
}
