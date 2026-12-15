namespace CloudBackup.Tests.Support;

internal static class Repo
{
    public static string Root()
    {
        var directory = new DirectoryInfo(AppContext.BaseDirectory);
        while (directory is not null)
        {
            if (File.Exists(Path.Combine(directory.FullName, "CloudBackupPortable.sln")))
                return directory.FullName;

            directory = directory.Parent;
        }

        throw new InvalidOperationException("Não foi possível localizar a raiz da solução.");
    }
}
