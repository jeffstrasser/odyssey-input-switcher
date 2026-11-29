using System.Text.Json;
using System.Text.RegularExpressions;

namespace ConnectedDisplayInputSelector;

internal sealed record MonitorModelEntry(string Manufacturer, string Model, MonitorProfile Profile)
{
    internal bool Custom => Profile.Configured;
    public override string ToString() => Custom ? $"{Model} (Custom)" : Model;
}

internal sealed record MonitorModelRecommendation(string TypeKey, MonitorModelEntry Model, string Reason);

internal static class MonitorModelLibrary
{
    internal const string FileName = "custom-monitor-models.json";
    internal const string ChoicesFileName = "monitor-model-choices.json";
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
        var catalog = (database?.Browse() ?? []).Where(item => item.Id != "SAM773D").ToList();
        catalog.AddRange(DdcControlDatabase.AvailableProfiles(null, @"\\?\DISPLAY#SAM773D#built-in"));
        return custom.Concat(catalog.Select(item =>
                new MonitorModelEntry(ManufacturerName(item.Id[..3]), item.ToString(), item.Profile)))
            .OrderByDescending(item => item.Custom)
            .ThenBy(item => item.Manufacturer, StringComparer.CurrentCultureIgnoreCase)
            .ThenBy(item => item.Model, StringComparer.CurrentCultureIgnoreCase).ToArray();
    }

    internal static string? TypeKey(string? identity, string displayName, bool identified = true)
    {
        if (DdcControlDatabase.ModelIdFromInterface(identity) is { } id)
            return id;
        string name = Normalize(displayName.Split(" / ", StringSplitOptions.None)[0]);
        return identified && name.Length is > 0 and <= 192 && name.Any(char.IsDigit) ? "name:" + name : null;
    }

    internal static MonitorModelRecommendation? Recommend(DdcControlDatabase? database, string? identity,
        string displayName, IEnumerable<MonitorModelEntry> custom, bool identified = true)
    {
        if (TypeKey(identity, displayName, identified) is not { } type)
            return null;
        var exact = DdcControlDatabase.AvailableProfiles(database, identity).FirstOrDefault();
        if (exact is not null)
            return new(type, new(ManufacturerName(exact.Id[..3]), exact.ToString(), exact.Profile),
                $"Exact Windows model ID: {exact.Id}.");
        string detected = displayName.Split(" / ", StringSplitOptions.None)[0];
        string? vendor = DdcControlDatabase.ModelIdFromInterface(identity)?[..3];
        var tokens = Tokens(detected);
        var ranked = Browse(database, custom).Select(entry =>
        {
            string name = DdcControlDatabase.ModelName(Regex.Replace(entry.Model, @"\s+\([A-Z]{3}[0-9A-F]{4}\)$", ""));
            string manufacturer = Normalize(entry.Manufacturer);
            bool sameManufacturer = vendor is not null
                ? manufacturer == Normalize(ManufacturerName(vendor))
                : Normalize(detected).StartsWith(manufacturer, StringComparison.Ordinal);
            string detectedName = Normalize(detected);
            if (detectedName.StartsWith(manufacturer, StringComparison.Ordinal))
                detectedName = detectedName[manufacturer.Length..];
            string modelName = Normalize(name);
            if (modelName.StartsWith(manufacturer, StringComparison.Ordinal))
                modelName = modelName[manufacturer.Length..];
            int score = (vendor is null || sameManufacturer) && modelName.Length > 0 && detectedName == modelName ? 2
                : sameManufacturer && Tokens(name).Any(token => token.Length >= 4 && token.Any(char.IsLetter) &&
                    token.Any(char.IsDigit) && tokens.Contains(token)) ? 1 : 0;
            return (Entry: entry, Score: score);
        }).Where(item => item.Score > 0).OrderByDescending(item => item.Score).ThenByDescending(item => item.Entry.Custom).ToArray();
        return ranked.FirstOrDefault() is { Score: > 0 } best
            ? new(type, best.Entry, best.Score == 2 ? "Matching model name from Windows display metadata."
                : "Matching manufacturer and model identifier from Windows display metadata.")
            : null;
    }

    internal static Dictionary<string, MonitorProfile?> LoadChoices(string path)
    {
        if (!File.Exists(path))
            return new(StringComparer.OrdinalIgnoreCase);
        var choices = JsonSerializer.Deserialize<Dictionary<string, MonitorProfile?>>(File.ReadAllText(path))
            ?? throw new InvalidOperationException("Saved monitor model choices are empty.");
        foreach (var (type, profile) in choices)
        {
            if (!DdcControlDatabase.IsModelId(type) &&
                (!type.StartsWith("name:", StringComparison.Ordinal) || type.Length is <= 5 or > 197 ||
                 type[5..].Any(character => !char.IsAsciiLetterOrDigit(character))))
                throw new InvalidOperationException("A saved monitor model type is invalid.");
            if (profile is not null)
            {
                MonitorProfiles.Validate(profile);
                if (!profile.CanSwitch || !profile.Inputs.Any(input => InputValue.TryParse(input.Value, out _)))
                    throw new InvalidOperationException("An accepted monitor model has no configured mapping.");
            }
        }
        return new(choices, StringComparer.OrdinalIgnoreCase);
    }

    private static string Normalize(string name) => new(name.Where(char.IsAsciiLetterOrDigit)
        .Select(char.ToUpperInvariant).ToArray());

    private static HashSet<string> Tokens(string name) => Regex.Matches(name.ToUpperInvariant(), "[A-Z0-9]+")
        .Select(match => match.Value).ToHashSet(StringComparer.Ordinal);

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
