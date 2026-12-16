using System.Collections.ObjectModel;
using System.ComponentModel;
using CloudBackup.Domain.Abstractions;
using CloudBackup.Domain.Database;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace CloudBackup.UI.ViewModels;

/// <summary>Um modelo de comando de banco editável na tela.</summary>
public partial class CommandTemplateEditor : ObservableObject
{
    /// <summary>Chave usada nas tarefas (postgres, mysql...).</summary>
    [ObservableProperty]
    private string _engineKey = string.Empty;

    /// <summary>Nome mostrado.</summary>
    [ObservableProperty]
    private string _displayName = string.Empty;

    /// <summary>Comando do dump.</summary>
    [ObservableProperty]
    private string _commandTemplate = string.Empty;

    /// <summary>Comando que lista os bancos.</summary>
    [ObservableProperty]
    private string _discoveryCommandTemplate = string.Empty;

    /// <summary>Extensão do arquivo gerado.</summary>
    [ObservableProperty]
    private string _defaultExtension = ".dump";

    /// <summary>A senha vai na linha de comando.</summary>
    [ObservableProperty]
    private bool _includesPasswordInArguments;

    /// <summary>Descrição livre.</summary>
    [ObservableProperty]
    private string _description = string.Empty;

    /// <summary>Variáveis de ambiente, uma por linha, NOME=valor.</summary>
    [ObservableProperty]
    private string _environmentText = string.Empty;

    /// <summary>Placeholders preservados do arquivo.</summary>
    public List<string> Placeholders { get; set; } = [];

    /// <summary>Título na lista.</summary>
    public string Headline => string.IsNullOrWhiteSpace(DisplayName) ? (string.IsNullOrWhiteSpace(EngineKey) ? "(novo modelo)" : EngineKey) : DisplayName;

    partial void OnDisplayNameChanged(string value) => OnPropertyChanged(nameof(Headline));

    partial void OnEngineKeyChanged(string value) => OnPropertyChanged(nameof(Headline));

    /// <summary>Cria a partir do modelo gravado.</summary>
    public static CommandTemplateEditor From(DbCommandTemplate template) => new()
    {
        EngineKey = template.EngineKey,
        DisplayName = template.DisplayName,
        CommandTemplate = template.CommandTemplate,
        DiscoveryCommandTemplate = template.DiscoveryCommandTemplate,
        DefaultExtension = template.DefaultExtension,
        IncludesPasswordInArguments = template.IncludesPasswordInArguments,
        Description = template.Description,
        EnvironmentText = string.Join(Environment.NewLine, (template.EnvironmentVariables ?? []).Select(variable => variable.Name + "=" + variable.ValueTemplate)),
        Placeholders = template.Placeholders?.ToList() ?? []
    };

    /// <summary>Monta o modelo para gravar.</summary>
    public DbCommandTemplate ToTemplate() => new()
    {
        EngineKey = EngineKey.Trim(),
        DisplayName = DisplayName.Trim(),
        CommandTemplate = CommandTemplate.Trim(),
        DiscoveryCommandTemplate = DiscoveryCommandTemplate.Trim(),
        DefaultExtension = NormalizeExtension(DefaultExtension),
        IncludesPasswordInArguments = IncludesPasswordInArguments,
        Description = Description.Trim(),
        EnvironmentVariables = ParseEnvironment(EnvironmentText),
        Placeholders = Placeholders.Count > 0 ? Placeholders : ["{host}", "{port}", "{user}", "{password}", "{database}", "{output}"]
    };

    /// <summary>Texto usado para saber se houve alteração.</summary>
    public string Snapshot() => string.Join("\u001f", EngineKey, DisplayName, CommandTemplate, DiscoveryCommandTemplate, DefaultExtension, IncludesPasswordInArguments, Description, EnvironmentText);

    /// <summary>Lê linhas NOME=valor.</summary>
    public static List<CommandEnvironmentVariable> ParseEnvironment(string text)
    {
        var list = new List<CommandEnvironmentVariable>();
        foreach (var raw in (text ?? string.Empty).Split(['\r', '\n'], StringSplitOptions.RemoveEmptyEntries))
        {
            var line = raw.Trim();
            var equals = line.IndexOf('=', StringComparison.Ordinal);
            if (equals <= 0)
                continue;

            list.Add(new CommandEnvironmentVariable { Name = line[..equals].Trim(), ValueTemplate = line[(equals + 1)..].Trim() });
        }

        return list;
    }

