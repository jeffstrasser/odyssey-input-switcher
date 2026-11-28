using System.ComponentModel;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace ConnectedDisplayInputSelector;

[JsonConverter(typeof(JsonStringEnumConverter<InputTestOutcome>))]
internal enum InputTestOutcome { NotTested, InProgress, Inconclusive, ConfirmedWorking, ConfirmedNotWorking }

internal sealed class InputTestAttempt
{
    public DateTimeOffset Started { get; set; }
    public uint? Before { get; set; }
    public uint? After { get; set; }
    public bool WriteAccepted { get; set; }
    public bool WriteAttempted { get; set; }
    public uint Value { get; set; }
    public InputTestOutcome Outcome { get; set; }
    public string Observation { get; set; } = "";
    public List<string> Diagnostics { get; set; } = [];
}

internal sealed class InputTestCandidate
{
    public MonitorInput Input { get; set; } = new();
    public List<InputTestAttempt> Attempts { get; set; } = [];
    internal InputTestOutcome Outcome => Attempts.LastOrDefault()?.Outcome ?? InputTestOutcome.NotTested;
}

internal sealed class InputTestSession
{
    public int Version { get; set; } = 1;
    public string MonitorIdentity { get; set; } = "";
    public MonitorProfile Original { get; set; } = new();
    public List<InputTestCandidate> Candidates { get; set; } = [];
}

internal sealed record MonitorInputInquiry(MonitorProfile? Advertised, uint? Current, List<string> Diagnostics)
{
    internal string Summary()
    {
        string advertised = Advertised is null
            ? "Advertised inputs: unavailable; existing inputs are unchanged."
            : "Advertised inputs (unverified): " +
                string.Join(", ", Advertised.Inputs.Select(input => input.Value)) + ".";
        string current = Current is uint value
            ? $"Current input reported: 0x{value:X4}."
            : "Current input: unavailable.";
        return advertised + "\r\n" + current +
            " A reported current input is an unverified candidate, not a list of all inputs or proof of a physical port. See Diagnostics for inquiry details.";
    }
}

internal static class InputTesting
{
    internal const int MaximumCandidates = 32;

    internal static MonitorProfile Clone(MonitorProfile profile) =>
        JsonSerializer.Deserialize<MonitorProfile>(JsonSerializer.Serialize(profile))
        ?? throw new InvalidOperationException("The monitor profile could not be copied.");

    internal static MonitorProfile MergeInquiry(MonitorProfile existing, MonitorProfile advertised)
    {
        var merged = Clone(existing);
        merged.Source = InputConfigurationSource.Unknown;
        foreach (var candidate in advertised.Inputs)
            if (!merged.Inputs.Any(input => InputValue.TryParse(input.Value, out uint value) &&
                InputValue.TryParse(candidate.Value, out uint other) && value == other))
            {
                var copy = Clone(new MonitorProfile { Inputs = [candidate] }).Inputs[0];
                if (merged.Inputs.Any(input => input.Id == copy.Id))
                    copy.Id = Guid.NewGuid().ToString("N");
                copy.Name = MonitorProfiles.NextInputName(merged.Inputs.Select(input => input.Name));
                merged.Inputs.Add(copy);
            }
        MonitorProfiles.Validate(merged);
        return merged;
    }

    internal static InputTestSession Create(string identity, MonitorProfile profile,
        IEnumerable<string> selectedIds)
    {
        if (string.IsNullOrWhiteSpace(identity))
            throw new InvalidOperationException("Input testing needs a unique monitor identity.");
        MonitorProfiles.Validate(profile);
        var ids = selectedIds.ToHashSet(StringComparer.Ordinal);
        var chosen = profile.Inputs.Where(input => ids.Contains(input.Id)).ToArray();
        if (chosen.Length == 0 || chosen.Length > MaximumCandidates || chosen.Length != ids.Count ||
            chosen.Any(input => !InputValue.TryParse(input.Value, out _)))
            throw new InvalidOperationException($"Select 1-{MaximumCandidates} inputs with valid values to test.");
        if (chosen.Select(input => { InputValue.TryParse(input.Value, out uint value); return value; })
            .Distinct().Count() != chosen.Length)
            throw new InvalidOperationException("Duplicate values refer to the same command. Select one row per value.");
        var original = Clone(profile);
        return new()
        {
            MonitorIdentity = identity, Original = original,
            Candidates = original.Inputs.Where(input => ids.Contains(input.Id))
                .Select(input => new InputTestCandidate { Input = Clone(new() { Inputs = [input] }).Inputs[0] }).ToList()
        };
    }

