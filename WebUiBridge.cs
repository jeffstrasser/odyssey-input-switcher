using System.Text.Json;

namespace ConnectedDisplayInputSelector;

internal enum WebUiCommandKind
{
    Ready, Refresh, SelectMonitor, SwitchInput,
    SetStartup, SetConfirmation, SetLogging, SaveDefault, ClearDefault,
    ReadDiagnostics, CheckUpdates, OpenLogFolder, Exit, DismissError, SaveInputs, ConfirmInput,
    QueryInputs, RestoreInputs, ImportPreviousInputs, ImportPresetInputs, ConfirmUpdate,
    StartInputTests, ResumeInputTests, SendInputTest, ObserveInputTest, ApplyInputTests, StopInputTests,
    ExportSettings, BrowseModels, ApplyModelProfile, RetryModelDatabase, SaveCustomModel, SkipInputTest,
    ChooseLibraryModel, NameLibraryModel, CancelModelDialog
}

internal sealed record WebInputEdit(string Id, string Name, string Value, bool Visible, bool Test = false);

internal sealed record WebUiCommand(WebUiCommandKind Kind, int? Index = null, int? Generation = null,
    bool? Checked = null, IReadOnlyList<WebInputEdit>? Inputs = null, int? RequestId = null, bool? Accepted = null,
    string? Observation = null, string? Manufacturer = null, string? Model = null);

internal static class WebUiBridge
{
    internal const string PageUrl = "https://app.connected-display.local/index.html";

