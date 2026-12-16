using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace CloudBackup.UI.ViewModels;

/// <summary>
/// Estado compartilhado da janela: execução em andamento e o aviso visível.
/// </summary>
public partial class UiActivity : ObservableObject
{
    /// <summary>Verdadeiro enquanto um backup, teste ou agendamento está em curso.</summary>
    [ObservableProperty]
    private bool _isRunning;

    /// <summary>Texto da barra de status.</summary>
    [ObservableProperty]
    private string _message = "Pronto.";

    /// <summary>Tom do aviso.</summary>
    [ObservableProperty]
    private NoticeKind _kind = NoticeKind.Info;

    /// <summary>O aviso é uma falha.</summary>
    public bool IsError => Kind == NoticeKind.Error;

    /// <summary>O aviso é um sucesso.</summary>
    public bool IsSuccess => Kind == NoticeKind.Success;

    /// <summary>Mostra a faixa colorida de sucesso ou erro.</summary>
    public bool ShowBanner => Kind is NoticeKind.Success or NoticeKind.Error;

    /// <summary>Mostra o texto neutro, inclusive durante uma execução.</summary>
    public bool ShowStatusLine => Kind == NoticeKind.Info;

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
            Info("Pronto.");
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
}
