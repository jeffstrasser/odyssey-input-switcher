namespace ConnectedDisplayInputSelector;

internal static class AppPaths
{
    internal const string DirectoryName = "ConnectedDisplayInputSelector";

    internal static string SettingsDirectory(string localApplicationData)
    {
        string current = Path.Combine(localApplicationData, DirectoryName);
        string legacy = Path.Combine(localApplicationData, "OdysseyInputSwitcher");
        // Retain existing settings in place; installer upgrades must not lose monitor identities or evidence.
        bool currentSettings = new[] { "preferences.json", "monitor-profiles.json", "inputs.json",
            "input-names.json", "input-visibility.json", "window-position.json" }
            .Any(name => File.Exists(Path.Combine(current, name)));
        return !currentSettings && Directory.Exists(legacy) ? legacy : current;
    }
}