    private static string NormalizeExtension(string value)
    {
        var text = value?.Trim() ?? string.Empty;
        if (text.Length == 0)
            return ".dump";
        return text.StartsWith('.') ? text : "." + text;
    }
}

/// <summary>
/// Edição do db_commands.json pela tela.
/// </summary>
public partial class CommandTemplatesViewModel : ObservableObject, IUnsavedChanges
{
    private readonly IDbCommandTemplateProvider _templates;
    private readonly EngineCatalog _catalog;
    private readonly UiActivity _activity;
    private string _saved = string.Empty;

    /// <summary>Cria o editor.</summary>
    public CommandTemplatesViewModel(IDbCommandTemplateProvider templates, EngineCatalog catalog, UiActivity activity)
    {
        _templates = templates;
        _catalog = catalog;
        _activity = activity;
    }

    /// <summary>Modelos na tela.</summary>
    public ObservableCollection<CommandTemplateEditor> Items { get; } = [];

    /// <summary>Modelo aberto.</summary>
    [ObservableProperty]
    private CommandTemplateEditor? _selected;

    /// <summary>Há um modelo aberto.</summary>
    public bool HasSelected => Selected is not null;

    /// <inheritdoc />
    public string SectionName => "Modelos de comando de banco";

    /// <inheritdoc />
    public bool HasUnsavedChanges => _saved.Length > 0 && Snapshot() != _saved;

    partial void OnSelectedChanged(CommandTemplateEditor? value) => OnPropertyChanged(nameof(HasSelected));

    /// <summary>Lê o db_commands.json.</summary>
    public async Task LoadAsync()
    {
        try
        {
            var all = await _templates.GetAllAsync();
            Items.Clear();
            foreach (var template in all)
                Items.Add(CommandTemplateEditor.From(template));
            Selected = Items.FirstOrDefault();
            _saved = Snapshot();
        }
        catch (Exception exception)
        {
            _activity.Error("Não foi possível ler db_commands.json: " + exception.Message);
        }
    }

    /// <summary>Novo modelo em branco.</summary>
    [RelayCommand]
    private void Add()
    {
        var item = new CommandTemplateEditor
        {
            EngineKey = "novo",
            DisplayName = "Novo banco",
            CommandTemplate = "programa -h {host} -p {port} -U {user} -f \"{output}\" {database}",
            DefaultExtension = ".dump"
        };
        Items.Add(item);
        Selected = item;
    }

    /// <summary>Tira o modelo aberto.</summary>
    [RelayCommand]
    private void Remove()
    {
        if (Selected is null)
            return;

        var index = Items.IndexOf(Selected);
        Items.Remove(Selected);
        Selected = Items.Count == 0 ? null : Items[Math.Clamp(index, 0, Items.Count - 1)];
    }

    /// <summary>Grava o db_commands.json.</summary>
    [RelayCommand]
    private async Task SaveAsync() => await SaveChangesAsync();

    /// <summary>Volta ao que está gravado.</summary>
    [RelayCommand]
    private Task DiscardAsync() => LoadAsync();

    /// <inheritdoc />
    public async Task<bool> SaveChangesAsync()
    {
        var keys = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var item in Items)
        {
            if (string.IsNullOrWhiteSpace(item.EngineKey))
            {
                _activity.Error("Todo modelo precisa de uma chave (por exemplo, postgres).");
                return false;
            }

            if (!keys.Add(item.EngineKey.Trim()))
            {
                _activity.Error($"A chave '{item.EngineKey}' aparece em mais de um modelo.");
                return false;
            }

            if (string.IsNullOrWhiteSpace(item.CommandTemplate) || !item.CommandTemplate.Contains("{output}", StringComparison.Ordinal))
            {
                _activity.Error($"O comando do modelo '{item.Headline}' precisa existir e usar {{output}} para o arquivo gerado.");
                return false;
            }
        }

        try
        {
            await _templates.SaveAsync(Items.Select(item => item.ToTemplate()).ToList());
            await _catalog.ReloadAsync();
            _saved = Snapshot();
            _activity.Success("Modelos de comando gravados.");
            return true;
        }
        catch (Exception exception)
        {
            _activity.Error("Não foi possível gravar db_commands.json: " + exception.Message);
            return false;
        }
    }

    private string Snapshot() => string.Join("\u001e", Items.Select(item => item.Snapshot()));
}