    internal static void Save(string path, InputTestSession session)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        string temporary = path + "." + Guid.NewGuid().ToString("N") + ".tmp";
        try
        {
            File.WriteAllText(temporary, JsonSerializer.Serialize(session, new JsonSerializerOptions { WriteIndented = true }));
            File.Move(temporary, path, true);
        }
        finally { if (File.Exists(temporary)) File.Delete(temporary); }
    }

    internal static InputTestSession Load(string path, string identity)
    {
        var session = JsonSerializer.Deserialize<InputTestSession>(File.ReadAllText(path))
            ?? throw new InvalidOperationException("The saved test session is empty.");
        if (session.Version != 1 || string.IsNullOrWhiteSpace(session.MonitorIdentity) ||
            !session.MonitorIdentity.Equals(identity, StringComparison.OrdinalIgnoreCase) || session.Original is null)
            throw new InvalidOperationException("This test session belongs to another monitor or unsupported version.");
        MonitorProfiles.Validate(session.Original);
        if (session.Candidates is null || session.Candidates.Count is 0 or > MaximumCandidates)
            throw new InvalidOperationException("The saved test candidates are invalid.");
        var values = new HashSet<uint>();
        var ids = new HashSet<string>(StringComparer.Ordinal);
        foreach (var candidate in session.Candidates)
        {
            if (candidate is null || candidate.Attempts is null || candidate.Input is null ||
                !InputValue.TryParse(candidate.Input.Value, out uint value) || !values.Add(value) ||
                !ids.Add(candidate.Input.Id) || !session.Original.Inputs.Any(input =>
                    input.Id == candidate.Input.Id && InputValue.TryParse(input.Value, out uint original) && original == value))
                throw new InvalidOperationException("The saved test session contains mismatched candidates.");
            MonitorProfiles.Validate(new() { Inputs = [candidate.Input] });
            foreach (var attempt in candidate.Attempts)
            {
                ValidateEvidence(attempt, value);
                if (attempt.Outcome == InputTestOutcome.InProgress)
                {
                    attempt.Outcome = InputTestOutcome.Inconclusive;
                    attempt.Diagnostics.Add("The previous test was interrupted. No outcome was inferred.");
                }
            }
        }
        return session;
    }

    internal static async Task<uint?> ReadWithRetryAsync(IMonitorConnection monitor, Func<bool> current,
        List<string> diagnostics, CancellationToken cancellation, Func<TimeSpan, CancellationToken, Task>? delay = null)
    {
        delay ??= Task.Delay;
        for (int attempt = 0; attempt < 3; attempt++)
        {
            cancellation.ThrowIfCancellationRequested();
            if (!current())
            {
                diagnostics.Add("The selected monitor connection changed.");
                return null;
            }
            try
            {
                uint value = await Task.Run(monitor.ReadInput, cancellation);
                if (value > ushort.MaxValue)
                    throw new InvalidOperationException("The monitor reported an invalid current-input value.");
                if (!current())
                {
                    diagnostics.Add("The display connection changed during the read.");
                    return null;
                }
                return value;
            }
            catch (Exception error) when (error is Win32Exception or InvalidOperationException)
            {
                diagnostics.Add($"Input read {attempt + 1}/3: {error.Message}");
            }
            if (attempt < 2)
                await delay(TimeSpan.FromMilliseconds(400 * (attempt + 1)), cancellation);
        }
        return null;
    }

    internal static async Task<MonitorInputInquiry> QueryAsync(IMonitorConnection monitor, Func<bool> current,
        CancellationToken cancellation, Func<TimeSpan, CancellationToken, Task>? delay = null)
    {
        delay ??= Task.Delay;
        List<string> diagnostics = [];
        MonitorProfile? advertised = null;
        for (int attempt = 0; attempt < 3; attempt++)
        {
            cancellation.ThrowIfCancellationRequested();
            if (!current())
                throw new InvalidOperationException("The monitor connection changed during inquiry.");
            try
            {
                string capabilities = await Task.Run(monitor.ReadCapabilities, cancellation);
                diagnostics.Add("Raw capabilities (unverified): " + capabilities);
                advertised = MonitorProfiles.FromCapabilities(capabilities);
                break;
            }
            catch (Exception error) when (error is Win32Exception or InvalidOperationException)
            {
                diagnostics.Add($"Capabilities read {attempt + 1}/3: {error.Message}");
            }
            if (attempt < 2)
                await delay(TimeSpan.FromMilliseconds(400 * (attempt + 1)), cancellation);
        }
        uint? input = await ReadWithRetryAsync(monitor, current, diagnostics, cancellation, delay);
        if (input is uint value)
            diagnostics.Add($"Current input: 0x{value:X4}. This read does not establish physical input names or write mappings.");
        return new(advertised, input, diagnostics);
    }

    internal static async Task<InputTestAttempt> RunAsync(InputTestSession session, int index,
        IMonitorConnection monitor, Func<bool> current, Action persist, CancellationToken cancellation,
        Func<TimeSpan, CancellationToken, Task>? delay = null)
    {
        if ((uint)index >= session.Candidates.Count)
            throw new InvalidOperationException("Select an input test candidate.");
        var candidate = session.Candidates[index];
        if (candidate.Outcome == InputTestOutcome.InProgress || !InputValue.TryParse(candidate.Input.Value, out uint value))
            throw new InvalidOperationException("This input is already being tested or has an invalid value.");
        var result = new InputTestAttempt
        {
            Started = DateTimeOffset.UtcNow, Value = value, Outcome = InputTestOutcome.InProgress
        };
        candidate.Attempts.Add(result);
        // Persist intent before any hardware call; a crash cannot turn a partial test into success.
        persist();
        delay ??= Task.Delay;
        try
        {
            result.Before = await ReadWithRetryAsync(monitor, current, result.Diagnostics, cancellation, delay);
            if (result.Before is null)
                return result;
            cancellation.ThrowIfCancellationRequested();
            if (!current())
                return result;
            try
            {
                await Task.Run(() =>
                {
                    cancellation.ThrowIfCancellationRequested();
                    if (!current())
                        throw new InvalidOperationException("The selected monitor connection changed before the write.");
                    result.WriteAttempted = true;
                    monitor.WriteInput(value);
                }, cancellation);
                result.WriteAccepted = true;
                result.Diagnostics.Add($"Windows accepted one write of 0x{value:X4}. Physical selection is not yet confirmed.");
            }
            catch (Exception error) when (error is Win32Exception or InvalidOperationException)
            {
                result.Diagnostics.Add("Write response: " + error.Message +
                    " The monitor may have switched before disconnecting; no retry was sent.");
            }
            persist();
            await delay(TimeSpan.FromSeconds(3), cancellation);
            result.After = await ReadWithRetryAsync(monitor, current, result.Diagnostics, cancellation, delay);
            if (result.After is uint after)
                result.Diagnostics.Add($"Readback 0x{after:X4}; a readback is not proof of physical input selection.");
            return result;
        }
        finally
        {
            result.Outcome = InputTestOutcome.Inconclusive;
            persist();
        }
    }

    internal static void Confirm(InputTestCandidate candidate, bool worked, string observedName)
    {
        var attempt = candidate.Attempts.LastOrDefault()
            ?? throw new InvalidOperationException("Send a test before confirming its result.");
        string name = observedName.Trim();
        if (name.Length is 0 or > InputDisplayNames.MaximumLength || name.Any(char.IsControl))
            throw new InvalidOperationException("Name the physical input you observed (1-48 characters).");
        if (attempt.Outcome != InputTestOutcome.Inconclusive)
            throw new InvalidOperationException("Only a completed test can receive an observation.");
        if (!attempt.WriteAttempted || attempt.Before is null)
            throw new InvalidOperationException("No preflight-checked input command was recorded. Keep this test inconclusive.");
        if (attempt.Before == attempt.Value)
            throw new InvalidOperationException(
                "This value was already selected before the test. Test from another physical input before confirming a switch or failure.");
        if (!worked && (!attempt.WriteAccepted || attempt.After is null || attempt.Before is null ||
            attempt.After != attempt.Before))
            throw new InvalidOperationException("The command or connection outcome is uncertain. Keep this test inconclusive.");
        attempt.Observation = name;
        attempt.Outcome = worked ? InputTestOutcome.ConfirmedWorking : InputTestOutcome.ConfirmedNotWorking;
        if (worked)
            candidate.Input.Name = name;
    }

    internal static void ValidateEvidence(InputTestAttempt? attempt, uint value)
    {
        if (attempt is null || attempt.Diagnostics is null || attempt.Diagnostics.Any(line => line is null) ||
            attempt.Observation is null || !Enum.IsDefined(attempt.Outcome) || attempt.Value != value ||
            attempt.Before > ushort.MaxValue || attempt.After > ushort.MaxValue ||
            (attempt.WriteAccepted && !attempt.WriteAttempted))
            throw new InvalidOperationException("The saved test evidence is invalid.");
        if (attempt.Outcome is InputTestOutcome.ConfirmedWorking or InputTestOutcome.ConfirmedNotWorking &&
            (!attempt.WriteAttempted || attempt.Before is null || attempt.Before == value ||
                string.IsNullOrWhiteSpace(attempt.Observation) ||
                attempt.Observation.Length > InputDisplayNames.MaximumLength || attempt.Observation.Any(char.IsControl)))
            throw new InvalidOperationException("Saved confirmation lacks a completed transition and physical observation.");
        if (attempt.Outcome == InputTestOutcome.ConfirmedNotWorking &&
            (!attempt.WriteAccepted || attempt.After is null || attempt.Before != attempt.After))
            throw new InvalidOperationException("The saved failure has an inconclusive command or readback.");
    }

    internal static MonitorProfile Propose(InputTestSession session, bool excludeFailures, MonitorProfile? current = null)
    {
        var proposed = Clone(current ?? session.Original);
        proposed.Source = InputConfigurationSource.Unknown;
        foreach (var candidate in session.Candidates)
        {
            var input = proposed.Inputs.SingleOrDefault(item => item.Id == candidate.Input.Id &&
                InputValue.TryParse(item.Value, out uint value) &&
                InputValue.TryParse(candidate.Input.Value, out uint tested) && value == tested)
                ?? throw new InvalidOperationException("An input changed since testing. Start a new test for its current value.");
            input.TestEvidence = candidate.Attempts.Where(attempt => attempt.Outcome != InputTestOutcome.InProgress)
                .ToList();
            if (candidate.Outcome == InputTestOutcome.ConfirmedWorking)
                input.Name = candidate.Input.Name;
            if (excludeFailures && candidate.Outcome == InputTestOutcome.ConfirmedNotWorking)
                input.Visible = false;
        }
        return Clone(proposed);
    }

    internal static MonitorProfile ValidatedConfiguration(InputTestSession session, MonitorProfile baseline)
    {
        MonitorProfiles.Validate(session.Original);
        MonitorProfiles.Validate(baseline);
        foreach (var candidate in session.Candidates)
        {
            if (!InputValue.TryParse(candidate.Input.Value, out uint tested))
                throw new InvalidOperationException("The test candidate has an invalid input value.");
            foreach (var attempt in candidate.Attempts)
                ValidateEvidence(attempt, tested);
        }
        var validated = new MonitorProfile { Source = InputConfigurationSource.UserConfigured };
        foreach (var original in session.Original.Inputs)
        {
            bool hasValue = InputValue.TryParse(original.Value, out uint value);
            var candidate = hasValue ? session.Candidates.FirstOrDefault(item =>
                InputValue.TryParse(item.Input.Value, out uint tested) && tested == value) : null;
            if (candidate?.Outcome == InputTestOutcome.ConfirmedNotWorking)
                continue;
            if (candidate?.Outcome == InputTestOutcome.ConfirmedWorking)
            {
                var input = Clone(new() { Inputs = [original] }).Inputs[0];
                input.Name = original.Id == candidate.Input.Id ? candidate.Input.Name : original.Name;
                input.TestEvidence = candidate.Attempts.ToList();
                validated.Inputs.Add(input);
            }
            else if (baseline.CanSwitch && baseline.Inputs.FirstOrDefault(input => input.Id == original.Id &&
                (hasValue ? InputValue.TryParse(input.Value, out uint saved) && saved == value
                    : input.Value.Trim() == original.Value.Trim())) is { } previous)
                validated.Inputs.Add(Clone(new() { Inputs = [previous] }).Inputs[0]);
        }
        MonitorProfiles.Validate(validated);
        return Clone(validated);
    }
}
