using System.Text.Json;

namespace ConnectedDisplayInputSelector;

internal sealed record MonitorModelEntry(string Manufacturer, string Model, MonitorProfile Profile)
{
    internal bool Custom => Profile.Configured;
    public override string ToString() => Custom ? $"{Model} (Custom)" : Model;
}

internal static class MonitorModelLibrary
{
    internal const string FileName = "custom-monitor-models.json";
    internal const int NameLength = 96;

    internal static List<MonitorModelEntry> Load(string path)
    {
        if (!File.Exists(path))
            return [];
        var models = JsonSerializer.Deserialize<List<MonitorModelEntry>>(File.ReadAllText(path))
            ?? throw new InvalidOperationException("The custom monitor library is empty.");
        foreach (var model in models)
        {
            if (model is null || model.Profile is not { Configured: true })
                throw new InvalidOperationException("A custom monitor model is missing its input mapping.");
            Validate(model);
        }
        return models;
    }

    internal static void Validate(MonitorModelEntry model)
    {
        if (!ValidName(model.Manufacturer) || !ValidName(model.Model))
            throw new InvalidOperationException($"Enter a manufacturer and model name of 1-{NameLength} characters each.");
        MonitorProfiles.Validate(model.Profile);
        if (!model.Profile.Inputs.Any(input => InputValue.TryParse(input.Value, out _)))
            throw new InvalidOperationException("Enter at least one valid VCP input value before saving a custom model.");
    }

    internal static MonitorProfile CopyManualMapping(MonitorProfile profile) => new()
    {
        Source = InputConfigurationSource.UserConfigured,
        Inputs = profile.Inputs.Select(input => new MonitorInput
        {
            Id = input.Id, Name = input.Name, Value = input.Value, Visible = input.Visible
        }).ToList()
    };

    internal static MonitorModelEntry[] Browse(DdcControlDatabase? database, IEnumerable<MonitorModelEntry> custom)
    {
        var catalog = (database?.Browse() ?? []).ToList();
        if (!catalog.Any(item => item.Id == "SAM773D"))
            catalog.AddRange(DdcControlDatabase.AvailableProfiles(null, @"\\?\DISPLAY#SAM773D#built-in"));
        return custom.Concat(catalog.Select(item =>
                new MonitorModelEntry(ManufacturerName(item.Id[..3]), item.ToString(), item.Profile)))
            .OrderByDescending(item => item.Custom)
            .ThenBy(item => item.Manufacturer, StringComparer.CurrentCultureIgnoreCase)
            .ThenBy(item => item.Model, StringComparer.CurrentCultureIgnoreCase).ToArray();
    }

    private static bool ValidName(string? name) =>
        !string.IsNullOrWhiteSpace(name) && name.Length <= NameLength && !name.Any(char.IsControl);

    private static string ManufacturerName(string code) => code switch
    {
        "ACR" => "Acer", "APP" => "Apple", "AOC" => "AOC", "AUS" => "ASUS", "BNQ" => "BenQ",
        "DEL" => "Dell", "EIZ" or "ENC" => "EIZO", "GSM" => "LG", "HWP" or "HPN" => "HP",
        "IVM" => "iiyama", "LEN" => "Lenovo", "MSI" => "MSI", "NEC" => "NEC",
        "PHL" => "Philips", "SAM" => "Samsung", "SNY" => "Sony", "VSC" => "ViewSonic",
        _ => code
    };
}
