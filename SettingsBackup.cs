using System.IO.Compression;

namespace ConnectedDisplayInputSelector;

internal static class SettingsBackup
{
    private static readonly string[] FileNames =
    [
        "monitor-profiles.json", MonitorModelLibrary.FileName, MonitorModelLibrary.ChoicesFileName, "preferences.json", "window-position.json",
        "inputs.json", "input-names.json", "input-visibility.json"
    ];

    internal static string DefaultDirectory => Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments,
        Environment.SpecialFolderOption.DoNotVerify);

    internal static void Export(string settingsDirectory, string destination)
    {
        if (!Path.GetExtension(destination).Equals(".zip", StringComparison.OrdinalIgnoreCase))
            throw new InvalidOperationException("Choose a .zip file for the settings backup.");

        string temporary = destination + "." + Guid.NewGuid().ToString("N") + ".tmp";
        try
        {
            using (var output = new FileStream(temporary, FileMode.CreateNew, FileAccess.Write, FileShare.None))
            using (var archive = new ZipArchive(output, ZipArchiveMode.Create))
            {
                int count = 0;
                foreach (string name in FileNames)
                {
                    FileStream input;
                    try
                    {
                        input = new FileStream(Path.Combine(settingsDirectory, name), FileMode.Open,
                            FileAccess.Read, FileShare.Read | FileShare.Delete);
                    }
                    catch (Exception error) when (error is FileNotFoundException or DirectoryNotFoundException)
                    {
                        continue;
                    }
                    using (input)
                    using (var entry = archive.CreateEntry(name).Open())
                        input.CopyTo(entry);
                    count++;
                }
                if (count == 0)
                    throw new InvalidOperationException("No settings have been saved yet. Save a preference or monitor profile first.");
            }
            File.Move(temporary, destination, overwrite: true);
        }
        finally
        {
            File.Delete(temporary);
        }
    }
}
