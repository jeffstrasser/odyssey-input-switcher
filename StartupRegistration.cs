using Microsoft.Win32;

namespace ConnectedDisplayInputSelector;

internal static class StartupRegistration
{
    internal const string RunKey = @"Software\Microsoft\Windows\CurrentVersion\Run";
    internal const string ValueName = "ConnectedDisplayInputSelector";
    private const string LegacyValueName = "OdysseyInputSwitcher";

    internal static string CreateCommand(string executable)
    {
        if (!Path.IsPathFullyQualified(executable) || executable.Contains('"') ||
            !Path.GetExtension(executable).Equals(".exe", StringComparison.OrdinalIgnoreCase))
            throw new ArgumentException("Startup requires an absolute executable path.", nameof(executable));
        return $"\"{executable}\" --tray";
    }

    internal static bool IsEnabled()
    {
        using var key = Registry.CurrentUser.OpenSubKey(RunKey);
        string executable = Environment.ProcessPath
            ?? throw new InvalidOperationException("The application path is unavailable.");
        return MatchesCommand(key?.GetValue(ValueName), executable) ||
            MatchesCommand(key?.GetValue(LegacyValueName), executable, legacyName: true);
    }

    internal static bool MatchesCommand(object? command, string executable, bool legacyName = false)
    {
        string target = legacyName
            ? Path.Combine(Path.GetDirectoryName(executable)!, "OdysseyInputSwitcher.exe") : executable;
        return command is string text && text.Equals(CreateCommand(target), StringComparison.OrdinalIgnoreCase);
    }

    internal static void SetEnabled(bool enabled)
    {
        if (enabled && !ReleaseUpdater.IsSingleFileBuild())
            throw new InvalidOperationException("Run at Windows startup requires a published release build.");
        using var key = Registry.CurrentUser.CreateSubKey(RunKey, writable: true)
            ?? throw new IOException("The Windows startup registry key could not be opened.");
        string executable = Environment.ProcessPath
            ?? throw new InvalidOperationException("The application path is unavailable.");
        if (enabled)
        {
            key.SetValue(ValueName, CreateCommand(executable), RegistryValueKind.String);
        }
        else if (MatchesCommand(key.GetValue(ValueName), executable))
            key.DeleteValue(ValueName, throwOnMissingValue: false);
        if (MatchesCommand(key.GetValue(LegacyValueName), executable, legacyName: true))
            key.DeleteValue(LegacyValueName, throwOnMissingValue: false);
    }
}
