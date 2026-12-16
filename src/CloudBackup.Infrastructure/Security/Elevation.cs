using System.ComponentModel;
using System.Diagnostics;

namespace CloudBackup.Infrastructure.Security;

/// <summary>
/// Privilégios do processo atual (administrador no Windows, root/sudo no Linux) e textos de ajuda.
/// </summary>
public static class Elevation
{
    /// <summary>O processo roda como administrador (Windows) ou root (Linux).</summary>
    public static bool IsElevated => Environment.IsPrivilegedProcess;

    /// <summary>Nome curto do privilégio na plataforma atual.</summary>
    public static string PrivilegeName => OperatingSystem.IsWindows() ? "administrador" : "root (sudo)";

    /// <summary>Texto que explica como conseguir acesso a uma pasta ou arquivo negado.</summary>
    public static string PermissionHint(string? path = null)
    {
        var target = string.IsNullOrWhiteSpace(path) ? "a pasta" : "'" + path + "'";
        if (IsElevated)
        {
            return OperatingSystem.IsWindows()
                ? $"Mesmo como administrador o Windows negou acesso a {target}. Confira se outro programa está usando os arquivos ou se a pasta tem permissão só para outra conta (Propriedades > Segurança)."
                : $"Mesmo como root o acesso a {target} foi negado. Confira atributos imutáveis (lsattr) ou montagens só de leitura.";
        }

        return OperatingSystem.IsWindows()
            ? $"Sem permissão para {target}. Use 'Reabrir como administrador' e ative a tarefa de novo, assim ela também roda com privilégios elevados."
            : $"Sem permissão para {target}. Dê acesso ao seu usuário (ex.: sudo setfacl -R -m u:$USER:rwX {(path ?? "/caminho")}) ou rode 'sudo ./CloudBackup' e ative a tarefa de novo, que passa para o crontab do root.";
    }

    /// <summary>Reabre o executável atual pedindo elevação (UAC). Falso se o usuário recusou.</summary>
    public static bool TryRestartElevated(out string message)
    {
        message = string.Empty;
        if (!OperatingSystem.IsWindows())
        {
            message = "No Linux, feche o programa e rode: sudo " + (Environment.ProcessPath ?? "./CloudBackup");
            return false;
        }

        var executable = Environment.ProcessPath;
        if (string.IsNullOrWhiteSpace(executable) || Path.GetFileNameWithoutExtension(executable).Equals("dotnet", StringComparison.OrdinalIgnoreCase))
        {
            message = "Reabrir como administrador só funciona no CloudBackup.exe publicado.";
            return false;
        }

        try
        {
            Process.Start(new ProcessStartInfo(executable)
            {
                UseShellExecute = true,
                Verb = "runas",
                WorkingDirectory = Path.GetDirectoryName(executable) ?? Environment.CurrentDirectory
            });
            return true;
        }
        catch (Win32Exception exception) when (exception.NativeErrorCode == 1223)
        {
            message = "A elevação foi cancelada no aviso do Windows.";
            return false;
        }
        catch (Win32Exception exception)
        {
            message = "Não foi possível reabrir como administrador: " + exception.Message;
            return false;
        }
    }

    /// <summary>Verdadeiro para erros de acesso negado.</summary>
    public static bool IsPermissionError(Exception exception) =>
        exception is UnauthorizedAccessException
        || (exception is IOException && (exception.HResult & 0xFFFF) == 5);
}
