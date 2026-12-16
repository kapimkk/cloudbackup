namespace CloudBackup.Infrastructure.Scheduling;

/// <summary>
/// Como o processo atual deve ser chamado pelo agendador do sistema.
/// </summary>
public sealed record PortableLaunchCommand(string FileName, IReadOnlyList<string> Arguments, string WorkingDirectory)
{
    /// <summary>
    /// Resolve o executável desta pasta. Em <c>dotnet run</c>, cai para <c>dotnet</c> e a DLL
    /// quando o processo atual é o host do SDK.
    /// </summary>
    public static PortableLaunchCommand Resolve() => Resolve("--run");

    /// <summary>Resolve o executável desta pasta com o argumento informado.</summary>
    public static PortableLaunchCommand Resolve(string argument)
    {
        var applicationName = System.Reflection.Assembly.GetEntryAssembly()?.GetName().Name;
        if (string.IsNullOrWhiteSpace(applicationName) || applicationName.Equals("testhost", StringComparison.OrdinalIgnoreCase))
            applicationName = "CloudBackup";

        return Resolve(Environment.ProcessPath, AppContext.BaseDirectory, applicationName, argument);
    }

    /// <summary>Versão testável de <see cref="Resolve()"/>.</summary>
    public static PortableLaunchCommand Resolve(string? processPath, string baseDirectory, string applicationName, string argument = "--run")
    {
        if (string.IsNullOrWhiteSpace(baseDirectory))
            throw new ArgumentException("A pasta do aplicativo é obrigatória.", nameof(baseDirectory));

        if (string.IsNullOrWhiteSpace(applicationName))
            throw new ArgumentException("O nome do aplicativo é obrigatório.", nameof(applicationName));

        var baseDir = Path.GetFullPath(baseDirectory);
        if (IsDirectExecutable(processPath))
        {
            var full = Path.GetFullPath(processPath!);
            return new PortableLaunchCommand(full, [argument], Path.GetDirectoryName(full) ?? baseDir);
        }

        var executableName = OperatingSystem.IsWindows() ? applicationName + ".exe" : applicationName;
        var besideDll = Path.Combine(baseDir, executableName);
        if (File.Exists(besideDll))
            return new PortableLaunchCommand(Path.GetFullPath(besideDll), [argument], baseDir);

        var dll = Path.Combine(baseDir, applicationName + ".dll");
        var dotnet = IsDotNetHost(processPath) ? Path.GetFullPath(processPath!) : "dotnet";
        return new PortableLaunchCommand(dotnet, [dll, argument], baseDir);
    }

    /// <summary>Compara dois caminhos de executável, sem aspas e sem diferença de maiúsculas no Windows.</summary>
    public static bool SamePath(string? left, string? right)
    {
        var first = Normalize(left);
        var second = Normalize(right);
        if (first.Length == 0 || second.Length == 0)
            return false;

        return string.Equals(first, second, PathComparison);
    }

    /// <summary>
    /// Confere o executável e, quando o lançamento usa uma DLL, se esse caminho ainda está nos argumentos.
    /// Um nome solto como <c>dotnet</c> equivale ao host completo.
    /// </summary>
    public bool Matches(string? command, string? argumentText)
    {
        if (!SameExecutable(command, FileName))
            return false;

        foreach (var argument in Arguments)
        {
            if (!IsPathArgument(argument))
                continue;

            if (string.IsNullOrWhiteSpace(argumentText) || !ContainsPath(argumentText, argument))
                return false;
        }

        return true;
    }

    private static bool SameExecutable(string? left, string? right)
    {
        if (SamePath(left, right))
            return true;

        if (string.IsNullOrWhiteSpace(left) || string.IsNullOrWhiteSpace(right))
            return false;

        if (!IsBareFileName(left) && !IsBareFileName(right))
            return false;

        return string.Equals(Path.GetFileName(Unquote(left)), Path.GetFileName(Unquote(right)), PathComparison);
    }

    /// <summary>Argumentos no formato aceito pelo Agendador de Tarefas.</summary>
    public string WindowsArguments()
    {
        return string.Join(' ', Arguments.Select(QuoteWindowsArgument));
    }

    private static StringComparison PathComparison => OperatingSystem.IsWindows()
        ? StringComparison.OrdinalIgnoreCase
        : StringComparison.Ordinal;

    private static bool IsBareFileName(string path)
    {
        var text = Unquote(path);
        return text.IndexOfAny(['\\', '/']) < 0;
    }

    private static bool IsPathArgument(string argument)
    {
        return argument.IndexOfAny(['\\', '/']) >= 0
            || argument.EndsWith(".dll", StringComparison.OrdinalIgnoreCase)
            || argument.EndsWith(".exe", StringComparison.OrdinalIgnoreCase);
    }

    private static bool ContainsPath(string text, string path)
    {
        if (text.Contains(path, PathComparison))
            return true;

        var full = Normalize(path);
        return full.Length > 0 && text.Contains(full, PathComparison);
    }

    private static string Unquote(string path) => path.Trim().Trim('"');

    private static string Normalize(string? path)
    {
        if (string.IsNullOrWhiteSpace(path))
            return string.Empty;

        var trimmed = path.Trim().Trim('"');
        try
        {
            return Path.GetFullPath(trimmed);
        }
        catch (Exception exception) when (exception is ArgumentException or NotSupportedException or PathTooLongException)
        {
            return trimmed;
        }
    }

    private static bool IsDirectExecutable(string? processPath)
    {
        if (string.IsNullOrWhiteSpace(processPath) || !File.Exists(processPath))
            return false;

        return !IsDotNetHost(processPath) && !IsTestHost(processPath);
    }

    private static bool IsDotNetHost(string? processPath)
    {
        var name = Path.GetFileName(processPath ?? string.Empty);
        return name.Equals("dotnet", StringComparison.OrdinalIgnoreCase)
            || name.Equals("dotnet.exe", StringComparison.OrdinalIgnoreCase);
    }

    private static bool IsTestHost(string? processPath)
    {
        var name = Path.GetFileName(processPath ?? string.Empty);
        return name.Equals("testhost", StringComparison.OrdinalIgnoreCase)
            || name.Equals("testhost.exe", StringComparison.OrdinalIgnoreCase);
    }

    private static string QuoteWindowsArgument(string value)
    {
        if (string.IsNullOrEmpty(value))
            return "\"\"";

        if (value.IndexOfAny([' ', '\t', '"']) < 0)
            return value;

        return "\"" + value.Replace("\"", "\\\"", StringComparison.Ordinal) + "\"";
    }
}
