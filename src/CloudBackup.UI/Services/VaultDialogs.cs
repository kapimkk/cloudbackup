using Avalonia.Controls.ApplicationLifetimes;
using CloudBackup.Infrastructure.Portability;
using CloudBackup.Infrastructure.Security;
using CloudBackup.UI.ViewModels;
using CloudBackup.UI.Views;

namespace CloudBackup.UI.Services;

/// <summary>Abre a janela da senha mestra.</summary>
public interface IVaultDialogs
{
    /// <summary>Mostra a janela no modo indicado e devolve se terminou com sucesso.</summary>
    Task<bool> ShowAsync(VaultMode mode);
}

/// <summary>Janela real do Avalonia sobre a janela principal.</summary>
public sealed class VaultDialogs(SecretVault vault, PortablePaths paths, IDesktopInteraction desktop) : IVaultDialogs
{
    /// <inheritdoc />
    public Task<bool> ShowAsync(VaultMode mode)
    {
        if (Avalonia.Application.Current?.ApplicationLifetime is not IClassicDesktopStyleApplicationLifetime { MainWindow: { } owner })
            return Task.FromResult(false);

        var window = new VaultWindow(new VaultViewModel(vault, paths, desktop, mode));
        return window.ShowForAsync(owner);
    }

    /// <summary>
    /// Na abertura: cria a senha mestra (primeira vez) ou desbloqueia este computador. Falso quando o
    /// usuário preferiu fechar o programa.
    /// </summary>
    public async Task<bool> EnsureUnlockedAsync()
    {
        if (vault.IsUnlocked)
        {
            // Dados antigos que ainda estejam em texto são cifrados a cada abertura.
            await Task.Run(() => VaultMigration.EncryptPortableSecrets(paths, vault));
            return true;
        }

        bool exists;
        try
        {
            exists = vault.Exists;
            if (exists && vault.TryUnlockFromMachine())
                return true;
        }
        catch (CloudBackup.Domain.Exceptions.BackupExecutionException exception)
        {
            await desktop.ChooseAsync("Cofre danificado", exception.Message + " Restaure a pasta de uma cópia, ou use Esqueci a senha mestra.", ["Entendi"]);
            exists = true;
        }

        return await ShowAsync(exists ? VaultMode.Unlock : VaultMode.Create);
    }
}
