namespace Maus.App.Tests;

/// <summary>Ce que MAUS demande à l'Explorateur pour montrer un fichier. Rien n'est ouvert ici.</summary>
public sealed class ShellLauncherTests
{
    [Fact]
    public void A_file_that_is_gone_opens_its_folder()
    {
        var folder = Directory.CreateTempSubdirectory("maus-explorateur-");
        try
        {
            var file = Path.Combine(folder.FullName, "film.mkv");
            File.WriteAllText(file, string.Empty);
            Assert.Equal($"/select,\"{file}\"", ShellLauncher.ShowArguments(file));

            File.Delete(file);
            Assert.Equal($"\"{folder.FullName}\"", ShellLauncher.ShowArguments(file));

            Assert.Null(ShellLauncher.ShowArguments(Path.Combine(folder.FullName, "absent", "film.mkv")));
        }
        finally
        {
            folder.Delete(recursive: true);
        }
    }
}
