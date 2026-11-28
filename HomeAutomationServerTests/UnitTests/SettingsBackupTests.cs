using De.Hochstaetter.HomeAutomationServer.Models.Settings;

namespace De.Hochstaetter.HomeAutomationServerTests.UnitTests;

/// <summary>
/// The copy the server settings dialog leaves of <c>Settings.xml</c> before it overwrites it: the file as it was,
/// next to it where that is possible and in the fallback folder where it is not - which is the Docker image, where
/// only the file itself is mounted into a folder that belongs to root.
/// </summary>
public sealed class SettingsBackupTests : IDisposable
{
    private readonly string directory = Directory.CreateTempSubdirectory("SettingsBackupTests-").FullName;

    private string FileName => Path.Combine(directory, "Settings.xml");

    private string Fallback => Path.Combine(directory, "history");

    public void Dispose() => Directory.Delete(directory, recursive: true);

    [Fact]
    public void The_file_as_it_was_is_copied_next_to_it()
    {
        File.WriteAllText(FileName, "as it was");

        var backup = Settings.BackUp(Fallback, FileName);

        Assert.Equal(FileName + ".bak", backup);
        File.WriteAllText(FileName, "as it is now");
        Assert.Equal("as it was", File.ReadAllText(backup!));
        Assert.False(Directory.Exists(Fallback));
    }

    [Fact]
    public void Where_nothing_can_be_put_next_to_the_file_the_copy_goes_into_the_fallback_folder()
    {
        File.WriteAllText(FileName, "as it was");

        // A folder where the copy would go: the copy cannot be put there, whoever runs the test. A folder without
        // write permission would do the same, but not for root, which is who a container runs the tests as.
        Directory.CreateDirectory(FileName + ".bak");

        var backup = Settings.BackUp(Fallback, FileName);

        Assert.Equal(Path.Combine(Fallback, "Settings.xml.bak"), backup);
        Assert.Equal("as it was", File.ReadAllText(backup!));
    }

    [Fact]
    public void Where_there_is_no_file_there_is_no_copy()
    {
        Assert.Null(Settings.BackUp(Fallback, FileName));
        Assert.Empty(Directory.EnumerateFileSystemEntries(directory));
    }
}
