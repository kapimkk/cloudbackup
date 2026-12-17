using System.Diagnostics;
using System.Text.Json;

namespace CloudBackup.Infrastructure.GoogleDrive;

/// <summary>Um perfil do Google Chrome: pasta, nome mostrado e conta Google conectada nele.</summary>
public sealed record ChromeProfile(string Directory, string Name, string Email)
{
    /// <summary>Texto para o botão de escolha.</summary>
    public string Label => Email.Length > 0 && !Name.Contains(Email, StringComparison.OrdinalIgnoreCase)
        ? Name + " (" + Email + ")"
        : Name;
}

/// <summary>O que foi encontrado do Chrome neste computador.</summary>
public sealed record ChromeState(string? ExecutablePath, IReadOnlyList<ChromeProfile> Profiles, IReadOnlyList<string> OpenDirectories, bool IsRunning)
{
    /// <summary>Estado sem Chrome: o login usa o navegador padrão.</summary>
    public static ChromeState None { get; } = new(null, [], [], false);
}

/// <summary>Onde abrir o login do Google.</summary>
public enum BrowserDecisionKind
{
    /// <summary>Navegador padrão do sistema (Chrome não encontrado).</summary>
    Default,

    /// <summary>Um perfil do Chrome, sem perguntar.</summary>
    Profile,

    /// <summary>Mais de um perfil possível: perguntar.</summary>
    Ask
}

/// <summary>Decisão de onde abrir o login.</summary>
public sealed record BrowserDecision(BrowserDecisionKind Kind, ChromeProfile? Profile, IReadOnlyList<ChromeProfile> Candidates);

/// <summary>
/// Lê os perfis do Google Chrome (arquivo <c>Local State</c>) para abrir o login do Google no Chrome
/// que já está aberto, em vez do navegador ou perfil padrão do sistema.
/// </summary>
public static class ChromeProfiles
{
    /// <summary>Procura o Chrome, os perfis e quais estão abertos agora.</summary>
    public static ChromeState Detect()
    {
        try
        {
            var executable = FindExecutable();
            var localState = LocalStatePath();
            if (executable is null || localState is null || !File.Exists(localState))
                return ChromeState.None;

            var (profiles, lastActive) = Parse(File.ReadAllText(localState));
            var running = IsRunning();
            var open = running
                ? lastActive.Where(directory => profiles.Any(profile => profile.Directory == directory)).ToList()
                : [];
            return new ChromeState(executable, profiles, open, running);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or JsonException)
        {
            return ChromeState.None;
        }
    }

    /// <summary>Lê os perfis e os abertos por último de um <c>Local State</c>.</summary>
    public static (IReadOnlyList<ChromeProfile> Profiles, IReadOnlyList<string> LastActive) Parse(string localStateJson)
    {
        using var document = JsonDocument.Parse(localStateJson);
        if (!document.RootElement.TryGetProperty("profile", out var profile))
            return ([], []);

        var profiles = new List<ChromeProfile>();
        if (profile.TryGetProperty("info_cache", out var cache) && cache.ValueKind == JsonValueKind.Object)
        {
            foreach (var entry in cache.EnumerateObject())
            {
                var name = Text(entry.Value, "name");
                var email = Text(entry.Value, "user_name");
                profiles.Add(new ChromeProfile(entry.Name, name.Length > 0 ? name : entry.Name, email));
            }
        }

        var lastActive = new List<string>();
        if (profile.TryGetProperty("last_active_profiles", out var active) && active.ValueKind == JsonValueKind.Array)
        {
            lastActive.AddRange(active.EnumerateArray()
                .Where(item => item.ValueKind == JsonValueKind.String)
                .Select(item => item.GetString()!)
                .Where(item => item.Length > 0));
        }

        return (profiles, lastActive);
    }