    internal static WebUiCommand Parse(string source, string json)
    {
        if (!string.Equals(source, PageUrl, StringComparison.Ordinal))
            throw new InvalidOperationException("The request did not originate from the trusted app page.");
        if (json.Length > 1_000_000)
            throw new InvalidOperationException("The request is too large.");

        try
        {
            using var document = JsonDocument.Parse(json, new JsonDocumentOptions { MaxDepth = 3 });
            if (document.RootElement.ValueKind != JsonValueKind.Object)
                throw new InvalidOperationException("The request must be an object.");
            var properties = new Dictionary<string, JsonElement>(StringComparer.Ordinal);
            foreach (var property in document.RootElement.EnumerateObject())
                if (!properties.TryAdd(property.Name, property.Value))
                    throw new InvalidOperationException("The request contains duplicate properties.");
            if (!properties.TryGetValue("command", out var name) || name.ValueKind != JsonValueKind.String)
                throw new InvalidOperationException("The request has no command.");
            var command = name.GetString() switch
            {
                "ready" => WebUiCommandKind.Ready,
                "refresh" => WebUiCommandKind.Refresh,
                "selectMonitor" => WebUiCommandKind.SelectMonitor,
                "switchInput" => WebUiCommandKind.SwitchInput,
                "setStartup" => WebUiCommandKind.SetStartup,
                "setConfirmation" => WebUiCommandKind.SetConfirmation,
                "setLogging" => WebUiCommandKind.SetLogging,
                "saveDefault" => WebUiCommandKind.SaveDefault,
                "clearDefault" => WebUiCommandKind.ClearDefault,
                "readDiagnostics" => WebUiCommandKind.ReadDiagnostics,
                "checkUpdates" => WebUiCommandKind.CheckUpdates,
                "openLogFolder" => WebUiCommandKind.OpenLogFolder,
                "exit" => WebUiCommandKind.Exit,
                "dismissError" => WebUiCommandKind.DismissError,
                "saveInputs" => WebUiCommandKind.SaveInputs,
                "confirmInput" => WebUiCommandKind.ConfirmInput,
                "confirmUpdate" => WebUiCommandKind.ConfirmUpdate,
                "queryInputs" => WebUiCommandKind.QueryInputs,
                "restoreInputs" => WebUiCommandKind.RestoreInputs,
                "importPreviousInputs" => WebUiCommandKind.ImportPreviousInputs,
                "importPresetInputs" => WebUiCommandKind.ImportPresetInputs,
                "startInputTests" => WebUiCommandKind.StartInputTests,
                "resumeInputTests" => WebUiCommandKind.ResumeInputTests,
                "sendInputTest" => WebUiCommandKind.SendInputTest,
                "observeInputTest" => WebUiCommandKind.ObserveInputTest,
                "applyInputTests" => WebUiCommandKind.ApplyInputTests,
                "stopInputTests" => WebUiCommandKind.StopInputTests,
                "exportSettings" => WebUiCommandKind.ExportSettings,
                "browseModels" => WebUiCommandKind.BrowseModels,
                "applyModelProfile" => WebUiCommandKind.ApplyModelProfile,
                "retryModelDatabase" => WebUiCommandKind.RetryModelDatabase,
                "saveCustomModel" => WebUiCommandKind.SaveCustomModel,
                "skipInputTest" => WebUiCommandKind.SkipInputTest,
                "chooseLibraryModel" => WebUiCommandKind.ChooseLibraryModel,
                "nameLibraryModel" => WebUiCommandKind.NameLibraryModel,
                "cancelModelDialog" => WebUiCommandKind.CancelModelDialog,
                _ => throw new InvalidOperationException("The request command is not supported.")
            };
            if (command is WebUiCommandKind.ChooseLibraryModel or WebUiCommandKind.NameLibraryModel or WebUiCommandKind.CancelModelDialog)
            {
                int expectedFields = command == WebUiCommandKind.NameLibraryModel ? 4
                    : command == WebUiCommandKind.ChooseLibraryModel ? 3 : 2;
                if (properties.Count != expectedFields || !properties.TryGetValue("requestId", out var request) ||
                    request.ValueKind != JsonValueKind.Number || !request.TryGetInt32(out int requestId) || requestId <= 0)
                    throw new InvalidOperationException("The model dialog request is invalid.");
                if (command == WebUiCommandKind.ChooseLibraryModel)
                {
                    if (!properties.TryGetValue("index", out var choice) || choice.ValueKind != JsonValueKind.Number ||
                        !choice.TryGetInt32(out int index) || index < 0)
                        throw new InvalidOperationException("The model choice is invalid.");
                    return new(command, Index: index, RequestId: requestId);
                }
                if (command == WebUiCommandKind.CancelModelDialog)
                    return new(command, RequestId: requestId);
                if (!properties.TryGetValue("manufacturer", out var manufacturer) || manufacturer.ValueKind != JsonValueKind.String ||
                    !properties.TryGetValue("model", out var model) || model.ValueKind != JsonValueKind.String)
                    throw new InvalidOperationException("Enter a manufacturer and model name.");
                return new(command, RequestId: requestId, Manufacturer: manufacturer.GetString()?.Trim(), Model: model.GetString()?.Trim());
            }
            if (command is WebUiCommandKind.SendInputTest or WebUiCommandKind.ObserveInputTest or
                WebUiCommandKind.ApplyInputTests or WebUiCommandKind.StopInputTests or WebUiCommandKind.SkipInputTest)
            {
                bool indexedTest = command is WebUiCommandKind.SendInputTest or WebUiCommandKind.ObserveInputTest or WebUiCommandKind.SkipInputTest;
                bool checkedTest = command is WebUiCommandKind.SendInputTest or WebUiCommandKind.ApplyInputTests;
                bool observedTest = command == WebUiCommandKind.ObserveInputTest;
                bool needsGeneration = command == WebUiCommandKind.SendInputTest;
                int count = 2 + (indexedTest ? 1 : 0) + (checkedTest ? 1 : 0) + (observedTest ? 2 : 0) +
                    (needsGeneration ? 1 : 0);
                if (properties.Count != count ||
                    !properties.TryGetValue("requestId", out var testId) ||
                    testId.ValueKind != JsonValueKind.Number || !testId.TryGetInt32(out int requestValue) || requestValue <= 0)
                    throw new InvalidOperationException("The input test request is invalid.");
                int? testIndex = null;
                int? testGeneration = null;
                if (needsGeneration)
                {
                    if (!properties.TryGetValue("generation", out var testGenerationElement) ||
                        testGenerationElement.ValueKind != JsonValueKind.Number ||
                        !testGenerationElement.TryGetInt32(out int testGenerationValue) || testGenerationValue < 0)
                        throw new InvalidOperationException("The input test generation is invalid.");
                    testGeneration = testGenerationValue;
                }
                if (indexedTest)
                {
                    if (!properties.TryGetValue("index", out var index) || index.ValueKind != JsonValueKind.Number ||
                        !index.TryGetInt32(out int value) || value < 0)
                        throw new InvalidOperationException("The input test candidate is invalid.");
                    testIndex = value;
                }
                bool? testChecked = null;
                if (checkedTest)
                {
                    if (!properties.TryGetValue("checked", out var value) ||
                        value.ValueKind is not (JsonValueKind.True or JsonValueKind.False))
                        throw new InvalidOperationException("The input test setting is invalid.");
                    testChecked = value.GetBoolean();
                }
                bool? testAccepted = null;
                string? observation = null;
                if (observedTest)
                {
                    if (!properties.TryGetValue("accepted", out var accepted) ||
                        accepted.ValueKind is not (JsonValueKind.True or JsonValueKind.False) ||
                        !properties.TryGetValue("observation", out var text) || text.ValueKind != JsonValueKind.String)
                        throw new InvalidOperationException("The physical observation is invalid.");
                    testAccepted = accepted.GetBoolean();
                    observation = text.GetString();
                }
                return new(command, Index: testIndex, Generation: testGeneration, Checked: testChecked, RequestId: requestValue,
                    Accepted: testAccepted, Observation: observation);
            }
            bool indexed = command is WebUiCommandKind.SelectMonitor or WebUiCommandKind.SwitchInput or WebUiCommandKind.ApplyModelProfile;
            bool toggled = command is WebUiCommandKind.SetStartup or WebUiCommandKind.SetConfirmation or WebUiCommandKind.SetLogging;
            bool editsInputs = command is WebUiCommandKind.SaveInputs or WebUiCommandKind.QueryInputs or
                WebUiCommandKind.StartInputTests or WebUiCommandKind.ResumeInputTests or WebUiCommandKind.SaveCustomModel;
            bool confirmsInput = command == WebUiCommandKind.ConfirmInput;
            bool confirmsUpdate = command == WebUiCommandKind.ConfirmUpdate;
            bool requiresGeneration = command is not (WebUiCommandKind.Ready or WebUiCommandKind.Refresh or
                WebUiCommandKind.ConfirmInput or WebUiCommandKind.ConfirmUpdate);
            int expected = 1 + (requiresGeneration ? 1 : 0) + (indexed || toggled ? 1 : 0) +
                (editsInputs ? 2 : 0) + (confirmsInput ? 3 : 0) + (confirmsUpdate ? 2 : 0);
            if (properties.Count != expected)
                throw new InvalidOperationException("The request has unexpected or missing properties.");
            if (confirmsInput || confirmsUpdate)
            {
                if (!properties.TryGetValue("requestId", out var requestId) ||
                    requestId.ValueKind != JsonValueKind.Number || !requestId.TryGetInt32(out int requestValue) || requestValue <= 0 ||
                    !properties.TryGetValue("accepted", out var accepted) ||
                    accepted.ValueKind is not (JsonValueKind.True or JsonValueKind.False))
                    throw new InvalidOperationException("The confirmation response is invalid.");
                if (confirmsUpdate)
                    return new(command, RequestId: requestValue, Accepted: accepted.GetBoolean());
                if (!properties.TryGetValue("checked", out var suppress) ||
                    suppress.ValueKind is not (JsonValueKind.True or JsonValueKind.False))
                    throw new InvalidOperationException("The confirmation response is invalid.");
                return new(command, RequestId: requestValue, Checked: suppress.GetBoolean(), Accepted: accepted.GetBoolean());
            }
            if (!requiresGeneration)
                return new(command);
            if (!properties.TryGetValue("generation", out var generation) ||
                generation.ValueKind != JsonValueKind.Number ||
                !generation.TryGetInt32(out int generationValue) || generationValue < 0)
                throw new InvalidOperationException("The request generation is invalid.");
            int? indexValue = null;
            if (indexed)
            {
                if (!properties.TryGetValue("index", out var index) || index.ValueKind != JsonValueKind.Number ||
                    !index.TryGetInt32(out int value) || value < 0)
                    throw new InvalidOperationException("The request index is invalid.");
                indexValue = value;
            }
            bool? checkedValue = null;
            if (toggled || editsInputs)
            {
                if (!properties.TryGetValue("checked", out var value) ||
                    value.ValueKind is not (JsonValueKind.True or JsonValueKind.False))
                    throw new InvalidOperationException("The request setting is invalid.");
                checkedValue = value.GetBoolean();
            }
            List<WebInputEdit>? inputs = null;
            if (editsInputs)
            {
                if (!properties.TryGetValue("inputs", out var rows) || rows.ValueKind != JsonValueKind.Array)
                    throw new InvalidOperationException("The input configuration must be a list.");
                inputs = [];
                foreach (var row in rows.EnumerateArray())
                {
                    if (row.ValueKind != JsonValueKind.Object)
                        throw new InvalidOperationException("Each input must be an object.");
                    var fields = new Dictionary<string, JsonElement>(StringComparer.Ordinal);
                    foreach (var field in row.EnumerateObject())
                        if (!fields.TryAdd(field.Name, field.Value))
                            throw new InvalidOperationException("An input contains duplicate properties.");
                    bool selectTests = command == WebUiCommandKind.StartInputTests;
                    if (fields.Count != (selectTests ? 5 : 4) ||
                        !fields.TryGetValue("id", out var id) || id.ValueKind != JsonValueKind.String ||
                        !fields.TryGetValue("name", out var inputName) || inputName.ValueKind != JsonValueKind.String ||
                        !fields.TryGetValue("value", out var inputValue) || inputValue.ValueKind != JsonValueKind.String ||
                        !fields.TryGetValue("visible", out var visible) ||
                        visible.ValueKind is not (JsonValueKind.True or JsonValueKind.False))
                        throw new InvalidOperationException("An input has missing or unexpected fields.");
                    bool test = false;
                    if (selectTests)
                    {
                        if (!fields.TryGetValue("test", out var selected) ||
                            selected.ValueKind is not (JsonValueKind.True or JsonValueKind.False))
                            throw new InvalidOperationException("An input test selection is invalid.");
                        test = selected.GetBoolean();
                    }
                    inputs.Add(new(id.GetString()!, inputName.GetString()!, inputValue.GetString()!, visible.GetBoolean(), test));
                }
            }
            return new(command, indexValue, generationValue, checkedValue, inputs);
        }
        catch (JsonException error)
        {
            throw new InvalidOperationException("The request contains invalid JSON.", error);
        }
    }
}
