using CloudBackup.Infrastructure.Security;
using CloudBackup.Tests.Support;
using CloudBackup.UI.Services;
using CloudBackup.UI.ViewModels;

namespace CloudBackup.Tests.UI;

public sealed class VaultViewModelTests : TempWorkspace
{
    private SecretVault NewVault(string machine = "a") =>
        new(Paths.CredentialsDirectory, new MachineKeyStore(Path.Combine(Root, "maquina-" + machine)), 2_000);

    [Fact]
    public async Task Creating_requires_matching_strong_password_and_encrypts_existing_tokens()
    {
        Directory.CreateDirectory(Paths.TokensDirectory);
        var token = Path.Combine(Paths.TokensDirectory, "token");
        File.WriteAllText(token, "{\"refresh_token\":\"1//x\"}");
        var vault = NewVault();
        var viewModel = new VaultViewModel(vault, Paths, new ChoosingDesktop(), VaultMode.Create);
        bool? finished = null;
        viewModel.Finished += (_, ok) => finished = ok;

        viewModel.Password = "curta";
        viewModel.Confirmation = "curta";
        await viewModel.SubmitCommand.ExecuteAsync(null);
        Assert.True(viewModel.HasError);
        Assert.False(vault.Exists);

        viewModel.Password = "minha frase secreta";
        viewModel.Confirmation = "minha frase secreta";
        await viewModel.SubmitCommand.ExecuteAsync(null);

        Assert.True(finished);
        Assert.True(vault.IsUnlocked);
        Assert.True(SecureFile.IsEncrypted(token));
        Assert.Equal(string.Empty, viewModel.Password);
    }

    [Fact]
    public async Task Wrong_password_shows_an_error_and_right_one_unlocks()
    {
        NewVault().Create("minha frase secreta");
        var vault = NewVault("outro");
        var viewModel = new VaultViewModel(vault, Paths, new ChoosingDesktop(), VaultMode.Unlock);
        bool? finished = null;
        viewModel.Finished += (_, ok) => finished = ok;

        viewModel.Password = "errada errada";
        await viewModel.SubmitCommand.ExecuteAsync(null);
        Assert.Contains("errada", viewModel.Error, StringComparison.Ordinal);
        Assert.Null(finished);

        viewModel.Password = "minha frase secreta";
        await viewModel.SubmitCommand.ExecuteAsync(null);
        Assert.True(finished);
        Assert.True(vault.IsUnlocked);
    }

    [Fact]
    public async Task Forgot_password_wipes_protected_data_only_after_confirmation()
    {
        var first = NewVault();
        first.Create("minha frase secreta");
        Directory.CreateDirectory(Paths.TokensDirectory);
        var token = Path.Combine(Paths.TokensDirectory, "token");
        SecureFile.WriteAllText(token, "{}", first);

        var refusing = new VaultViewModel(NewVault("b"), Paths, new ChoosingDesktop { Choice = 1 }, VaultMode.Unlock);
        await refusing.ForgotCommand.ExecuteAsync(null);
        Assert.True(File.Exists(token));
        Assert.True(first.Exists);

        var accepting = new VaultViewModel(NewVault("b"), Paths, new ChoosingDesktop { Choice = 0 }, VaultMode.Unlock);
        await accepting.ForgotCommand.ExecuteAsync(null);
        Assert.False(File.Exists(token));
        Assert.False(first.Exists);
        Assert.Equal(VaultMode.Create, accepting.Mode);
    }

    private sealed class ChoosingDesktop : IDesktopInteraction
    {
        public int Choice { get; init; }

        public Task<IReadOnlyList<string>> PickFoldersAsync() => Task.FromResult<IReadOnlyList<string>>([]);

        public Task<IReadOnlyList<string>> PickFilesAsync() => Task.FromResult<IReadOnlyList<string>>([]);

        public Task<string?> PickJsonAsync() => Task.FromResult<string?>(null);

        public Task<string?> PickProgramAsync() => Task.FromResult<string?>(null);

        public void OpenFolder(string path)
        {
        }

        public Task<string?> PickFolderAsync(string title) => Task.FromResult<string?>(null);

        public void CloseMainWindow()
        {
        }

        public Task<int> ChooseAsync(string title, string message, IReadOnlyList<string> buttons) => Task.FromResult(Choice);
    }
}
