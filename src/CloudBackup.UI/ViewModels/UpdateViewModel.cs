using System.Diagnostics;
using CloudBackup.Infrastructure.Updates;
using CloudBackup.UI.Services;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace CloudBackup.UI.ViewModels;

/// <summary>
/// Tela "Atualizar sistema": consulta a última release no GitHub, baixa, confere e aplica.
/// </summary>
public sealed partial class UpdateViewModel : ObservableObject
{
    private readonly UpdateService _updates;
    private readonly IDesktopInteraction _desktop;
    private readonly UiActivity _activity;
    private UpdateCheckResult? _lastCheck;

    /// <summary>Cria a tela.</summary>
    public UpdateViewModel(UpdateService updates, IDesktopInteraction desktop, UiActivity activity)
    {
        _updates = updates;
        _desktop = desktop;
        _activity = activity;
    }

    /// <summary>Pede ao app para fechar antes da troca de arquivos; devolve false se o usuário cancelar.</summary>
    public Func<Task<bool>>? ConfirmCloseAsync { get; set; }

    /// <summary>Versão em uso.</summary>
    public string CurrentVersion { get; } = UpdateService.CurrentVersion.ToString(3);

    /// <summary>Sistema deste pacote.</summary>
    public string RuntimeId { get; } = UpdateService.RuntimeId;

    /// <summary>Endereço das versões publicadas.</summary>
    public string ReleasesPage => UpdateService.ReleasesPage;

    /// <summary>Resultado da última consulta.</summary>
    [ObservableProperty]
    private string _status = "Clique em Procurar atualização para consultar o GitHub.";

    /// <summary>Última versão publicada.</summary>
    [ObservableProperty]
    private string? _latestVersion;

    /// <summary>Data de publicação.</summary>
    [ObservableProperty]
    private string? _publishedAt;

    /// <summary>O que mudou.</summary>
    [ObservableProperty]
    private string? _releaseNotes;

    /// <summary>Há versão nova para instalar.</summary>
    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(UpdateNowCommand))]
    private bool _isUpdateAvailable;

    /// <summary>Consultando ou baixando.</summary>
    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(UpdateNowCommand))]
    [NotifyCanExecuteChangedFor(nameof(CheckCommand))]
    [NotifyPropertyChangedFor(nameof(IsIdle))]
    private bool _isBusy;

    /// <summary>Baixando o pacote.</summary>
    [ObservableProperty]
    private bool _isDownloading;

    /// <summary>Progresso do download, 0 a 100.</summary>
    [ObservableProperty]
    private double _downloadProgress;

    /// <summary>Livre para agir.</summary>
    public bool IsIdle => !IsBusy;

    /// <summary>Há notas para mostrar.</summary>
    public bool HasNotes => !string.IsNullOrWhiteSpace(ReleaseNotes);

    /// <summary>Avisa a barra lateral quando há versão nova.</summary>
    public event EventHandler<bool>? AvailabilityChanged;

    partial void OnReleaseNotesChanged(string? value) => OnPropertyChanged(nameof(HasNotes));

    partial void OnIsUpdateAvailableChanged(bool value) => AvailabilityChanged?.Invoke(this, value);

    /// <summary>Consulta ao abrir o app; erros ficam só nesta tela.</summary>
    public async Task CheckInBackgroundAsync()
    {
        try
        {
            await RunCheckAsync();
            if (IsUpdateAvailable)
                _activity.Info($"Nova versão {LatestVersion} disponível. Abra Sistema > Atualizar sistema.");
        }
        catch (Exception exception)
        {
            Status = "Não foi possível consultar o GitHub agora: " + exception.Message;
        }
    }

    /// <summary>Mostra que a atualização anterior terminou.</summary>
    public void AnnounceFinishedUpdate()
    {
        var version = _updates.ConsumeUpdatedMarker();
        if (version is not null)
            _activity.Success($"CloudBackup atualizado para a versão {version}. Suas configurações foram mantidas.");
    }

    [RelayCommand(CanExecute = nameof(IsIdle))]
    private async Task CheckAsync()
    {
        try
        {
            await RunCheckAsync();
        }
        catch (Exception exception)
        {
            Status = exception.Message;
            _activity.Error(exception.Message);
        }
    }

    private bool CanUpdate() => IsUpdateAvailable && !IsBusy && !_activity.IsRunning;

    [RelayCommand(CanExecute = nameof(CanUpdate))]
    private async Task UpdateNowAsync()
    {
        if (_lastCheck is null || !_lastCheck.IsUpdateAvailable)
            return;

        if (_activity.IsRunning)
        {
            _activity.Error("Espere o backup em andamento terminar antes de atualizar.");
            return;
        }

        var choice = await _desktop.ChooseAsync(
            "Atualizar o CloudBackup",
            $"A versão {LatestVersion} será baixada do GitHub e conferida. Depois o programa fecha, troca os arquivos e abre de novo sozinho.\n\n"
            + "Suas configurações, contas, backups e logs não são alterados. Os agendamentos continuam funcionando.",
            ["Atualizar agora", "Cancelar"]);
        if (choice != 0)
            return;

        IsBusy = true;
        IsDownloading = true;
        DownloadProgress = 0;
        try
        {
            Status = "Baixando a versão " + LatestVersion + "...";
            var progress = new Progress<double>(value => DownloadProgress = value * 100);
            var staged = await _updates.DownloadAsync(_lastCheck, progress);
            Status = "Pacote conferido. Fechando para instalar...";

            if (ConfirmCloseAsync is not null && !await ConfirmCloseAsync())
            {
                Status = "Atualização baixada, mas o programa não foi fechado. Clique em Atualizar agora quando quiser instalar.";
                return;
            }

            _updates.StartApply(staged);
            _desktop.CloseMainWindow();
        }
        catch (Exception exception)
        {
            Status = "A atualização não foi feita: " + exception.Message;
            _activity.Error(Status);
        }
        finally
        {
            IsDownloading = false;
            IsBusy = false;
        }
    }

    [RelayCommand]
    private void OpenReleases()
    {
        try
        {
            Process.Start(new ProcessStartInfo(ReleasesPage) { UseShellExecute = true });
        }
        catch (Exception exception)
        {
            _activity.Error("Não foi possível abrir o navegador: " + exception.Message);
        }
    }

    private async Task RunCheckAsync()
    {
        IsBusy = true;
        Status = "Consultando o GitHub...";
        try
        {
            var result = await _updates.CheckAsync();
            _lastCheck = result;
            LatestVersion = result.Latest?.Version.ToString(3);
            PublishedAt = result.Latest?.PublishedAt?.ToLocalTime().ToString("dd/MM/yyyy 'às' HH:mm");
            ReleaseNotes = result.Latest?.Notes;
            IsUpdateAvailable = result.IsUpdateAvailable;
            Status = result.Message;
        }
        finally
        {
            IsBusy = false;
        }
    }
}
