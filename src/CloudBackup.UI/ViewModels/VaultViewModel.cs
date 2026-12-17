using CloudBackup.Domain.Exceptions;
using CloudBackup.Infrastructure.Portability;
using CloudBackup.Infrastructure.Security;
using CloudBackup.UI.Services;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace CloudBackup.UI.ViewModels;

/// <summary>O que a janela do cofre está fazendo.</summary>
public enum VaultMode
{
    /// <summary>Primeira vez: criar a senha mestra e cifrar os dados.</summary>
    Create,

    /// <summary>Computador ainda não desbloqueado: digitar a senha mestra.</summary>
    Unlock,

    /// <summary>Trocar a senha mestra.</summary>
    ChangePassword
}

/// <summary>
/// Janela da senha mestra: cria o cofre, desbloqueia este computador, troca a senha ou recomeça
/// quando a senha foi esquecida.
/// </summary>
public partial class VaultViewModel : ObservableObject
{
    private readonly SecretVault _vault;
    private readonly PortablePaths _paths;
    private readonly IDesktopInteraction _desktop;

    /// <summary>Cria a janela no modo indicado.</summary>
    public VaultViewModel(SecretVault vault, PortablePaths paths, IDesktopInteraction desktop, VaultMode mode)
    {
        _vault = vault;
        _paths = paths;
        _desktop = desktop;
        _mode = mode;
    }

    /// <summary>A janela terminou com sucesso.</summary>
    public event EventHandler<bool>? Finished;

