using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace CloudBackup.UI.ViewModels;

/// <summary>
/// Estado compartilhado da janela: execução em andamento e o aviso visível.
/// </summary>
public partial class UiActivity : ObservableObject
{
    private const string Ready = "Pronto.";

    /// <summary>Verdadeiro enquanto um backup, teste ou agendamento está em curso.</summary>
    [ObservableProperty]
    private bool _isRunning;

    /// <summary>Texto da barra de status.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ShowStatusLine))]
    private string _message = Ready;

    /// <summary>Tom do aviso.</summary>
    [ObservableProperty]
    private NoticeKind _kind = NoticeKind.Info;

    /// <summary>O aviso é uma falha.</summary>
    public bool IsError => Kind == NoticeKind.Error;

    /// <summary>O aviso é um sucesso.</summary>
    public bool IsSuccess => Kind == NoticeKind.Success;

    /// <summary>Mostra a faixa colorida de sucesso ou erro.</summary>
    public bool ShowBanner => Kind is NoticeKind.Success or NoticeKind.Error;

    /// <summary>Mostra o texto neutro, inclusive durante uma execução. Parado não há o que mostrar.</summary>
    public bool ShowStatusLine => Kind == NoticeKind.Info && Message != Ready;

    /// <summary>A janela não está no meio de uma operação longa.</summary>
    public bool IsIdle => !IsRunning;

    /// <summary>Informa um estado neutro.</summary>
    public void Info(string message)
    {
        Kind = NoticeKind.Info;
        Message = message;
    }

    /// <summary>Informa um sucesso.</summary>
    public void Success(string message)
    {
        Kind = NoticeKind.Success;
        Message = message;
    }

    /// <summary>Informa uma falha.</summary>
    public void Error(string message)
    {
        Kind = NoticeKind.Error;
        Message = message;
    }

    /// <summary>Fecha a faixa de sucesso ou erro.</summary>
    [RelayCommand]
    private void Dismiss()
    {
        if (!IsRunning)
            Info(Ready);
    }

    /// <summary>Atualiza o texto sem trocar o tom, para o andamento do backup.</summary>
    public void Progress(string message)
    {
        Message = message;
    }

    partial void OnKindChanged(NoticeKind value)
    {
        OnPropertyChanged(nameof(IsError));
        OnPropertyChanged(nameof(IsSuccess));
        OnPropertyChanged(nameof(ShowBanner));
        OnPropertyChanged(nameof(ShowStatusLine));
    }

    partial void OnIsRunningChanged(bool value)
    {
        OnPropertyChanged(nameof(IsIdle));
    }

    private CancellationTokenSource? _cancellation;

    /// <summary>A operação atual pode ser cancelada pelo botão Cancelar da janela.</summary>
    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(CancelCommand))]
    private bool _canCancel;

    /// <summary>A última operação cancelável foi interrompida pelo usuário (e não pelo tempo limite).</summary>
    public bool CancelledByUser { get; private set; }

    /// <summary>
    /// Começa uma operação que o usuário pode cancelar. Com <paramref name="timeout"/>, ela também é
    /// cancelada sozinha, para a janela nunca ficar presa esperando (ex.: login no navegador abandonado).
    /// </summary>
    public CancellationToken BeginCancellable(TimeSpan? timeout = null)
    {
        _cancellation?.Dispose();
        _cancellation = new CancellationTokenSource();
        if (timeout is { } limit)
            _cancellation.CancelAfter(limit);
        CancelledByUser = false;
        CanCancel = true;
        return _cancellation.Token;
    }

    /// <summary>Termina a operação cancelável.</summary>
    public void EndCancellable()
    {
        CanCancel = false;
        _cancellation?.Dispose();
        _cancellation = null;
    }

    /// <summary>Interrompe a operação atual.</summary>
    [RelayCommand(CanExecute = nameof(CanCancel))]
    private void Cancel()
    {
        CancelledByUser = true;
        Info("Cancelando...");
        _cancellation?.Cancel();
    }
}