    /// <summary>
    /// Um Chrome aberto com um perfil: usa esse perfil. Dois ou mais abertos, ou Chrome fechado com vários
    /// perfis: pergunta. Sem Chrome: navegador padrão.
    /// </summary>
    public static BrowserDecision Decide(ChromeState state)
    {
        ArgumentNullException.ThrowIfNull(state);
        if (state.ExecutablePath is null || state.Profiles.Count == 0)
            return new BrowserDecision(BrowserDecisionKind.Default, null, []);

        var open = state.Profiles.Where(profile => state.OpenDirectories.Contains(profile.Directory)).ToList();
        if (open.Count == 1)
            return new BrowserDecision(BrowserDecisionKind.Profile, open[0], open);
        if (open.Count > 1)
            return new BrowserDecision(BrowserDecisionKind.Ask, null, open);
        if (state.Profiles.Count == 1)
            return new BrowserDecision(BrowserDecisionKind.Profile, state.Profiles[0], state.Profiles);

        return new BrowserDecision(BrowserDecisionKind.Ask, null, state.Profiles);
    }

    private static string Text(JsonElement element, string property) =>
        element.TryGetProperty(property, out var value) && value.ValueKind == JsonValueKind.String
            ? value.GetString()?.Trim() ?? string.Empty
            : string.Empty;

    private static string? LocalStatePath()
    {
        if (OperatingSystem.IsWindows())
        {
            var local = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
            return Path.Combine(local, "Google", "Chrome", "User Data", "Local State");
        }

        if (OperatingSystem.IsLinux())
        {
            var home = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
            return Path.Combine(home, ".config", "google-chrome", "Local State");
        }

        return null;
    }

    private static string? FindExecutable()
    {
        IEnumerable<string> candidates;
        if (OperatingSystem.IsWindows())
        {
            candidates =
            [
                Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), "Google", "Chrome", "Application", "chrome.exe"),
                Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86), "Google", "Chrome", "Application", "chrome.exe"),
                Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Google", "Chrome", "Application", "chrome.exe")
            ];
        }
        else if (OperatingSystem.IsLinux())
        {
            candidates = ["/usr/bin/google-chrome", "/usr/bin/google-chrome-stable", "/opt/google/chrome/chrome"];
        }
        else
        {
            return null;
        }

        return candidates.FirstOrDefault(path => path.Length > 0 && File.Exists(path));
    }

    private static bool IsRunning()
    {
        var processes = Process.GetProcessesByName("chrome");
        try
        {
            return processes.Length > 0;
        }
        finally
        {
            foreach (var process in processes)
                process.Dispose();
        }
    }
}

/// <summary>
/// Perfil do Chrome escolhido para o próximo login do Google. A tela grava aqui antes de autorizar;
/// o provedor de autenticação lê ao abrir o navegador.
/// </summary>
public sealed class OAuthBrowserChoice
{
    /// <summary>Executável do Chrome.</summary>
    public string? ChromePath { get; set; }

    /// <summary>Perfil escolhido, ou nulo para o navegador padrão.</summary>
    public ChromeProfile? Profile { get; set; }
}

/// <summary>
/// Recebe o código do login como o <see cref="Google.Apis.Auth.OAuth2.LocalServerCodeReceiver"/>,
/// mas abre a página no perfil do Chrome escolhido.
/// </summary>
internal sealed class ChromeProfileCodeReceiver(OAuthBrowserChoice? choice) : Google.Apis.Auth.OAuth2.LocalServerCodeReceiver
{
    protected override bool OpenBrowser(string url)
    {
        if (choice?.ChromePath is { } chrome && choice.Profile is { } profile && File.Exists(chrome))
        {
            try
            {
                var start = new ProcessStartInfo(chrome) { UseShellExecute = false };
                start.ArgumentList.Add("--profile-directory=" + profile.Directory);
                start.ArgumentList.Add(url);
                using var process = Process.Start(start);
                return true;
            }
            catch (Exception exception) when (exception is System.ComponentModel.Win32Exception or InvalidOperationException or IOException)
            {
                // Cai para o navegador padrão.
            }
        }

        return base.OpenBrowser(url);
    }
}
