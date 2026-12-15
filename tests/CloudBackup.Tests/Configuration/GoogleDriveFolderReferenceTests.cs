using CloudBackup.Domain.Configuration;

namespace CloudBackup.Tests.Configuration;

public class GoogleDriveFolderReferenceTests
{
    [Theory]
    [InlineData("1AbCxyz", "1AbCxyz")]
    [InlineData("  1AbCxyz  ", "1AbCxyz")]
    [InlineData("https://drive.google.com/drive/folders/1AbCxyz", "1AbCxyz")]
    [InlineData("https://drive.google.com/drive/u/0/folders/1AbCxyz?usp=sharing", "1AbCxyz")]
    [InlineData("https://drive.google.com/open?id=1AbCxyz", "1AbCxyz")]
    [InlineData("https://drive.google.com/folderview?id=1AbCxyz&usp=drive_web", "1AbCxyz")]
    [InlineData("https://exemplo.com/folders/nao-e-drive", "https://exemplo.com/folders/nao-e-drive")]
    public void Extracts_the_folder_id_from_a_drive_link(string input, string expected)
    {
        Assert.Equal(expected, GoogleDriveFolderReference.ExtractFolderId(input));
    }
}
