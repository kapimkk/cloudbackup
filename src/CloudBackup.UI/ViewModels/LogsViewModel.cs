using System.Text;
using CloudBackup.Domain.Abstractions;
using CloudBackup.Infrastructure.Portability;
using CloudBackup.UI.Services;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace CloudBackup.UI.ViewModels;

/// <summary>
/// Log do dia e os modelos de banco, sem reiniciar a aplicação.
/// </summary>
public partial class LogsViewModel : ObservableObject
{
    private const int MaxLogChars = 200_000;

    private readonly ILoggerService _logger;
    private readonly PortablePaths _paths;
    private readonly IDesktopInteraction _desktop;
    private readonly EngineCatalog _catalog;
    private readonly UiActivity _activity;

    /// <summary>Cria o módulo de registros.</summary>
    public LogsViewModel(
        ILoggerService logger,
        PortablePaths paths,
        IDesktopInteraction desktop,
        EngineCatalog catalog,
        UiActivity activity)
    {
        _logger = logger;
        _paths = paths;
        _desktop = desktop;
        _catalog = catalog;
        _activity = activity;
    }

    /// <summary>Catálogo compartilhado com o formulário de tarefas.</summary>
    public EngineCatalog Catalog => _catalog;

    /// <summary>Caminho do log diário.</summary>
    [ObservableProperty]
    private string _dailyLogFilePath = string.Empty;

    /// <summary>Caminho do log estável.</summary>
    [ObservableProperty]
    private string _stableLogFilePath = string.Empty;

    /// <summary>Texto do log do dia.</summary>
    [ObservableProperty]
    private string _logContent = "Abra esta seção para ler o log do dia.";

    /// <summary>Muda quando o texto do log é substituído, para a tela rolar até o fim.</summary>
    [ObservableProperty]
    private int _logRevision;

    /// <summary>Relê o final do log diário.</summary>
    [RelayCommand]
    public async Task RefreshLogsAsync()
    {
        DailyLogFilePath = _logger.DailyLogFilePath;
        StableLogFilePath = _logger.StableLogFilePath;

        try
        {
            if (!File.Exists(DailyLogFilePath))
            {
                LogContent = "O arquivo de log de hoje ainda não existe.";
                return;
            }

            LogContent = await ReadTailAsync(DailyLogFilePath);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            LogContent = "Não foi possível ler o log: " + exception.Message;
        }
        finally
        {
            LogRevision++;
        }
    }

    /// <summary>Relê db_commands.json e avisa as tarefas.</summary>
    [RelayCommand]
    private async Task ReloadTemplatesAsync()
    {
        await _catalog.ReloadAsync();
        if (string.IsNullOrWhiteSpace(_catalog.Error))
            _activity.Success("Modelos de banco recarregados.");
        else
            _activity.Error(_catalog.Error);
    }

    /// <summary>Abre a pasta do executável no gerenciador de arquivos.</summary>
    [RelayCommand]
    private void OpenPortableFolder()
    {
        try
        {
            _desktop.OpenFolder(_paths.RootDirectory);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or PlatformNotSupportedException
            or System.ComponentModel.Win32Exception or CloudBackup.Domain.Exceptions.BackupExecutionException)
        {
            _activity.Error(exception.Message);
        }
    }

    partial void OnLogContentChanged(string value)
    {
        LogRevision++;
    }

    private static async Task<string> ReadTailAsync(string path)
    {
        await using var stream = new FileStream(
            path,
            FileMode.Open,
            FileAccess.Read,
            FileShare.ReadWrite);
        if (stream.Length == 0)
            return "O arquivo de log está vazio.";

        var truncated = stream.Length > MaxLogChars;
        if (truncated)
            stream.Seek(-MaxLogChars, SeekOrigin.End);

        using var reader = new StreamReader(stream, Encoding.UTF8, detectEncodingFromByteOrderMarks: true);
        var text = await reader.ReadToEndAsync();
        return truncated
            ? "Exibindo apenas o final do arquivo." + Environment.NewLine + text
            : text;
    }
}
