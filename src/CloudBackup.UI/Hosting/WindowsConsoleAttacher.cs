using System.Runtime.InteropServices;
using System.Text;
using Microsoft.Win32.SafeHandles;

namespace CloudBackup.UI.Hosting;

/// <summary>
/// Anexa um console no Windows quando o executável gráfico (WinExe) é chamado com --run.
/// No Linux o subsistema WinExe não existe e o stdout do terminal já está disponível.
/// </summary>
internal static partial class WindowsConsoleAttacher
{
    private const int AttachParentProcess = -1;
    private const int ErrorAccessDenied = 5;
    private const uint StandardInputHandle = unchecked((uint)-10);
    private const uint StandardOutputHandle = unchecked((uint)-11);
    private const uint StandardErrorHandle = unchecked((uint)-12);

    /// <summary>
    /// Garante stdout e stderr. Não faz nada se o processo já tem console
    /// ou se o sistema não é Windows.
    /// </summary>
    /// <param name="allowNewConsole">Sem console de origem, cria um novo. Falso no backup agendado.</param>
    public static void TryAttach(bool allowNewConsole = true)
    {
        if (!OperatingSystem.IsWindows())
            return;

        try
        {
            if (GetConsoleWindow() != IntPtr.Zero)
                return;

            if (!AttachConsole(AttachParentProcess) && Marshal.GetLastWin32Error() != ErrorAccessDenied)
            {
                if (!allowNewConsole)
                    return;

                AllocConsole();
            }

            RebindOutput(StandardOutputHandle, errorStream: false);
            RebindOutput(StandardErrorHandle, errorStream: true);
            RebindInput(StandardInputHandle);
        }
        catch (Exception exception) when (exception is IOException or InvalidOperationException)
        {
            // O log em arquivo continua válido mesmo sem console.
        }
    }

    private static void RebindOutput(uint standardHandle, bool errorStream)
    {
        var handle = GetStdHandle(standardHandle);
        if (!IsValid(handle))
            return;

        var stream = new FileStream(new SafeFileHandle(handle, ownsHandle: false), FileAccess.Write);
        var writer = new StreamWriter(stream, new UTF8Encoding(encoderShouldEmitUTF8Identifier: false))
        {
            AutoFlush = true
        };

        if (errorStream)
            Console.SetError(writer);
        else
            Console.SetOut(writer);
    }

    private static void RebindInput(uint standardHandle)
    {
        var handle = GetStdHandle(standardHandle);
        if (!IsValid(handle))
            return;

        var stream = new FileStream(new SafeFileHandle(handle, ownsHandle: false), FileAccess.Read);
        Console.SetIn(new StreamReader(stream, Encoding.UTF8));
    }

    private static bool IsValid(IntPtr handle)
    {
        return handle != IntPtr.Zero && handle != new IntPtr(-1);
    }

    [LibraryImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool AttachConsole(int dwProcessId);

    [LibraryImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool AllocConsole();

    [LibraryImport("kernel32.dll")]
    private static partial IntPtr GetConsoleWindow();

    [LibraryImport("kernel32.dll", SetLastError = true)]
    private static partial IntPtr GetStdHandle(uint nStdHandle);
}
