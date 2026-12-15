using CloudBackup.Infrastructure.Portability;

namespace CloudBackup.Tests.Support;

/// <summary>
/// Pasta temporária isolada para não tocar na pasta do executável de teste.
/// </summary>
public abstract class TempWorkspace : IDisposable
{
    protected TempWorkspace()
    {
        Root = Path.Combine(Path.GetTempPath(), "cloudbackup-tests", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(Root);
        Paths = new PortablePaths(Root);
    }

    protected string Root { get; }

    protected PortablePaths Paths { get; }

    public void Dispose()
    {
        try
        {
            if (Directory.Exists(Root))
                Directory.Delete(Root, recursive: true);
        }
        catch (IOException)
        {
        }
        catch (UnauthorizedAccessException)
        {
        }
    }
}
