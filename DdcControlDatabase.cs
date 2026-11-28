using System.Formats.Tar;
using System.IO.Compression;
using System.Security.Cryptography;
using System.Text.RegularExpressions;
using System.Xml;
using System.Xml.Linq;

namespace ConnectedDisplayInputSelector;

internal sealed record DdcControlProfile(string Id, string Name, MonitorProfile Profile)
{
    public override string ToString() => $"{Name} ({Id})";
}

internal sealed class DdcControlDatabase(Dictionary<string, XElement> models, XElement? options)
{
    private const string Release = "20261026";
    private const string Digest = "B539CB95A759224427F0979055216157EB0C001E35B7C06F075495D38B9EEB8E";
    private const string ArchiveName = "ddccontrol-db-" + Release + ".tar.gz";
    private const int ArchiveSize = 429054;
    private const string ModelIdPattern = "[A-Z]{3}[0-9A-F]{4}";
    private static readonly Regex ModelId = new($"\\A{ModelIdPattern}\\z", RegexOptions.CultureInvariant);
    private static readonly Regex InterfaceId = new(@"^\\\\\?\\DISPLAY#(" + ModelIdPattern + ")#",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
    private static readonly Regex ConnectorSuffix = new(
        @"\s+\((?:HDMI|DP|DisplayPort|DVI|VGA|USB-C)(?:[- ]?\d+)?\)$",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
    private static readonly Regex InputRemoval = new(@"\bvcp\s*\((?:[^()]|\([^()]*\))*?(?<=\s|\()60(?=\s|\(|\))",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
    private static readonly HttpClient Client = new() { Timeout = TimeSpan.FromSeconds(8) };

    internal static string? ModelIdFromInterface(string? identity) =>
        identity is not null && InterfaceId.Match(identity) is { Success: true } match
            ? match.Groups[1].Value.ToUpperInvariant() : null;

    internal static bool IsModelId(string? id) => id is not null && ModelId.IsMatch(id);

    internal static async Task<DdcControlDatabase> LoadAsync(string directory, CancellationToken cancellation)
    {
        string path = Path.Combine(directory, ArchiveName);
        byte[] archive = new byte[ArchiveSize];
        if (File.Exists(path))
        {
            try
            {
                using var cached = File.OpenRead(path);
                await ReadArchiveAsync(cached, archive, cancellation).ConfigureAwait(false);
                return Read(new MemoryStream(archive));
            }
            catch (Exception error) when (error is InvalidDataException or EndOfStreamException)
            {
                // Replace a damaged cache only after the new copy is verified.
            }
        }

        using var requestTimeout = CancellationTokenSource.CreateLinkedTokenSource(cancellation);
        requestTimeout.CancelAfter(TimeSpan.FromSeconds(8));
        using var response = await Client.GetAsync(
            $"https://github.com/ddccontrol/ddccontrol-db/releases/download/{Release}/{ArchiveName}",
            HttpCompletionOption.ResponseHeadersRead, requestTimeout.Token).ConfigureAwait(false);
        response.EnsureSuccessStatusCode();
        using var download = await response.Content.ReadAsStreamAsync(requestTimeout.Token).ConfigureAwait(false);
        await ReadArchiveAsync(download, archive, requestTimeout.Token).ConfigureAwait(false);
        var database = Read(new MemoryStream(archive));
        Directory.CreateDirectory(directory);
        string temporary = path + "." + Guid.NewGuid().ToString("N") + ".tmp";
        try
        {
            await File.WriteAllBytesAsync(temporary, archive, cancellation).ConfigureAwait(false);
            File.Move(temporary, path, overwrite: true);
        }
        finally
        {
            File.Delete(temporary);
        }
        return database;
    }

    private static async Task ReadArchiveAsync(Stream stream, byte[] archive, CancellationToken cancellation)
    {
        await stream.ReadExactlyAsync(archive, cancellation).ConfigureAwait(false);
        if (await stream.ReadAsync(new byte[1], cancellation).ConfigureAwait(false) != 0 ||
            !Convert.ToHexString(SHA256.HashData(archive)).Equals(Digest, StringComparison.Ordinal))
            throw new InvalidDataException("The ddccontrol-db archive does not match the published release digest.");
    }

    internal static DdcControlDatabase Read(Stream archive)
    {
        using var gzip = new GZipStream(archive, CompressionMode.Decompress);
        using var tar = new TarReader(gzip);
        Dictionary<string, XElement> models = new(StringComparer.Ordinal);
        XElement? options = null;
        int entries = 0;
        while (tar.GetNextEntry(copyData: false) is { } entry)
        {
            if (++entries > 4096 || entry.Length > 4 * 1024 * 1024)
                throw new InvalidDataException("The ddccontrol-db archive exceeds its size limits.");
            if (entry.DataStream is not { } data ||
                entry.EntryType is not (TarEntryType.RegularFile or TarEntryType.V7RegularFile))
                continue;
            string[] parts = entry.Name.Split('/');
            bool model = parts is [_, "db", "monitor", _] && parts[3].EndsWith(".xml", StringComparison.Ordinal) &&
                ModelId.IsMatch(parts[3][..^4]);
            if (!model && parts is not [_, "db", "options.xml"])
                continue;
            using var reader = XmlReader.Create(data, new XmlReaderSettings
            {
                DtdProcessing = DtdProcessing.Prohibit,
                XmlResolver = null,
                MaxCharactersInDocument = 1024 * 1024
            });
            var root = XElement.Load(reader);
            if (model && root.Name == "monitor")
            {
                if (!models.TryAdd(parts[3][..^4], root))
                    throw new InvalidDataException("The ddccontrol-db archive contains duplicate model IDs.");
            }
            else if (!model && root.Name == "options")
                options = root;
        }
        if (models.Count == 0)
            throw new InvalidDataException("The ddccontrol-db archive contains no model definitions.");
        return new(models, options);
    }

    internal static IReadOnlyList<DdcControlProfile> AvailableProfiles(DdcControlDatabase? database, string? identity)
    {
        var matches = database?.Match(identity);
        if (matches is { Count: > 0 })
            return matches;
        if (ModelIdFromInterface(identity) != "SAM773D")
            return [];
        var profile = MonitorProfiles.FromLegacy(InputSettings.Resolve(null), InputDisplayNames.Resolve(null),
            InputVisibility.Resolve(null));
        profile.Source = InputConfigurationSource.BuiltInModel;
        profile.DatabaseProfileId = "SAM773D";
        return [new("SAM773D", "Samsung Odyssey OLED G9 G93SD", profile)];
    }

    internal IReadOnlyList<DdcControlProfile> Match(string? identity)
    {
        if (ModelIdFromInterface(identity) is not { } id || !models.TryGetValue(id, out var exact))
            return [];
        string family = FamilyName(exact);
        var alternatives = models.Keys.Where(key => key != id && key[..^4] == id[..^4] &&
            family.Length != 0 && FamilyName(models[key]).Equals(family, StringComparison.OrdinalIgnoreCase));
        List<DdcControlProfile> matches = [];
        HashSet<string> mappings = new(StringComparer.OrdinalIgnoreCase);
        foreach (string key in alternatives.Order(StringComparer.Ordinal).Prepend(id))
        {
            var match = ReadProfile(key);
            if (match is null)
            {
                if (key == id)
                    return [];
                continue;
            }
            if (!mappings.Add(string.Join("\n", match.Profile.Inputs.OrderBy(input => input.Id, StringComparer.Ordinal)
                .Select(input => $"{input.Id}:{input.Name}"))))
                continue;
            matches.Add(match);
        }
        return matches;
    }

    internal IEnumerable<DdcControlProfile> Browse() => models.Keys.Select(ReadProfile).OfType<DdcControlProfile>();

    private DdcControlProfile? ReadProfile(string key)
    {
        var controls = FindInputControl(key, []);
        if (controls is null)
            return null;
        var names = options?.Descendants("control").FirstOrDefault(control =>
            (string?)control.Attribute("id") == (string?)controls.Attribute("id"))?.Elements("value") ?? [];
        var profile = new MonitorProfile { Source = InputConfigurationSource.ModelDatabase, DatabaseProfileId = key };
        foreach (var value in controls.Elements("value"))
        {
            if (!InputValue.TryParse((string?)value.Attribute("value") ?? "", out uint command))
                continue;
            string code = $"0x{command:X4}";
            if (profile.Inputs.Any(input => input.Id == code))
                continue;
            string? name = (string?)value.Attribute("name") ?? (string?)names.FirstOrDefault(item =>
                (string?)item.Attribute("id") == (string?)value.Attribute("id"))?.Attribute("name");
            profile.Inputs.Add(new()
            {
                Id = code, Value = code,
                Name = ValidName(name) ?? MonitorProfiles.NextInputName(profile.Inputs.Select(input => input.Name))
            });
        }
        return profile.Inputs.Count is > 0 and <= InputTesting.MaximumCandidates
            ? new(key, ValidName((string?)models[key].Attribute("name"), 96) ?? key, profile) : null;
    }

    private XElement? FindInputControl(string id, HashSet<string> visited)
    {
        if (visited.Count >= 16 || !visited.Add(id) || !models.TryGetValue(id, out var model) ||
            model.Elements("caps").Any(caps => InputRemoval.IsMatch((string?)caps.Attribute("remove") ?? "")))
            return null;
        var direct = model.Elements("controls").Elements("control").FirstOrDefault(control =>
            InputValue.TryParse((string?)control.Attribute("address") ?? "", out uint address) && address == 0x60);
        if (direct is not null)
            return direct;
        // Follow explicit model aliases, not shared templates containing generic MCCS values.
        foreach (var include in model.Elements("include"))
            if ((string?)include.Attribute("file") is { } alias && IsModelId(alias) && alias[..^4] == id[..^4] &&
                FindInputControl(alias, visited) is { } inherited)
                return inherited;
        return null;
    }

    private static string FamilyName(XElement model) =>
        ConnectorSuffix.Replace((string?)model.Attribute("name") ?? "", "").Trim();

    private static string? ValidName(string? name, int maximum = InputDisplayNames.MaximumLength)
    {
        var trimmed = name?.Trim();
        return trimmed is { Length: > 0 } && trimmed.Length <= maximum && !trimmed.Any(char.IsControl) ? trimmed : null;
    }
}
