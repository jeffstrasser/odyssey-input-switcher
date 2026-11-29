using System.Globalization;

namespace ConnectedDisplayInputSelector;

internal static class InputValue
{
    internal static bool TryParse(string text, out uint value)
    {
        text = text.Trim();
        bool hex = text.StartsWith("0x", StringComparison.OrdinalIgnoreCase);
        if (hex)
            text = text[2..];
        return uint.TryParse(text, hex ? NumberStyles.AllowHexSpecifier : NumberStyles.None,
            CultureInfo.InvariantCulture, out value) && value <= ushort.MaxValue;
    }
}

internal static class InputSettings
{
    internal static Dictionary<string, string> Resolve(Dictionary<string, string?>? saved)
    {
        // Extracted from the user's working app; confirmed by the user on their monitor.
        var values = new Dictionary<string, string>
        {
            ["DisplayPort"] = "0x0F",
            ["HDMI"] = "0x05",
            ["Micro HDMI"] = "0x06"
        };
        if (saved is null)
            return values;
        foreach (string name in values.Keys.ToArray())
        {
            if (!saved.TryGetValue(name, out string? text))
                continue;
            if (text is null || (text.Trim().Length != 0 && !InputValue.TryParse(text, out _)))
                throw new InvalidOperationException($"Saved value for {name} is invalid.");
            if (text.Trim().Length != 0)
                values[name] = text.Trim();
        }
        return values;
    }
}

internal static class InputDisplayNames
{
    internal const int MaximumLength = 48;

    internal static Dictionary<string, string> Resolve(Dictionary<string, string?>? saved)
    {
        var names = new Dictionary<string, string>
        {
            ["DisplayPort"] = "DisplayPort",
            ["HDMI"] = "HDMI",
            ["Micro HDMI"] = "Micro HDMI"
        };
        if (saved is null)
            return names;
        foreach (string identity in names.Keys.ToArray())
        {
            if (!saved.TryGetValue(identity, out string? text))
                continue;
            string name = text?.Trim() ?? "";
            if (text is null || name.Length == 0 || name.Length > MaximumLength || text.Any(char.IsControl))
                throw new InvalidOperationException(
                    $"{identity} needs a name of 1 to {MaximumLength} characters without line breaks or control characters.");
            names[identity] = name;
        }
        return names;
    }
}

internal static class InputVisibility
{
    internal static Dictionary<string, bool> Resolve(Dictionary<string, bool?>? saved)
    {
        var visible = new Dictionary<string, bool>
        {
            ["DisplayPort"] = true,
            ["HDMI"] = true,
            ["Micro HDMI"] = true
        };
        if (saved is null)
            return visible;
        foreach (string identity in visible.Keys.ToArray())
        {
            if (!saved.TryGetValue(identity, out bool? value))
                continue;
            visible[identity] = value ?? throw new InvalidOperationException($"Saved visibility for {identity} is invalid.");
        }
        return visible;
    }
}

internal interface IMonitorConnection : IDisposable
{
    string Description { get; }
    uint ReadInput();
    string ReadCapabilities();
    void WriteInput(uint value);
}

internal static class InputSwitch
{
    internal static readonly TimeSpan ConfirmationTimeout = TimeSpan.FromSeconds(10);

    internal static async Task<bool> SendWithRollbackAsync(IMonitorConnection monitor, uint value,
        bool requiresConfirmation, Func<uint, Task<bool>> confirm, Func<bool> current,
        Func<IMonitorConnection, uint> read, Action<IMonitorConnection, uint> send)
    {
        uint previous = 0;
        if (requiresConfirmation)
        {
            previous = await Task.Run(() => read(monitor));
            if (previous > ushort.MaxValue)
                throw new InvalidOperationException("The previous input is invalid. No switch command was sent.");
        }
        if (!current())
            throw new InvalidOperationException("The monitor connection changed. No switch command was sent.");
        await Task.Run(() =>
        {
            if (!current())
                throw new InvalidOperationException("The monitor connection changed. No switch command was sent.");
            send(monitor, value);
        });
        if (!requiresConfirmation)
            return true;
        bool kept = false;
        try
        {
            kept = await confirm(previous);
            return kept;
        }
        finally
        {
            if (!kept)
            {
                try { await Task.Run(() => send(monitor, previous)); }
                catch (Exception error) when (error is System.ComponentModel.Win32Exception or InvalidOperationException)
                {
                    throw new InvalidOperationException(
                        $"Could not restore input 0x{previous:X4}. The DDC/CI connection may be unavailable. " +
                        "Use the monitor's physical Source control to return to the previous input.", error);
                }
            }
        }
    }

    internal static void Send(IMonitorConnection? monitor, uint value)
    {
        if (monitor is null)
            throw new InvalidOperationException("Select a physical monitor first.");
        if (value > ushort.MaxValue)
            throw new ArgumentOutOfRangeException(nameof(value), "Input values must fit in 16 bits.");
        // A switch can remove the DDC/CI path. Never retry or infer success from a later read.
        monitor.WriteInput(value);
    }
}