    /// <summary>Modo atual.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(Title), nameof(Explanation), nameof(PrimaryText), nameof(IsCreate), nameof(IsUnlock),
        nameof(IsChange), nameof(AsksConfirmation), nameof(CancelText), nameof(PasswordLabel))]
    private VaultMode _mode;

    /// <summary>Senha mestra (nova, ou a digitada para desbloquear).</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(StrengthText))]
    [NotifyCanExecuteChangedFor(nameof(SubmitCommand))]
    private string _password = string.Empty;

    /// <summary>Confirmação da senha nova.</summary>
    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(SubmitCommand))]
    private string _confirmation = string.Empty;

    /// <summary>Senha atual, ao trocar.</summary>
    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(SubmitCommand))]
    private string _currentPassword = string.Empty;

    /// <summary>Problema a mostrar em vermelho.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasError))]
    private string _error = string.Empty;

    /// <summary>Derivando a chave (leva menos de um segundo).</summary>
    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(SubmitCommand), nameof(ForgotCommand), nameof(CancelCommand))]
    private bool _isBusy;

    /// <summary>Há erro.</summary>
    public bool HasError => Error.Length > 0;

    /// <summary>Criando.</summary>
    public bool IsCreate => Mode == VaultMode.Create;

    /// <summary>Desbloqueando.</summary>
    public bool IsUnlock => Mode == VaultMode.Unlock;

    /// <summary>Trocando a senha.</summary>
    public bool IsChange => Mode == VaultMode.ChangePassword;

    /// <summary>Pede a confirmação da senha nova.</summary>
    public bool AsksConfirmation => Mode != VaultMode.Unlock;

    /// <summary>Título.</summary>
    public string Title => Mode switch
    {
        VaultMode.Create => "Proteja seus dados com uma senha mestra",
        VaultMode.Unlock => "Desbloquear neste computador",
        _ => "Trocar a senha mestra"
    };

    /// <summary>Texto de explicação.</summary>
    public string Explanation => Mode switch
    {
        VaultMode.Create =>
            "A autorização do Google, as credenciais e as senhas de banco desta pasta vão ficar cifradas (AES-256). "
            + "Sem a senha mestra ninguém consegue usá-las, nem copiando a pasta.\n\n"
            + "Ela é pedida só uma vez em cada computador: depois o Windows guarda o desbloqueio deste usuário e o backup agendado roda sozinho.\n\n"
            + "Guarde-a bem. Se esquecer, dá para recomeçar, mas será preciso autorizar o Google e digitar as senhas de banco de novo.",
        VaultMode.Unlock =>
            "Os dados desta pasta estão protegidos por senha mestra e este computador (ou usuário do Windows) ainda não foi desbloqueado.\n\n"
            + "Digite a senha mestra uma vez. Depois o backup agendado roda sozinho aqui.",
        _ => "Digite a senha atual e a nova. Os computadores já desbloqueados continuam funcionando."
    };

    /// <summary>Rótulo do campo principal.</summary>
    public string PasswordLabel => Mode == VaultMode.Unlock ? "Senha mestra" : "Senha mestra nova";

    /// <summary>Botão principal.</summary>
    public string PrimaryText => Mode switch
    {
        VaultMode.Create => "Criar senha mestra e proteger",
        VaultMode.Unlock => "Desbloquear",
        _ => "Trocar senha"
    };

    /// <summary>Botão de saída.</summary>
    public string CancelText => Mode == VaultMode.ChangePassword ? "Cancelar" : "Fechar o programa";

    /// <summary>Dica de força da senha nova.</summary>
    public string StrengthText
    {
        get
        {
            if (Mode == VaultMode.Unlock || Password.Length == 0)
                return string.Empty;

            if (Password.Length < SecretVault.MinimumPasswordLength)
                return $"Faltam {SecretVault.MinimumPasswordLength - Password.Length} caracteres.";

            var kinds = new[] { Password.Any(char.IsLower), Password.Any(char.IsUpper), Password.Any(char.IsDigit), Password.Any(ch => !char.IsLetterOrDigit(ch)) }
                .Count(present => present);
            return Password.Length >= 16 || (Password.Length >= 12 && kinds >= 3)
                ? "Senha forte."
                : "Senha aceitável. Mais longa (uma frase) fica mais forte.";
        }
    }

    private bool CanSubmit() =>
        !IsBusy && Password.Length > 0 && (Mode != VaultMode.ChangePassword || CurrentPassword.Length > 0);

    /// <summary>Executa o modo atual.</summary>
    [RelayCommand(CanExecute = nameof(CanSubmit))]
    private async Task SubmitAsync()
    {
        Error = string.Empty;
        if (Mode != VaultMode.Unlock)
        {
            var problem = SecretVault.ValidateNewPassword(Password, Confirmation);
            if (problem.Length > 0)
            {
                Error = problem;
                return;
            }
        }

        IsBusy = true;
        try
        {
            switch (Mode)
            {
                case VaultMode.Create:
                    await Task.Run(() =>
                    {
                        _vault.Create(Password);
                        VaultMigration.EncryptPortableSecrets(_paths, _vault);
                    });
                    break;

                case VaultMode.Unlock:
                    var opened = await Task.Run(() => _vault.Unlock(Password));
                    if (!opened)
                    {
                        Error = "Senha mestra errada. Confira o Caps Lock e tente de novo.";
                        Password = string.Empty;
                        return;
                    }

                    await Task.Run(() => VaultMigration.EncryptPortableSecrets(_paths, _vault));
                    break;

                default:
                    await Task.Run(() => _vault.ChangePassword(CurrentPassword, Password));
                    break;
            }

            ClearSecrets();
            Finished?.Invoke(this, true);
        }
        catch (Exception exception) when (exception is BackupExecutionException or IOException or UnauthorizedAccessException)
        {
            Error = exception.Message;
        }
        finally
        {
            IsBusy = false;
        }
    }

    /// <summary>Esqueceu a senha mestra: apaga os dados protegidos e volta para criar uma senha nova.</summary>
    [RelayCommand(CanExecute = nameof(CanLeave))]
    private async Task ForgotAsync()
    {
        var choice = await _desktop.ChooseAsync(
            "Esqueci a senha mestra",
            "Sem a senha mestra os dados protegidos não podem ser abertos por ninguém. Para recomeçar, o programa apaga desta pasta "
            + "a autorização do Google, as credenciais protegidas e as senhas de banco.\n\n"
            + "Os backups já enviados ao Drive, as tarefas e o agendamento NÃO são apagados. Depois crie uma senha mestra nova, "
            + "autorize o Google em 1. Google Drive e digite as senhas de banco de novo.",
            ["Apagar e criar senha nova", "Voltar"]);
        if (choice != 0)
            return;

        try
        {
            VaultMigration.DeleteEncryptedSecrets(_paths);
            _vault.Reset();
            if (File.Exists(_paths.PasswordKeyFilePath))
                File.Delete(_paths.PasswordKeyFilePath);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or BackupExecutionException)
        {
            Error = "Não foi possível apagar os dados protegidos: " + exception.Message;
            return;
        }

        ClearSecrets();
        Error = string.Empty;
        Mode = VaultMode.Create;
    }

    private bool CanLeave() => !IsBusy;

    /// <summary>Fecha sem concluir.</summary>
    [RelayCommand(CanExecute = nameof(CanLeave))]
    private void Cancel()
    {
        ClearSecrets();
        Finished?.Invoke(this, false);
    }

    private void ClearSecrets()
    {
        Password = string.Empty;
        Confirmation = string.Empty;
        CurrentPassword = string.Empty;
    }
}
