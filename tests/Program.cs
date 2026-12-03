using System.Runtime.InteropServices;
using System.Diagnostics;
using System.Formats.Tar;
using System.IO.Compression;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using ConnectedDisplayInputSelector;

if (args.Length == 2 && args[0] == "--update-wait-test")
{
    File.WriteAllText(args[1], "ready");
    Thread.Sleep(TimeSpan.FromMinutes(5));
    return;
}

void DeleteWebViewDataDirectory(string path)
{
    for (int attempt = 0; Directory.Exists(path); attempt++)
    {
        try { Directory.Delete(path, recursive: true); }
        catch (Exception error) when (attempt < 39 && error is IOException or UnauthorizedAccessException)
        {
            Thread.Sleep(250);
        }
    }
}

if (args.Contains("--web-tray-smoke"))
{
    Exception? failure = null;
    string dataDirectory = Path.Combine(Path.GetTempPath(), "connected-display-web-tray-" + Guid.NewGuid().ToString("N"));
    var thread = new Thread(() =>
    {
        var flags = System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic;
        using var form = new MainForm(startInTray: true, settingsDirectory: dataDirectory, useWebUi: true);
        using var timer = new System.Windows.Forms.Timer { Interval = 100 };
        typeof(MainForm).GetField("initializationQueued", flags)!.SetValue(form, true);
        timer.Tick += async (_, _) =>
        {
            timer.Stop();
            try
            {
                if (form.Visible)
                    throw new InvalidOperationException("Tray startup showed the main window.");
                using var monitor = new NativeMonitor(0, "Test monitor", "Test monitor", "test");
                var confirmation = (Task<(DialogResult Result, bool SuppressFuture)>)typeof(MainForm)
                    .GetMethod("ConfirmInputSwitchAsync", flags)!.Invoke(form, [monitor, 0, 5u])!;
                for (int attempt = 0; attempt < 200 &&
                    !(bool)typeof(MainForm).GetField("webUiReady", flags)!.GetValue(form)!; attempt++)
                    await Task.Delay(50);
                if (!form.Visible || !(bool)typeof(MainForm).GetField("webUiReady", flags)!.GetValue(form)!)
                    throw new InvalidOperationException("Tray confirmation did not initialize the existing main window.");
                var host = (WebUiHost)typeof(MainForm).GetField("webUi", flags)!.GetValue(form)!;
                var view = host.Controls.OfType<Microsoft.Web.WebView2.WinForms.WebView2>().Single();
                for (int attempt = 0; attempt < 100; attempt++)
                {
                    if (await view.CoreWebView2.ExecuteScriptAsync("document.getElementById('switch-dialog').open") == "true")
                    {
                        await view.CoreWebView2.ExecuteScriptAsync("document.getElementById('cancel-switch').click()");
                        break;
                    }
                    if (attempt == 99)
                        throw new TimeoutException("Tray switch confirmation did not appear.");
                    await Task.Delay(50);
                }
                if ((await confirmation.WaitAsync(TimeSpan.FromSeconds(5))).Result != DialogResult.Cancel)
                    throw new InvalidOperationException("The tray switch confirmation was not canceled.");
            }
            catch (Exception error) { failure = error; }
            finally { Application.ExitThread(); }
        };
        form.Show();
        timer.Start();
        Application.Run();
    });
    thread.SetApartmentState(ApartmentState.STA);
    thread.Start();
    thread.Join();
    DeleteWebViewDataDirectory(dataDirectory);
    if (failure is not null)
        throw new InvalidOperationException("WebView2 tray startup smoke test failed.", failure);
    Console.WriteLine("PASS: Tray-only startup opens the main window for an in-window confirmation.");
    return;
}

if (args.Contains("--web-main-smoke"))
{
    Exception? failure = null;
    bool ready = false;
    string dataDirectory = Path.Combine(Path.GetTempPath(), "connected-display-web-main-" + Guid.NewGuid().ToString("N"));
    var thread = new Thread(() =>
    {
        var flags = System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic;
        using var form = new MainForm(settingsDirectory: dataDirectory, useWebUi: true);
        using var timer = new System.Windows.Forms.Timer { Interval = 100 };
        typeof(MainForm).GetField("initializationQueued", flags)!.SetValue(form, true);
        int ticks = 0;
        bool started = false;
        timer.Tick += async (_, _) =>
        {
            if ((bool)typeof(MainForm).GetField("webUiReady", flags)!.GetValue(form)!)
            {
                timer.Stop();
                try
                {
                    var host = (WebUiHost)typeof(MainForm).GetField("webUi", flags)!.GetValue(form)!;
                    ready = host.Visible && !form.MainMenuStrip!.Visible &&
                        !form.Controls.OfType<TableLayoutPanel>().Single().Visible;
                    var view = host.Controls.OfType<Microsoft.Web.WebView2.WinForms.WebView2>().Single();
                    string compactLayout = await view.CoreWebView2.ExecuteScriptAsync("""
                        (() => {
                          const home = document.getElementById("home");
                          const settings = document.getElementById("settings-view");
                          const error = document.getElementById("error-panel");
                          const cards = document.getElementById("inputs");
                          const monitorStatus = document.getElementById("monitor-status");
                          const status = document.getElementById("status");
                          const empty = document.getElementById("empty");
                          const original = {
                            home: home.hidden, settings: settings.hidden, error: error.hidden,
                            cards: [...cards.childNodes], monitorStatus: monitorStatus.textContent,
                            status: status.textContent, empty: empty.textContent
                          };
                          try {
                            home.hidden = false;
                            settings.hidden = true;
                            error.hidden = true;
                            monitorStatus.textContent = "Selected automatically";
                            status.textContent = "Ready";
                            empty.textContent = "";
                            return [3, 6].every(count => {
                              cards.replaceChildren(...Array.from({ length: count }, (_, index) => {
                                const button = document.createElement("button");
                                button.className = "card";
                                button.textContent = ["DisplayPort", "HDMI", "Micro HDMI"][index % 3];
                                return button;
                              }));
                              return document.documentElement.scrollHeight <= innerHeight &&
                                document.documentElement.scrollWidth <= innerWidth &&
                                [...cards.children, document.querySelector("footer")].every(element => {
                                  const bounds = element.getBoundingClientRect();
                                  return bounds.top >= 0 && bounds.bottom <= innerHeight &&
                                    bounds.left >= 0 && bounds.right <= innerWidth;
                                });
                            });
                          } finally {
                            home.hidden = original.home;
                            settings.hidden = original.settings;
                            error.hidden = original.error;
                            cards.replaceChildren(...original.cards);
                            monitorStatus.textContent = original.monitorStatus;
                            status.textContent = original.status;
                            empty.textContent = original.empty;
                          }
                        })()
                        """);
                    if (compactLayout != "true")
                        throw new InvalidOperationException("The main controls do not fit in the existing window without scrolling.");
                    string generalLayout = await view.CoreWebView2.ExecuteScriptAsync("""
                        (() => {
                          const home = document.getElementById("home");
                          const settings = document.getElementById("settings-view");
                          const error = document.getElementById("error-panel");
                          const details = document.getElementById("monitor-details");
                          const modelStatus = document.getElementById("model-profile-status");
                          const selectedTab = document.querySelector('[data-advanced-tab][aria-pressed="true"]');
                          const original = {
                            home: home.hidden, settings: settings.hidden, error: error.hidden,
                            details: details.textContent, modelStatus: modelStatus.textContent,
                            tab: selectedTab ? selectedTab.dataset.advancedTab : "general"
                          };
                          try {
                            home.hidden = true;
                            settings.hidden = false;
                            error.hidden = true;
                            showTab("general");
                            const nav = document.getElementById("advanced-nav");
                            const general = [
                              "Selected: Samsung Odyssey G9\nSaved default: Samsung Odyssey G9",
                              "Selected: Samsung Odyssey G9\nSaved default: DISPLAY\\SAM773D\\5&12345678&0&UID123456789"
                            ].map(text => {
                              details.textContent = text;
                              return document.documentElement.scrollHeight <= innerHeight &&
                                document.documentElement.scrollWidth <= innerWidth;
                            });
                            const advancedNavHidden = getComputedStyle(nav).display === "none";
                            showTab("advanced");
                            modelStatus.textContent = "Using the selected model profile.";
                            return {
                              advancedNavHidden,
                              general,
                              advancedNavVisible: getComputedStyle(nav).display !== "none",
                              advancedFits: document.documentElement.scrollHeight <= innerHeight &&
                                document.documentElement.scrollWidth <= innerWidth,
                              advancedHeight: document.documentElement.scrollHeight,
                              viewport: innerHeight
                            };
                          } finally {
                            details.textContent = original.details;
                            modelStatus.textContent = original.modelStatus;
                            showTab(original.tab);
                            home.hidden = original.home;
                            settings.hidden = original.settings;
                            error.hidden = original.error;
                          }
                        })()
                        """);
                    using (var layout = JsonDocument.Parse(generalLayout))
                    {
                        if (!layout.RootElement.GetProperty("advancedNavHidden").GetBoolean() ||
                            !layout.RootElement.GetProperty("general").EnumerateArray().All(result => result.GetBoolean()) ||
                            !layout.RootElement.GetProperty("advancedNavVisible").GetBoolean() ||
                            !layout.RootElement.GetProperty("advancedFits").GetBoolean())
                            throw new InvalidOperationException("Settings do not fit without scrolling: " + generalLayout);
                    }
                    typeof(MainForm).GetMethod("HandleWebCommand", flags)!.Invoke(form,
                        [new WebUiCommand(WebUiCommandKind.SwitchInput, Index: 0,
                            Generation: (int)typeof(MainForm).GetField("webStateGeneration", flags)!.GetValue(form)!)]);
                    if (await view.CoreWebView2.ExecuteScriptAsync(
                        "document.querySelector('[data-advanced-tab=\"development\"]') === null && document.getElementById('development') === null") != "true")
                        throw new InvalidOperationException("Development settings remain visible in the web UI.");
                    string expectedVersion = JsonSerializer.Serialize(
                        $"Build version: {ReleaseUpdater.FormatVersion(ReleaseUpdater.CurrentVersion)}");
                    string footerFits = await view.CoreWebView2.ExecuteScriptAsync($$"""
                        (() => {
                          document.getElementById('settings').click();
                          const footer = document.getElementById('settings-version');
                          const fits = ['general', 'inputs', 'advanced', 'diagnostics'].every(tab => {
                            showTab(tab);
                            const panel = [...document.querySelectorAll('.settings-panel')].find(item => !item.hidden);
                            const rect = footer.getBoundingClientRect();
                            return footer.textContent === {{expectedVersion}} && rect.height > 0 &&
                              rect.top >= panel.getBoundingClientRect().bottom &&
                              rect.right <= document.documentElement.clientWidth &&
                              parseFloat(getComputedStyle(footer).fontSize) < parseFloat(getComputedStyle(document.body).fontSize);
                          });
                          document.getElementById('back').click();
                          return fits;
                        })()
                        """);
                    if (footerFits != "true")
                        throw new InvalidOperationException("The web build-version footer is missing or overlaps Settings content.");
                    async Task WaitForDialog(string id)
                    {
                        for (int attempt = 0; attempt < 100; attempt++)
                        {
                            if (await view.CoreWebView2.ExecuteScriptAsync($"document.getElementById('{id}').open") == "true")
                            {
                                if (Application.OpenForms.Cast<Form>().Count(open => open.Visible && open.TopLevel) != 1)
                                    throw new InvalidOperationException("An additional application window appeared.");
                                string fits = await view.CoreWebView2.ExecuteScriptAsync(
                                    $"(() => {{ const r = document.getElementById('{id}').getBoundingClientRect(); " +
                                    "return r.width <= innerWidth && r.height <= innerHeight; })()");
                                if (fits != "true")
                                    throw new InvalidOperationException("An in-window dialog exceeds the viewport: " + id);
                                return;
                            }
                            await Task.Delay(50);
                        }
                        throw new TimeoutException("The in-window dialog did not appear: " + id);
                    }
                    async Task CancelDialog(string id, string button)
                    {
                        await WaitForDialog(id);
                        await view.CoreWebView2.ExecuteScriptAsync($"document.getElementById('{button}').click()");
                    }
                    using var monitor = new NativeMonitor(0, "Test monitor", "Test monitor", "test");
                    form.Hide();
                    var switchTask = (Task<(DialogResult Result, bool SuppressFuture)>)typeof(MainForm)
                        .GetMethod("ConfirmInputSwitchAsync", flags)!.Invoke(form, [monitor, 0, 5u])!;
                    if (!form.Visible)
                        throw new InvalidOperationException("Tray confirmation did not show the existing main window.");
                    await CancelDialog("switch-dialog", "cancel-switch");
                    if ((await switchTask.WaitAsync(TimeSpan.FromSeconds(5))).Result != DialogResult.Cancel)
                        throw new InvalidOperationException("Canceling the in-window switch confirmation failed.");
                    switchTask = (Task<(DialogResult Result, bool SuppressFuture)>)typeof(MainForm)
                        .GetMethod("ConfirmInputSwitchAsync", flags)!.Invoke(form, [monitor, 0, 5u])!;
                    form.Hide();
                    if ((await switchTask.WaitAsync(TimeSpan.FromSeconds(5))).Result != DialogResult.Cancel)
                        throw new InvalidOperationException("Hiding the main window did not cancel the pending switch.");
                    form.Show();
                    typeof(MainForm).GetField("stale", flags)!.SetValue(form, false);
                    var keepTask = (Task<(DialogResult Result, bool SuppressFuture)>)typeof(MainForm)
                        .GetMethod("ConfirmSwitchedInputAsync", flags)!.Invoke(form, [monitor, 0, 5u, 15u])!;
                    await WaitForDialog("switch-dialog");
                    if (await view.CoreWebView2.ExecuteScriptAsync(
                        "document.getElementById('suppression-label').textContent === \"Don't confirm again for this input\"") != "true")
                        throw new InvalidOperationException("The post-switch prompt lacks its per-input checkbox.");
                    typeof(MainForm).GetMethod("HandleWebCommand", flags)!.Invoke(form,
                        [new WebUiCommand(WebUiCommandKind.ConfirmInput, RequestId: int.MaxValue, Accepted: true, Checked: false)]);
                    if (keepTask.IsCompleted)
                        throw new InvalidOperationException("A stale response accepted a post-switch prompt.");
                    await view.CoreWebView2.ExecuteScriptAsync("document.getElementById('confirm-switch').click()");
                    if ((await keepTask.WaitAsync(TimeSpan.FromSeconds(5))).Result != DialogResult.Yes)
                        throw new InvalidOperationException("Post-switch confirmation did not keep the input.");
                    var timeoutStarted = Stopwatch.StartNew();
                    keepTask = (Task<(DialogResult Result, bool SuppressFuture)>)typeof(MainForm)
                        .GetMethod("ConfirmSwitchedInputAsync", flags)!.Invoke(form, [monitor, 0, 5u, 15u])!;
                    await WaitForDialog("switch-dialog");
                    if ((await keepTask.WaitAsync(TimeSpan.FromSeconds(15))).Result == DialogResult.Yes ||
                        timeoutStarted.Elapsed < TimeSpan.FromSeconds(9.5) || timeoutStarted.Elapsed > TimeSpan.FromSeconds(12))
                        throw new InvalidOperationException("Post-switch confirmation did not expire after 10 seconds.");
                    keepTask = (Task<(DialogResult Result, bool SuppressFuture)>)typeof(MainForm)
                        .GetMethod("ConfirmSwitchedInputAsync", flags)!.Invoke(form, [monitor, 0, 5u, 15u])!;
                    await WaitForDialog("switch-dialog");
                    form.Hide();
                    if ((await keepTask.WaitAsync(TimeSpan.FromSeconds(5))).Result == DialogResult.Yes)
                        throw new InvalidOperationException("Hiding the window kept an unconfirmed input.");
                    form.Show();
                    var update = new ReleaseUpdate(new Version(99, 0), new Uri("https://example.invalid/update"), "");
                    var updateTask = (Task<bool>)typeof(MainForm).GetMethod("ConfirmUpdateAsync", flags)!
                        .Invoke(form, [update])!;
                    await CancelDialog("update-dialog", "cancel-update");
                    if (await updateTask.WaitAsync(TimeSpan.FromSeconds(5)))
                        throw new InvalidOperationException("Canceling the in-window update confirmation failed.");
                    updateTask = (Task<bool>)typeof(MainForm).GetMethod("ConfirmUpdateAsync", flags)!
                        .Invoke(form, [update])!;
                    typeof(MainForm).GetMethod("HandleWebCommand", flags)!.Invoke(form,
                        [new WebUiCommand(WebUiCommandKind.ConfirmUpdate, RequestId: int.MaxValue, Accepted: true)]);
                    if (updateTask.IsCompleted)
                        throw new InvalidOperationException("A stale update response accepted an active request.");
                    await CancelDialog("update-dialog", "confirm-update");
                    if (!await updateTask.WaitAsync(TimeSpan.FromSeconds(5)))
                        throw new InvalidOperationException("Accepting the in-window update confirmation failed.");
                    var libraryEntry = new MonitorModelEntry("Custom maker", "Custom model",
                        new MonitorProfile { Inputs = [new() { Id = "a", Name = "HDMI", Value = "5" }] });
                    var modelTask = (Task<MonitorModelEntry?>)typeof(MainForm).GetMethod("ShowWebModelDialogAsync", flags)!
                        .Invoke(form, [new[] { libraryEntry }, null, null, null])!;
                    await WaitForDialog("model-dialog");
                    typeof(MainForm).GetMethod("HandleWebCommand", flags)!.Invoke(form,
                        [new WebUiCommand(WebUiCommandKind.ChooseLibraryModel, Index: 0, RequestId: int.MaxValue)]);
                    if (modelTask.IsCompleted)
                        throw new InvalidOperationException("A stale model response accepted a current dialog.");
                    await view.CoreWebView2.ExecuteScriptAsync(
                        "document.getElementById('manufacturer-choice').selectedIndex=0;" +
                        "document.getElementById('manufacturer-choice').dispatchEvent(new Event('change'));" +
                        "document.getElementById('library-model-choice').selectedIndex=0;" +
                        "document.getElementById('library-model-choice').dispatchEvent(new Event('change'));" +
                        "document.getElementById('confirm-model').click()");
                    if (await modelTask.WaitAsync(TimeSpan.FromSeconds(5)) != libraryEntry)
                        throw new InvalidOperationException("The in-window model browser did not return the chosen model.");
                    modelTask = (Task<MonitorModelEntry?>)typeof(MainForm).GetMethod("ShowWebModelDialogAsync", flags)!
                        .Invoke(form, [Array.Empty<MonitorModelEntry>(), libraryEntry.Profile, null, null])!;
                    await WaitForDialog("model-dialog");
                    await view.CoreWebView2.ExecuteScriptAsync(
                        "document.getElementById('manufacturer-name').value='My maker';" +
                        "document.getElementById('model-name').value='My model';" +
                        "document.getElementById('model-name').dispatchEvent(new Event('input'));" +
                        "document.getElementById('confirm-model').click()");
                    var namedModel = await modelTask.WaitAsync(TimeSpan.FromSeconds(5));
                    if (namedModel?.Manufacturer != "My maker" || namedModel.Model != "My model")
                        throw new InvalidOperationException("The in-window custom naming dialog did not return its mapping.");
                    var testProfile = new MonitorProfile { Inputs =
                        [new MonitorInput { Id = "fake", Name = "HDMI", Value = "5" }] };
                    var session = InputTesting.Create("fake-monitor", testProfile, ["fake"]);
                    var testController = new WebInputTestController(session, new FakeMonitor(), () => true,
                        () => { }, testProfile, () => { });
                    typeof(MainForm).GetField("webInputTests", flags)!.SetValue(form, testController);
                    typeof(MainForm).GetField("webInputTestId", flags)!.SetValue(form, 1);
                    typeof(MainForm).GetField("confirming", flags)!.SetValue(form, true);
                    typeof(MainForm).GetMethod("PublishWebState", flags)!.Invoke(form, null);
                    await CancelDialog("test-dialog", "test-stop");
                    for (int attempt = 0; attempt < 100 &&
                        typeof(MainForm).GetField("webInputTests", flags)!.GetValue(form) is not null; attempt++)
                        await Task.Delay(50);
                    if (typeof(MainForm).GetField("webInputTests", flags)!.GetValue(form) is not null)
                        throw new InvalidOperationException("The guided test did not stop inside the main window.");
                    session = InputTesting.Create("fake-monitor", testProfile, ["fake"]);
                    var fakeMonitor = new FakeMonitor { LastValue = 15 };
                    testController = new WebInputTestController(session, fakeMonitor, () => true,
                        () => { }, testProfile,
                        () => typeof(MainForm).GetMethod("PublishWebState", flags)!.Invoke(form, null),
                        (_, token) => { token.ThrowIfCancellationRequested(); return Task.CompletedTask; });
                    typeof(MainForm).GetField("webInputTests", flags)!.SetValue(form, testController);
                    typeof(MainForm).GetField("webInputTestId", flags)!.SetValue(form, 2);
                    typeof(MainForm).GetField("confirming", flags)!.SetValue(form, true);
                    typeof(MainForm).GetMethod("PublishWebState", flags)!.Invoke(form, null);
                    await WaitForDialog("test-dialog");
                    int staleGeneration = (int)typeof(MainForm).GetField("webStateGeneration", flags)!.GetValue(form)! - 1;
                    typeof(MainForm).GetMethod("HandleWebCommand", flags)!.Invoke(form,
                        [new WebUiCommand(WebUiCommandKind.SendInputTest, Index: 0, Generation: staleGeneration,
                            Checked: true, RequestId: 2)]);
                    if (fakeMonitor.Writes != 0 || testController.Running)
                        throw new InvalidOperationException("A stale test request reached the monitor.");
                    for (int attempt = 0; attempt < 100; attempt++)
                    {
                        string pageGeneration = await view.CoreWebView2.ExecuteScriptAsync("generation");
                        string currentGeneration = ((int)typeof(MainForm).GetField("webStateGeneration", flags)!.GetValue(form)!)
                            .ToString(System.Globalization.CultureInfo.InvariantCulture);
                        if (pageGeneration == currentGeneration)
                            break;
                        if (attempt == 99)
                            throw new TimeoutException("The guided test did not receive its latest state.");
                        await Task.Delay(50);
                    }
                    await view.CoreWebView2.ExecuteScriptAsync(
                        "document.getElementById('test-recovery').checked=true;" +
                        "document.getElementById('test-recovery').dispatchEvent(new Event('change'));" +
                        "document.getElementById('test-send').click()");
                    for (int attempt = 0; attempt < 100 && (fakeMonitor.Writes == 0 || testController.Running); attempt++)
                        await Task.Delay(50);
                    if (fakeMonitor.Writes != 1 || session.Candidates[0].Outcome != InputTestOutcome.Inconclusive)
                        throw new InvalidOperationException("The guided web test did not perform exactly one fake, inconclusive write.");
                    await view.CoreWebView2.ExecuteScriptAsync(
                        "document.getElementById('test-observation').value='HDMI';" +
                        "document.getElementById('test-observation').dispatchEvent(new Event('input'));" +
                        "document.getElementById('test-worked').click()");
                    for (int attempt = 0; attempt < 100 &&
                        session.Candidates[0].Outcome != InputTestOutcome.ConfirmedWorking; attempt++)
                        await Task.Delay(50);
                    if (session.Candidates[0].Outcome != InputTestOutcome.ConfirmedWorking)
                        throw new InvalidOperationException("The guided test did not record the physical observation.");
                    await view.CoreWebView2.ExecuteScriptAsync("document.getElementById('test-apply').click()");
                    for (int attempt = 0; attempt < 100 &&
                        typeof(MainForm).GetField("webInputTests", flags)!.GetValue(form) is not null; attempt++)
                        await Task.Delay(50);
                    var proposal = (MonitorProfile?)typeof(MainForm).GetField("activeProfile", flags)!.GetValue(form);
                    if (proposal is null || proposal.Configured ||
                        proposal.Inputs[0].TestEvidence.Single().Outcome != InputTestOutcome.ConfirmedWorking)
                        throw new InvalidOperationException("The guided test did not load an unreviewed proposal.");
                    using var odyssey = new NativeMonitor(0, "G93SD", "G93SD", @"\\?\DISPLAY#SAM773D#test");
                    var fakeInventory = new MonitorInventory();
                    fakeInventory.Monitors.AddRange([monitor, odyssey]);
                    typeof(MainForm).GetField("inventory", flags)!.SetValue(form, fakeInventory);
                    var monitorSelector = (ComboBox)typeof(MainForm).GetField("monitors", flags)!.GetValue(form)!;
                    typeof(MainForm).GetField("stale", flags)!.SetValue(form, false);
                    monitorSelector.Items.AddRange([monitor, odyssey]);
                    monitorSelector.SelectedIndex = -1;
                    typeof(MainForm).GetMethod("UpdateControls", flags)!.Invoke(form, null);
                    for (int attempt = 0; attempt < 100; attempt++)
                    {
                        if (await view.CoreWebView2.ExecuteScriptAsync(
                            "document.getElementById('model-monitor').options.length === 3 && !document.getElementById('model-monitor').disabled") == "true")
                            break;
                        if (attempt == 99)
                            throw new TimeoutException("The model page did not offer a display selector when no display was selected.");
                        await Task.Delay(50);
                    }
                    await view.CoreWebView2.ExecuteScriptAsync(
                        "document.getElementById('model-monitor').value='1';" +
                        "document.getElementById('model-monitor').dispatchEvent(new Event('change'))");
                    for (int attempt = 0; attempt < 100; attempt++)
                    {
                        if (monitorSelector.SelectedIndex == 1 && await view.CoreWebView2.ExecuteScriptAsync(
                            "!document.getElementById('browse-models').disabled && document.getElementById('model-monitor').value === '1'") == "true")
                            break;
                        if (attempt == 99)
                            throw new TimeoutException("Selecting a display in model profiles did not enable the model browser.");
                        await Task.Delay(50);
                    }
                    if (((MonitorProfile)typeof(MainForm).GetField("activeProfile", flags)!.GetValue(form)!).Source !=
                        InputConfigurationSource.BuiltInModel)
                        throw new InvalidOperationException("The selected Odyssey did not receive its built-in default.");
                    typeof(MainForm).GetField("preferences", flags)!.SetValue(form, new Preferences());
                    typeof(MainForm).GetField("defaultSetupPending", flags)!.SetValue(form, true);
                    typeof(MainForm).GetMethod("PresentMonitorSetup", flags)!.Invoke(form, null);
                    for (int attempt = 0; attempt < 100; attempt++)
                    {
                        if (await view.CoreWebView2.ExecuteScriptAsync(
                            "!document.getElementById('model-settings').hidden && " +
                            "document.getElementById('model-profile-status').textContent.includes('Recommended default:')") == "true")
                            break;
                        if (attempt == 99)
                            throw new TimeoutException("First-time setup did not show the recommended model in the web interface.");
                        await Task.Delay(50);
                    }
                    var recommendedCustom = new MonitorModelEntry("Dell", "U2723QE",
                        MonitorModelLibrary.CopyManualMapping(libraryEntry.Profile));
                    File.WriteAllText(Path.Combine(dataDirectory, MonitorModelLibrary.FileName),
                        JsonSerializer.Serialize(new[] { recommendedCustom }));
                    using var newDisplay = new NativeMonitor(0, "New display", "Dell U2723QE", @"\\?\DISPLAY#DELAAAA#new");
                    using var declinedDisplay = new NativeMonitor(0, "Another type", "Dell U2723QE", @"\\?\DISPLAY#DELAAAB#new");
                    fakeInventory.Monitors.AddRange([newDisplay, declinedDisplay]);
                    monitorSelector.Items.AddRange([newDisplay, declinedDisplay]);
                    var recommendationsTask = (Task)typeof(MainForm).GetMethod("PresentModelRecommendationsAsync", flags)!
                        .Invoke(form, null)!;
                    await WaitForDialog("model-dialog");
                    if (await view.CoreWebView2.ExecuteScriptAsync(
                        "document.getElementById('model-title').textContent === 'New display type' && " +
                        "document.getElementById('confirm-model').textContent === 'Use recommended profile'") != "true")
                        throw new InvalidOperationException("The new display type did not show a recommendation confirmation.");
                    int firstRecommendationId = ((WebModelDialog)typeof(MainForm).GetField("webModelDialog", flags)!.GetValue(form)!).Id;
                    await view.CoreWebView2.ExecuteScriptAsync("document.getElementById('confirm-model').click()");
                    for (int attempt = 0; attempt < 100; attempt++)
                    {
                        if (typeof(MainForm).GetField("webModelDialog", flags)!.GetValue(form) is WebModelDialog next &&
                            next.Id != firstRecommendationId &&
                            await view.CoreWebView2.ExecuteScriptAsync(
                                "modelDialogState && modelDialogState.id === " + next.Id) == "true")
                            break;
                        if (attempt == 99)
                            throw new TimeoutException("A second new display type did not receive its own recommendation.");
                        await Task.Delay(50);
                    }
                    await CancelDialog("model-dialog", "cancel-model");
                    await recommendationsTask.WaitAsync(TimeSpan.FromSeconds(5));
                    var decisions = MonitorModelLibrary.LoadChoices(Path.Combine(dataDirectory, MonitorModelLibrary.ChoicesFileName));
                    if (decisions["DELAAAA"]?.Configured != true || decisions["DELAAAB"] is not null)
                        throw new InvalidOperationException("The recommendation did not persist distinct acceptance and refusal.");
                    using var interruptedDisplay = new NativeMonitor(0, "Interrupted", "Dell U2723QE", @"\\?\DISPLAY#DELAAAC#new");
                    fakeInventory.Monitors.Add(interruptedDisplay);
                    monitorSelector.Items.Add(interruptedDisplay);
                    recommendationsTask = (Task)typeof(MainForm).GetMethod("PresentModelRecommendationsAsync", flags)!
                        .Invoke(form, null)!;
                    await WaitForDialog("model-dialog");
                    int interruptedId = ((WebModelDialog)typeof(MainForm).GetField("webModelDialog", flags)!.GetValue(form)!).Id;
                    form.Hide();
                    await recommendationsTask.WaitAsync(TimeSpan.FromSeconds(5));
                    if (MonitorModelLibrary.LoadChoices(Path.Combine(dataDirectory, MonitorModelLibrary.ChoicesFileName)).ContainsKey("DELAAAC"))
                        throw new InvalidOperationException("Hiding the app recorded a refusal rather than leaving the recommendation pending.");
                    form.Show();
                    recommendationsTask = (Task)typeof(MainForm).GetMethod("PresentModelRecommendationsAsync", flags)!
                        .Invoke(form, null)!;
                    await WaitForDialog("model-dialog");
                    typeof(MainForm).GetMethod("HandleWebCommand", flags)!.Invoke(form,
                        [new WebUiCommand(WebUiCommandKind.ChooseLibraryModel, Index: 0, RequestId: interruptedId)]);
                    if (recommendationsTask.IsCompleted)
                        throw new InvalidOperationException("An interrupted recommendation's stale response accepted the new request.");
                    await CancelDialog("model-dialog", "cancel-model");
                    await recommendationsTask.WaitAsync(TimeSpan.FromSeconds(5));
                    using var fallbackDisplay = new NativeMonitor(0, "Fallback", "Dell U2723QE", @"\\?\DISPLAY#DELAAAD#new");
                    fakeInventory.Monitors.Add(fallbackDisplay);
                    monitorSelector.Items.Add(fallbackDisplay);
                    recommendationsTask = (Task)typeof(MainForm).GetMethod("PresentModelRecommendationsAsync", flags)!
                        .Invoke(form, null)!;
                    await WaitForDialog("model-dialog");
                    typeof(MainForm).GetMethod("RestoreNativeUi", flags)!.Invoke(form,
                        [new Microsoft.Web.WebView2.Core.WebView2RuntimeNotFoundException()]);
                    await recommendationsTask.WaitAsync(TimeSpan.FromSeconds(5));
                    if (MonitorModelLibrary.LoadChoices(Path.Combine(dataDirectory, MonitorModelLibrary.ChoicesFileName)).ContainsKey("DELAAAD"))
                        throw new InvalidOperationException("A WebView failure was incorrectly recorded as a refused recommendation.");
                    var fallbackMessage = (Label)typeof(MainForm).GetField("errorStatus", flags)!.GetValue(form)!;
                    if (!(bool)typeof(MainForm).GetField("webInitializationFailed", flags)!.GetValue(form)! ||
                        !form.Controls.OfType<TableLayoutPanel>().Single().Visible ||
                        !fallbackMessage.Text.Contains("WebView2 Runtime is missing"))
                        throw new InvalidOperationException("A missing runtime did not produce the explicit native fallback.");
                }
                catch (Exception error) { failure = error; }
                finally { Application.ExitThread(); }
            }
            else if (++ticks >= 200)
            {
                failure = new TimeoutException("The main window did not initialize WebView2.");
                Application.ExitThread();
            }
        };
        form.Shown += (_, _) =>
        {
            if (started)
                return;
            started = true;
            if (!(bool)typeof(MainForm).GetField("webUiReady", flags)!.GetValue(form)!)
            {
                typeof(MainForm).GetMethod("ShowSettings", flags)!.Invoke(form,
                    [typeof(MainForm).GetField("manualInputsTab", flags)!.GetValue(form)]);
                var advanced = (Form)typeof(MainForm).GetField("advanced", flags)!.GetValue(form)!;
                if (advanced.Visible)
                    failure = new InvalidOperationException("Settings opened a second window during web initialization.");
            }
            timer.Start();
        };
        Application.Run(form);
    });
    thread.SetApartmentState(ApartmentState.STA);
    thread.Start();
    thread.Join();
    DeleteWebViewDataDirectory(dataDirectory);
    if (failure is not null || !ready)
        throw new InvalidOperationException("WebView2 main-window smoke test failed.", failure);
    Console.WriteLine("PASS: The main window hosts switch, update, and guided-test flows without new windows.");
    return;
}

if (args.Contains("--web-host-smoke"))
{
    Exception? failure = null;
    bool ready = false;
    string dataDirectory = Path.Combine(Path.GetTempPath(), "connected-display-web-test-" + Guid.NewGuid().ToString("N"));
    var thread = new Thread(() =>
    {
        using var form = new Form { ShowInTaskbar = false, Width = 480, Height = 500 };
        using var host = new WebUiHost { Dock = DockStyle.Fill };
        using var timer = new System.Windows.Forms.Timer { Interval = 20000 };
        form.Controls.Add(host);
        timer.Tick += (_, _) => { failure = new TimeoutException("The bundled page did not become ready."); form.Close(); };
        host.Failed += error => { failure = error; form.Close(); };
        host.CommandReceived += command =>
        {
            if (command.Kind == WebUiCommandKind.Ready)
            {
                ready = true;
                host.SendState(new
                {
                    generation = 1, monitors = Array.Empty<string>(), selectedIndex = -1,
                    canSelect = false, canRefresh = true, monitorStatus = "", status = "",
                    inputs = Array.Empty<object>(), emptyMessage = ""
                });
                form.Close();
            }
        };
        form.Shown += async (_, _) =>
        {
            timer.Start();
            try { await host.InitializeAsync(dataDirectory); }
            catch (Exception error) { failure = error; form.Close(); }
        };
        Application.Run(form);
    });
    thread.SetApartmentState(ApartmentState.STA);
    thread.Start();
    thread.Join();
    DeleteWebViewDataDirectory(dataDirectory);
    if (failure is not null || !ready)
        throw new InvalidOperationException("WebView2 bundled-page smoke test failed.", failure);
    Console.WriteLine("PASS: WebView2 loaded the bundled page and received its ready command.");
    return;
}

// A harmless restart target for the published installer's end-to-end smoke test.
if (args.Length == 3 && args[0] == "--cleanup-update")
{
    if (File.Exists(Path.Combine(args[2], "crash-before-ready")))
        Environment.Exit(23);
    UpdateInstaller.SignalReady(args[2]);
    UpdateInstaller.Cleanup(int.Parse(args[1]), args[2]);
    File.WriteAllText(Environment.ProcessPath + ".restarted", "Restart and cleanup succeeded.");
    return;
}

if (args.Length == 4 && args[0] == "--verify-package")
{
    string staged = UpdateInstaller.CreateDirectory();
    try
    {
        using (var archive = ZipFile.OpenRead(args[1]))
            if (!archive.Entries.Select(entry => entry.FullName).Order()
                .SequenceEqual(new[] { ReleaseUpdater.ExecutableName, "README.md" }.Order()))
                throw new InvalidDataException("The release ZIP must contain exactly the app executable and README at its root.");
        string executable = Path.Combine(staged, "payload.exe");
        ReleaseUpdater.ExtractExecutable(args[1], executable);
        ReleaseUpdater.ValidateExecutable(executable, ReleaseUpdater.ParseVersion(args[3]), Enum.Parse<Architecture>(args[2]));
        var metadata = FileVersionInfo.GetVersionInfo(executable);
        if (metadata.ProductName != "Connected Display Input Selector" ||
            metadata.FileDescription != "Connected Display Input Selector")
            throw new InvalidDataException("The published executable must use the renamed product and file description.");
        Console.WriteLine($"PASS: {args[2]} release ZIP shape, executable headers, architecture, and version {args[3]}.");
    }
    finally { Directory.Delete(staged, recursive: true); }
    return;
}

if (args.SequenceEqual(["--monitor-inquiry"]) ||
    (args.Length == 3 && args[0] == "--monitor-inquiry" && args[1] == "--communication-log"))
{
    MonitorCommunicationLog? communicationLog = args.Length == 3
        ? new MonitorCommunicationLog(Path.GetFullPath(args[2])) { Enabled = true } : null;
    using var connected = MonitorInventory.Enumerate(communicationLog);
    foreach (string message in connected.Messages)
        Console.WriteLine(message);
    foreach (var display in connected.Monitors)
    {
        Console.WriteLine(display.DisplayName + "\r\n" + display.IdentityDiagnostics +
            "\r\nMonitor interface: " + (display.StableId ?? "unavailable"));
        try { Console.WriteLine("Raw advertised capabilities (not verified): " + display.ReadCapabilities()); }
        catch (Exception error) when (error is System.ComponentModel.Win32Exception or InvalidOperationException)
        {
            Console.WriteLine("Input inquiry unavailable: " + error.Message);
        }
        if (communicationLog is not null)
        {
            try { Console.WriteLine($"Current input (not physical verification): 0x{display.ReadInput():X4}"); }
            catch (Exception error) when (error is System.ComponentModel.Win32Exception or InvalidOperationException)
            {
                Console.WriteLine("Current-input inquiry unavailable: " + error.Message);
            }
        }
    }
    if (communicationLog?.Failure is { } logFailure)
        throw new IOException("The native communication trace could not be saved.", logFailure);
    Console.WriteLine("Read-only monitor inquiry complete. No input commands sent.");
    return;
}

if (args.Length == 4 && args[0] == "--live-input-test")
{
    if (!InputValue.TryParse(args[2], out uint command))
        throw new InvalidOperationException("Specify one explicit input test value.");
    using var connected = MonitorInventory.Enumerate();
    var target = connected.Monitors.Where(display =>
        display.StableId?.Equals(args[1], StringComparison.OrdinalIgnoreCase) == true).ToArray();
    if (target.Length != 1)
        throw new InvalidOperationException("The approved monitor is not uniquely connected.");
    var profile = new MonitorProfile { Inputs = [new() { Id = "live", Name = "Candidate input", Value = $"0x{command:X4}" }] };
    var session = InputTesting.Create(args[1], profile, ["live"]);
    bool Current()
    {
        var metadata = WindowsMonitorIdentity.ReadActiveTargets();
        return metadata.Errors.Count == 0 && metadata.Targets.Count(display =>
            display.InterfacePath.Equals(args[1], StringComparison.OrdinalIgnoreCase)) == 1;
    }
    var attempt = InputTesting.RunAsync(session, 0, target[0], Current,
        () => InputTesting.Save(args[3], session), CancellationToken.None).GetAwaiter().GetResult();
    Console.WriteLine(target[0].DisplayName);
    foreach (string line in attempt.Diagnostics)
        Console.WriteLine(line);
    Console.WriteLine($"Write attempted: {attempt.WriteAttempted}; outcome: {attempt.Outcome}.");
    Console.WriteLine("Physical confirmation is required. Use the monitor's Source control to return to this PC.");
    return;
}

int assertions = 0;
void Check(bool passed, string description)
{
    assertions++;
    if (!passed)
        throw new Exception("FAIL: " + description);
}
if (args is ["--verify-model-database", var cacheDirectory])
{
    var official = DdcControlDatabase.LoadAsync(cacheDirectory, CancellationToken.None).GetAwaiter().GetResult();
    Check(official.Match(@"\\?\DISPLAY#DELA19B#path").First().Profile.Inputs.Select(input => input.Value)
        .SequenceEqual(["0x110F", "0x1111", "0x1112"]), "Official Dell alias retains the model-specific 16-bit writes");
    Check(official.Match(@"\\?\DISPLAY#ACR06B1#path").First().Profile.Inputs.Select(input => input.Name)
        .SequenceEqual(["DP-1", "DP-2", "HDMI-1"]), "Official Acer profile resolves option labels");
    Check(official.Match(@"\\?\DISPLAY#DELA198#path").Count == 0 &&
        official.Match(@"\\?\DISPLAY#SAM773D#path").Count == 0, "Official release does not infer unavailable mappings");
    Console.WriteLine($"PASS: {assertions} official database checks.");
    return;
}

DdcControlDatabase FixtureDatabase()
{
    using var archive = new MemoryStream();
    using (var gzip = new GZipStream(archive, CompressionLevel.Fastest, leaveOpen: true))
    using (var tar = new TarWriter(gzip))
    {
        void Write(string file, string xml)
        {
            using var data = new MemoryStream(Encoding.UTF8.GetBytes(xml));
            tar.WriteEntry(new UstarTarEntry(TarEntryType.RegularFile, "fixture/db/" + file) { DataStream = data });
        }
        Write("options.xml", """<options><group><control id="inputsource"><value id="hdmi1" name="HDMI-1"/></control></group></options>""");
        Write("monitor/DEL2000.xml", """
            <monitor name="Dell Example (HDMI-1)">
              <caps add="(vcp(60(11 12)))"/>
              <controls><control id="inputsource" address="0x60">
                <value value="0x1111" id="hdmi1"/><value value="18" id="unknown"/>
              </control></controls>
            </monitor>
            """);
        Write("monitor/DEL1000.xml", """
            <monitor name="Dell Example (DP)"><caps remove="(vcp(14(60)))"/><include file="DEL2000"/></monitor>
            """);
        Write("monitor/DEL1001.xml", """
            <monitor name="Dell Example (HDMI-2)">
              <controls><control id="inputsource" address="96">
                <value value="18" name="HDMI-1"/><value value="0x1111" name="Input 1"/>
              </control></controls>
            </monitor>
            """);
        Write("monitor/DEL2001.xml", """
            <monitor name="Dell Example (DVI)">
              <caps remove="(vcp(14(60) 60))"/><include file="DEL2000"/>
            </monitor>
            """);
        Write("monitor/DEL2002.xml", """<monitor name="Dell Different"><include file="VESA"/></monitor>""");
        Write("monitor/VESA.xml", """
            <monitor name="VESA"><controls><control address="0x60"><value value="17"/></control></controls></monitor>
            """);
        Write("monitor/SAM2000.xml", """<monitor name="Dell Example (VGA)"><include file="DEL2000"/></monitor>""");
        Write("monitor/SAM773D.xml", """
            <monitor name="Odyssey from database"><controls><control address="0x60">
              <value value="17" name="HDMI"/>
            </control></controls></monitor>
            """);
    }
    archive.Position = 0;
    return DdcControlDatabase.Read(archive);
}

static void SelectManualInputs(Form settings)
{
    var tabs = settings.Controls.OfType<TabControl>().Single();
    tabs.SelectedIndex = 1;
    tabs.SelectedTab!.Controls.OfType<TabControl>().Single().SelectedIndex = 1;
}

if (args.Contains("--daily-updates-only") || args.Contains("--layout-only"))
    goto UiTests;
var modelCatalog = FixtureDatabase();
var exactRecommendation = MonitorModelLibrary.Recommend(modelCatalog, @"\\?\DISPLAY#DEL2000#path",
    "Different Windows name / DISPLAY1", []);
Check(exactRecommendation is { TypeKey: "DEL2000", Model.Profile.DatabaseProfileId: "DEL2000" } &&
    exactRecommendation.Reason.Contains("Exact Windows model ID"),
    "Exact EDID identity outranks display-name similarity");
var namedRecommendation = MonitorModelLibrary.Recommend(modelCatalog, @"\\?\DISPLAY#DELAAAA#path",
    "Dell Example / DISPLAY2", []);
Check(namedRecommendation is { TypeKey: "DELAAAA" } && namedRecommendation.Model.Manufacturer == "Dell",
    "An unknown EDID product can be recommended by a normalized matching model name");
var reusableModel = new MonitorModelEntry("Dell", "Custom U2723QE", new MonitorProfile
{
    Source = InputConfigurationSource.UserConfigured,
    Inputs = [new() { Id = "hdmi", Name = "HDMI", Value = "17" }]
});
Check(MonitorModelLibrary.Recommend(null, @"\\?\DISPLAY#DELAAAA#path", "Dell UltraSharp U2723QE", [reusableModel])
    is { Model.Custom: true }, "Manufacturer and a complete product identifier can match a custom model");
Check(MonitorModelLibrary.Recommend(null, @"\\?\DISPLAY#SAMAAAA#path", "U2723QE", [reusableModel]) is null &&
    MonitorModelLibrary.Recommend(null, @"\\?\DISPLAY#DELAAAA#path", "Dell U2723Q", [reusableModel]) is null &&
    MonitorModelLibrary.Recommend(modelCatalog, null, "Unidentified monitor", [], false) is null,
    "Do not guess across manufacturers, partial product identifiers, or generic names");
Check(MonitorModelLibrary.TypeKey(null, "Dell U2723QE / DISPLAY1") ==
    MonitorModelLibrary.TypeKey(null, "Dell U2723QE / DISPLAY7"),
    "Display connection suffixes do not create different monitor types");
var odysseyDefaults = DdcControlDatabase.AvailableProfiles(modelCatalog, @"\\?\DISPLAY#SAM773D#test");
Check(odysseyDefaults is [{ Profile.Source: InputConfigurationSource.BuiltInModel }] &&
    odysseyDefaults[0].Profile.Inputs.Select(input => input.Value).SequenceEqual(["0x0F", "0x05", "0x06"]),
    "The G93SD built-in default wins even if a database entry exists");
Check(MonitorModelLibrary.Browse(modelCatalog, []).Single(entry => entry.Profile.DatabaseProfileId == "SAM773D")
    .Profile.Source == InputConfigurationSource.BuiltInModel,
    "The model browser offers the built-in G93SD default instead of a conflicting database entry");
const string DatabaseDisplay = @"\\?\DISPLAY#DEL2000#test-path";
var matchedProfiles = modelCatalog.Match(DatabaseDisplay);
Check(matchedProfiles.Select(item => item.Id).SequenceEqual(["DEL2000", "DEL1001"]),
    "Exact model wins over lexical ordering, equivalent aliases collapse, and another named mapping remains selectable");
Check(matchedProfiles[0].Profile.Inputs.Select(input => (input.Name, input.Value))
    .SequenceEqual([("HDMI-1", "0x1111"), ("Input 1", "0x0012")]) &&
    matchedProfiles[0].Profile is { Configured: false, CanSwitch: true },
    "Database mapping uses explicit hex and decimal commands, with option labels or numbered unknown ports");
Check(modelCatalog.Match(@"\\?\display#del1000#another-path").First().Id == "DEL1000" &&
    modelCatalog.Match(@"\\?\DISPLAY#DEL2001#path").Count == 0 &&
    modelCatalog.Match(@"\\?\DISPLAY#DEL2002#path").Count == 0 &&
    modelCatalog.Match(@"\\?\DISPLAY#DEL2003#path").Count == 0 &&
    modelCatalog.Match(@"\\?\DISPLAY#SAM2000#path").Count == 0 &&
    modelCatalog.Match("DEL2000").Count == 0,
    "Only exact identities and explicit model aliases qualify; removals, templates and fuzzy matches are not used");
Check(AppErrors.Describe(new Microsoft.Web.WebView2.Core.WebView2RuntimeNotFoundException(), ErrorContext.Settings)
    .Contains("WebView2 Runtime is missing"), "Explain the missing web runtime and native fallback");
Check(WebUiBridge.Parse(WebUiBridge.PageUrl, """{"command":"switchInput","index":2,"generation":7}""") ==
    new WebUiCommand(WebUiCommandKind.SwitchInput, 2, 7), "Parse a bounded input command");
var webDraft = WebUiBridge.Parse(WebUiBridge.PageUrl,
    """{"command":"saveInputs","generation":7,"checked":true,"inputs":[{"id":"a","name":"HDMI","value":"5","visible":true}]}""");
Check(webDraft.Kind == WebUiCommandKind.SaveInputs && webDraft.Checked == true &&
    webDraft.Inputs is [{ Id: "a", Name: "HDMI", Value: "5", Visible: true }],
    "Parse only the reviewed input draft fields");
var webQuery = WebUiBridge.Parse(WebUiBridge.PageUrl,
    """{"command":"queryInputs","generation":7,"checked":false,"inputs":[{"id":"a","name":"HDMI","value":"5","visible":true}]}""");
Check(webQuery.Kind == WebUiCommandKind.QueryInputs && webQuery.Checked == false && webQuery.Inputs?.Count == 1,
    "Parse an unreviewed draft for a read-only input inquiry");
Check(WebUiBridge.Parse(WebUiBridge.PageUrl, """{"command":"restoreInputs","generation":7}""") ==
    new WebUiCommand(WebUiCommandKind.RestoreInputs, Generation: 7), "Parse a generation-bound restore request");
Check(WebUiBridge.Parse(WebUiBridge.PageUrl,
    """{"command":"confirmInput","requestId":3,"accepted":false,"checked":false}""") ==
    new WebUiCommand(WebUiCommandKind.ConfirmInput, Checked: false, RequestId: 3, Accepted: false),
    "Parse an explicit response to an identified switch confirmation");
Check(WebUiBridge.Parse(WebUiBridge.PageUrl,
    """{"command":"confirmUpdate","requestId":2,"accepted":false}""") ==
    new WebUiCommand(WebUiCommandKind.ConfirmUpdate, RequestId: 2, Accepted: false),
    "Parse an explicit response to an identified update confirmation");
var startWebTests = WebUiBridge.Parse(WebUiBridge.PageUrl,
    """{"command":"startInputTests","generation":7,"checked":false,"inputs":[{"id":"a","name":"HDMI","value":"5","visible":true,"test":true}]}""");
Check(startWebTests.Inputs is [{ Test: true }] && startWebTests.Kind == WebUiCommandKind.StartInputTests,
    "Parse selected guided-test candidates without accepting client evidence");
Check(WebUiBridge.Parse(WebUiBridge.PageUrl,
    """{"command":"observeInputTest","requestId":2,"index":0,"accepted":true,"observation":"HDMI"}""") ==
    new WebUiCommand(WebUiCommandKind.ObserveInputTest, Index: 0, RequestId: 2, Accepted: true, Observation: "HDMI"),
    "Parse an identified physical test observation");
Check(WebUiBridge.Parse(WebUiBridge.PageUrl,
    """{"command":"sendInputTest","requestId":2,"index":0,"checked":true,"generation":7}""") ==
    new WebUiCommand(WebUiCommandKind.SendInputTest, Index: 0, Generation: 7, Checked: true, RequestId: 2),
    "Bind each approved test command to the current web state");
foreach (string json in new[]
{
    """{"command":"chooseLibraryModel","requestId":0,"index":0}""",
    """{"command":"nameLibraryModel","requestId":1,"manufacturer":17,"model":"Test"}""",
    """{"command":"cancelModelDialog","requestId":1,"index":0}""",
    """{"command":"applyModelProfile","generation":1,"index":0,"profile":{}}""",
    """{"command":"switchInput","index":-1,"generation":1}""",
    """{"command":"switchInput","index":0,"generation":1,"value":15}""",
    """{"command":"refresh","command":"switchInput"}""",
    """{"command":"refresh","extra":true}""",
    """{"command":"unknown"}""",
    """{"command":"switchInput","index":0}""",
    """{"command":"switchInput","index":0,"generation":1.5}""",
    """{"command":"selectMonitor","index":"0","generation":1}""",
    """{"command":"saveInputs","generation":1,"checked":true,"inputs":[{"id":"a","name":"HDMI","value":"5","visible":true,"evidence":[] }]}""",
    """{"command":"queryInputs","generation":1,"checked":false,"inputs":[{"id":"a","name":"HDMI","value":"5","visible":true,"evidence":[]}]}""",
    """{"command":"saveInputs","generation":1,"checked":true,"inputs":[{"id":"a","name":"HDMI","name":"DP","value":"5","visible":true}]}""",
    """{"command":"confirmInput","requestId":0,"accepted":true,"checked":false}""",
    """{"command":"confirmUpdate","requestId":1,"accepted":true,"checked":false}""",
    """{"command":"startInputTests","generation":1,"checked":false,"inputs":[{"id":"a","name":"HDMI","value":"5","visible":true,"test":true,"evidence":[]}]}""",
    """{"command":"sendInputTest","requestId":1,"index":0,"checked":true,"generation":1,"value":15}""",
    """{"command":"sendInputTest","requestId":1,"index":0,"checked":true}""",
    new string(' ', 4097)
})
{
    try { WebUiBridge.Parse(WebUiBridge.PageUrl, json); Check(false, "Reject invalid bridge command"); }
    catch (InvalidOperationException) { Check(true, "Reject invalid bridge command"); }
}
try { WebUiBridge.Parse("https://app.connected-display.local/other.html", """{"command":"refresh"}""");
    Check(false, "Reject untrusted bridge origin"); }
catch (InvalidOperationException) { Check(true, "Reject untrusted bridge origin"); }
Check(StartupRegistration.MatchesCommand("\"C:\\Apps\\OdysseyInputSwitcher.exe\" --tray",
    @"C:\Apps\ConnectedDisplayInputSelector.exe", legacyName: true) &&
    !StartupRegistration.MatchesCommand("\"C:\\Other\\OdysseyInputSwitcher.exe\" --tray",
        @"C:\Apps\ConnectedDisplayInputSelector.exe", legacyName: true) &&
    !StartupRegistration.MatchesCommand("\"C:\\Apps\\ConnectedDisplayInputSelector.exe\"",
        @"C:\Apps\ConnectedDisplayInputSelector.exe"),
    "Startup migration recognizes the same-folder old command without claiming a portable copy or a different command");
foreach (var (text, expected) in new (string, uint)[]
{
    ("17", 17), (" 0x11 ", 17), ("0XFFFF", 65535), ("65535", 65535), ("0", 0)
})
    Check(InputValue.TryParse(text, out uint value) && value == expected, "Parse " + text);
foreach (string text in new[] { "", "0x", "-1", "+17", "65536", "0x10000", "1.0", "1 7", "4294967296", "0xGG" })
    Check(!InputValue.TryParse(text, out _), "Reject " + text);
var defaults = InputSettings.Resolve(null);
var saved = InputSettings.Resolve(new Dictionary<string, string?>
{
    ["HDMI"] = " 0x1234 ",
    ["Micro HDMI"] = ""
});
Check(saved["HDMI"] == "0x1234" && saved["DisplayPort"] == defaults["DisplayPort"],
    "Saved custom input overrides its preset; missing inputs retain presets");
Check(saved["Micro HDMI"] == defaults["Micro HDMI"],
    "Blank settings from the original app no longer suppress the working preset");
saved["DisplayPort"] = "99";
Check(InputSettings.Resolve(null)["DisplayPort"] == defaults["DisplayPort"],
    "Restoring the working profile is independent of edited settings");
foreach (string? invalid in new string?[] { null, "-1", "65536", "0xGG" })
{
    try
    {
        InputSettings.Resolve(new Dictionary<string, string?> { ["HDMI"] = invalid });
        Check(false, "Reject corrupt saved configuration");
    }
    catch (InvalidOperationException)
    {
        Check(true, "Reject corrupt saved configuration without silent fallback");
    }
}
var monitor = new FakeMonitor();
string testJournalDirectory = Path.Combine(Path.GetTempPath(), "InputTesting-" + Guid.NewGuid().ToString("N"));
try
{
    Directory.CreateDirectory(testJournalDirectory);
    string journal = Path.Combine(testJournalDirectory, "session.json");
    var testProfile = new MonitorProfile
    {
        Source = InputConfigurationSource.UserConfigured,
        Inputs = [new() { Id = "a", Name = "My HDMI", Value = "0x05" },
            new() { Id = "b", Name = "My DP", Value = "0x0F", Visible = false }]
    };
    var mergedInquiry = InputTesting.MergeInquiry(testProfile, MonitorProfiles.FromCapabilities("(vcp(60(05 11)))"));
    Check(mergedInquiry.Inputs.Count == 3 && mergedInquiry.Inputs[0].Name == "My HDMI" &&
        !mergedInquiry.Inputs[1].Visible && !mergedInquiry.Configured && testProfile.Inputs.Count == 2,
        "Inquiry merges numerically unique candidates without overwriting saved names, visibility, or the existing profile");
    var session = InputTesting.Create("device-a", testProfile, ["a"]);
    void Persist() => InputTesting.Save(journal, session);
    Task ImmediateDelay(TimeSpan _, CancellationToken cancellation)
    {
        cancellation.ThrowIfCancellationRequested();
        return Task.CompletedTask;
    }
    var webSession = InputTesting.Create("device-a", testProfile, ["a"]);
    var webMonitor = new ScriptedInputMonitor { CurrentValue = 15 };
    int webSaves = 0;
    using (var controller = new WebInputTestController(webSession, webMonitor, () => true,
        () => webSaves++, testProfile, () => { }, ImmediateDelay))
    {
        try { controller.RunAsync(0, false).GetAwaiter().GetResult(); Check(false, "Reject test without recovery approval"); }
        catch (InvalidOperationException) { Check(webMonitor.Writes == 0, "Recovery approval is required before a web test"); }
        controller.RunAsync(0, true).GetAwaiter().GetResult();
        Check(webMonitor.Writes == 1 && webSaves >= 3 && webSession.Candidates[0].Outcome == InputTestOutcome.Inconclusive,
            "The web test records one command and remains inconclusive before physical observation");
        controller.Observe(0, true, "HDMI");
        Check(controller.Propose(false).Inputs[0].Name == "HDMI" && !controller.Propose(false).Configured,
            "The web test proposal preserves physical evidence and still requires review");
    }
    var canceledMonitor = new ScriptedInputMonitor { CurrentValue = 15 };
    var sequentialProfile = new MonitorProfile { Inputs =
        [new() { Id = "a", Name = "Input 1", Value = "5" },
         new() { Id = "b", Name = "Input 2", Value = "6" },
         new() { Id = "c", Name = "Input 3", Value = "15" }] };
    var sequentialSession = InputTesting.Create("device-a", sequentialProfile, ["a", "b", "c"]);
    var sequentialMonitor = new ScriptedInputMonitor { CurrentValue = 15 };
    MonitorProfile? validatedProfile = null;
    using (var sequential = new WebInputTestController(sequentialSession, sequentialMonitor, () => true,
        () => { }, new MonitorProfile(), () => { }, ImmediateDelay, value => validatedProfile = value))
    {
        sequential.RunSequenceAsync(true).GetAwaiter().GetResult();
        Check(sequentialMonitor.Writes == 1 && sequential.ActiveIndex == 0 && validatedProfile is null,
            "Sequential validation waits for physical observation before saving or advancing");
        try { sequential.Observe(1, true, "HDMI"); Check(false, "Reject inactive sequential observation"); }
        catch (InvalidOperationException) { Check(validatedProfile is null, "Inactive candidate cannot supply physical evidence"); }
        sequential.Observe(0, true, "HDMI");
        Check(validatedProfile?.Inputs is [{ Name: "HDMI" }], "Sequential physical success is saved immediately");
        sequentialMonitor.IgnoreWrite = true;
        sequential.RunSequenceAsync(true).GetAwaiter().GetResult();
        sequential.Observe(1, false, "Source remains HDMI");
        Check(validatedProfile?.Inputs.Count == 1 && sequentialMonitor.Writes == 2,
            "Confirmed failure removes the candidate without discarding confirmed success");
        sequential.RunSequenceAsync(true).GetAwaiter().GetResult();
        sequential.SkipAsync(2).GetAwaiter().GetResult();
        Check(sequential.Completed && sequential.ActiveIndex == -1 &&
            sequentialSession.Candidates[2].Outcome == InputTestOutcome.Inconclusive && validatedProfile?.Inputs.Count == 1,
            "Skipped results remain in the journal and completion is distinguishable from initial state");
        try { sequential.RunSequenceAsync(true).GetAwaiter().GetResult(); Check(false, "Do not restart a completed sequence"); }
        catch (InvalidOperationException) { Check(sequentialMonitor.Writes == 3, "Completed validation cannot accidentally repeat writes"); }
    }
    using (var canceledTest = new WebInputTestController(InputTesting.Create("device-a", testProfile, ["a"]),
        canceledMonitor, () => true, () => { }, testProfile, () => { },
        (_, token) => Task.Delay(Timeout.InfiniteTimeSpan, token)))
    {
        Task pending = canceledTest.RunAsync(0, true);
        canceledTest.Stop();
        pending.GetAwaiter().GetResult();
        Check(canceledMonitor.Writes == 0 && !canceledTest.Running,
            "Stopping during the countdown prevents the web test write");
    }
    var failedJournalMonitor = new ScriptedInputMonitor { CurrentValue = 15 };
    using (var failedJournal = new WebInputTestController(InputTesting.Create("device-a", testProfile, ["a"]),
        failedJournalMonitor, () => true, () => throw new IOException("Journal unavailable"),
        testProfile, () => { }, ImmediateDelay))
    {
        try { failedJournal.RunAsync(0, true).GetAwaiter().GetResult(); Check(false, "Reject an unavailable test journal"); }
        catch (IOException) { Check(!failedJournal.JournalAvailable && failedJournalMonitor.Writes == 0,
            "A journal failure prevents the test command and disables further testing"); }
    }
    var workingConnection = new ScriptedInputMonitor { CurrentValue = 15 };
    workingConnection.BeforeWrite = () =>
    {
        var intent = InputTesting.Load(journal, "device-a");
        Check(intent.Candidates[0].Outcome == InputTestOutcome.Inconclusive && intent.Candidates[0].Attempts.Count == 1,
            "The recoverable journal is on disk before any write and an interrupted intent is never counted as success");
    };
    var testAttempt = InputTesting.RunAsync(session, 0, workingConnection, () => true, Persist,
        CancellationToken.None, ImmediateDelay).GetAwaiter().GetResult();
    Check(workingConnection.Writes == 1 && testAttempt.WriteAccepted && testAttempt.After == 5 &&
        testAttempt.Outcome == InputTestOutcome.Inconclusive,
        "A successful command and matching readback remain inconclusive until physical observation");
    InputTesting.Confirm(session.Candidates[0], true, "HDMI");
    Persist();
    var proposal = InputTesting.Propose(session, false);
    Check(proposal.Inputs[0].Name == "HDMI" && !proposal.Configured &&
        proposal.Inputs[0].TestEvidence.Single().Outcome == InputTestOutcome.ConfirmedWorking &&
        session.Original.Inputs[0].Name == "My HDMI",
        "A physical observation names the working candidate while preserving the pre-test profile and requiring final review");
    var unchangedEdit = InputTesting.Clone(proposal);
    unchangedEdit.Inputs[0].Value = "5";
    var retainedEvidence = MonitorProfiles.PrepareEditedProfile(unchangedEdit, proposal);
    Check(retainedEvidence.Inputs[0].TestEvidence.Count == 1 &&
        !ReferenceEquals(retainedEvidence.Inputs[0].TestEvidence, proposal.Inputs[0].TestEvidence),
        "Profile editing preserves independent evidence for the same name and numeric command");
    var changedEdit = InputTesting.Clone(proposal);
    changedEdit.Inputs[0].Name = "Other HDMI";
    var clearedEvidence = MonitorProfiles.PrepareEditedProfile(changedEdit, proposal);
    Check(clearedEvidence.Inputs[0].TestEvidence.Count == 0,
        "Profile editing discards supplied evidence when the input name changes");
    var restoredSession = InputTesting.Load(journal, "DEVICE-A");
    Check(restoredSession.Candidates[0].Outcome == InputTestOutcome.ConfirmedWorking,
        "Confirmed results survive a restart and exact case-insensitive monitor identity matching");
    try { InputTesting.Load(journal, "device-b"); Check(false, "Reject another monitor's evidence"); }
    catch (InvalidOperationException) { Check(true, "Reject another monitor's evidence"); }
    try { InputTesting.Create("device-a", testProfile, []); Check(false, "Reject empty test selection"); }
    catch (InvalidOperationException) { Check(true, "Reject empty test selection"); }
    try
    {
        InputTesting.Create("device-a", new() { Inputs =
            [new() { Id = "a", Name = "A", Value = "5" }, new() { Id = "b", Name = "B", Value = "0x05" }] }, ["a", "b"]);
        Check(false, "Reject duplicate command values");
    }
    catch (InvalidOperationException) { Check(true, "Reject duplicate command values"); }
    var oversized = new MonitorProfile { Inputs = Enumerable.Range(0, 33).Select(value =>
        new MonitorInput { Id = value.ToString(), Name = "Input " + value, Value = value.ToString() }).ToList() };
    try { InputTesting.Create("device-a", oversized, oversized.Inputs.Select(input => input.Id)); Check(false, "Bound test candidates"); }
    catch (InvalidOperationException) { Check(true, "Bound test candidates"); }
    session = InputTesting.Create("device-a", testProfile, ["a"]);
    workingConnection = new ScriptedInputMonitor { CurrentValue = 15, ReadFailuresRemaining = 2 };
    testAttempt = InputTesting.RunAsync(session, 0, workingConnection, () => true, Persist,
        CancellationToken.None, ImmediateDelay).GetAwaiter().GetResult();
    Check(workingConnection.Reads == 4 && workingConnection.Writes == 1 && testAttempt.Diagnostics.Count >= 3,
        "Transient communication failures receive bounded read retries, followed by exactly one test write");
    session = InputTesting.Create("device-a", testProfile, ["a"]);
    workingConnection = new ScriptedInputMonitor { ReadFailuresRemaining = 10 };
    testAttempt = InputTesting.RunAsync(session, 0, workingConnection, () => true, Persist,
        CancellationToken.None, ImmediateDelay).GetAwaiter().GetResult();
    Check(workingConnection.Reads == 3 && workingConnection.Writes == 0 && !testAttempt.WriteAttempted,
        "An unavailable control path prevents writes after exactly three failed preflight reads");
    try { InputTesting.Confirm(session.Candidates[0], true, "HDMI"); Check(false, "No test cannot be confirmed"); }
    catch (InvalidOperationException) { Check(true, "No test cannot be confirmed"); }
    session = InputTesting.Create("device-a", testProfile, ["a"]);
    workingConnection = new ScriptedInputMonitor { CurrentValue = 15, FailWrite = true };
    testAttempt = InputTesting.RunAsync(session, 0, workingConnection, () => true, Persist,
        CancellationToken.None, ImmediateDelay).GetAwaiter().GetResult();
    Check(workingConnection.Writes == 1 && !testAttempt.WriteAccepted && testAttempt.Outcome == InputTestOutcome.Inconclusive,
        "A failed write response never triggers retry, inferred failure, or automatic removal");
    try { InputTesting.Confirm(session.Candidates[0], false, "DisplayPort"); Check(false, "Reject uncertain failure"); }
    catch (InvalidOperationException) { Check(true, "Reject uncertain failure"); }
    Check(InputTesting.Propose(session, true).Inputs[0].Visible,
        "Inconclusive candidates remain available even when confirmed failures are excluded");
    InputTesting.Confirm(session.Candidates[0], true, "HDMI");
    Check(session.Candidates[0].Outcome == InputTestOutcome.ConfirmedWorking,
        "A user can report an observed successful switch despite a lost write response");
    session = InputTesting.Create("device-a", testProfile, ["a"]);
    workingConnection = new ScriptedInputMonitor { CurrentValue = 15, IgnoreWrite = true };
    InputTesting.RunAsync(session, 0, workingConnection, () => true, Persist,
        CancellationToken.None, ImmediateDelay).GetAwaiter().GetResult();
    InputTesting.Confirm(session.Candidates[0], false, "DisplayPort");
    proposal = InputTesting.Propose(session, true);
    Check(!proposal.Inputs[0].Visible && proposal.Inputs[0].Value == "0x05" &&
        session.Original.Inputs[0].Visible && InputTesting.Propose(session, false).Inputs[0].Visible,
        "Confirmed nonworking candidates can be hidden, never deleted, and the previous configuration stays recoverable");
    session = InputTesting.Create("device-a", testProfile, ["a"]);
    workingConnection = new ScriptedInputMonitor { CurrentValue = 15, LoseReadsAfterWrite = true };
    testAttempt = InputTesting.RunAsync(session, 0, workingConnection, () => true, Persist,
        CancellationToken.None, ImmediateDelay).GetAwaiter().GetResult();
    Check(testAttempt.After is null && workingConnection.Reads == 4 && workingConnection.Writes == 1,
        "Post-switch disconnect stops after bounded reads and leaves evidence inconclusive");
    try { InputTesting.Confirm(session.Candidates[0], false, "DisplayPort"); Check(false, "Disconnect is not failure"); }
    catch (InvalidOperationException) { Check(true, "Disconnect is not failure"); }
    session = InputTesting.Create("device-a", testProfile, ["a"]);
    workingConnection = new ScriptedInputMonitor { CurrentValue = 15 };
    bool connectionCurrent = true;
    workingConnection.AfterRead = () => connectionCurrent = false;
    InputTesting.RunAsync(session, 0, workingConnection, () => connectionCurrent, Persist,
        CancellationToken.None, ImmediateDelay).GetAwaiter().GetResult();
    Check(workingConnection.Writes == 0, "A topology change during preflight cannot send a command to a stale display handle");
    session = InputTesting.Create("device-a", testProfile, ["a"]);
    workingConnection = new ScriptedInputMonitor { CurrentValue = 15 };
    try
    {
        InputTesting.RunAsync(session, 0, workingConnection, () => true,
            () => throw new IOException("Disk unavailable"), CancellationToken.None, ImmediateDelay).GetAwaiter().GetResult();
        Check(false, "Journal failure blocks writes");
    }
    catch (IOException) { Check(workingConnection.Writes == 0, "Journal failure blocks writes"); }
    session = InputTesting.Create("device-a", testProfile, ["a"]);
    workingConnection = new ScriptedInputMonitor { CurrentValue = 15 };
    using (var canceled = new CancellationTokenSource())
    {
        canceled.Cancel();
        try
        {
            InputTesting.RunAsync(session, 0, workingConnection, () => true, Persist, canceled.Token,
                ImmediateDelay).GetAwaiter().GetResult();
            Check(false, "Canceled tests do not write");
        }
        catch (OperationCanceledException)
        {
            Check(workingConnection.Writes == 0 && InputTesting.Load(journal, "device-a").Candidates[0].Outcome ==
                InputTestOutcome.Inconclusive, "Canceled tests do not write and save a recoverable inconclusive result");
        }
    }
    var changed = InputTesting.Clone(testProfile);
    changed.Inputs[0].Value = "6";
    try { InputTesting.Propose(restoredSession, false, changed); Check(false, "Evidence cannot migrate to a new value"); }
    catch (InvalidOperationException) { Check(true, "Evidence cannot migrate to a new value"); }
    workingConnection = new ScriptedInputMonitor { Capabilities = "(vcp(60(05 06)))", CapabilityFailuresRemaining = 2 };
    var inquiry = InputTesting.QueryAsync(workingConnection, () => true, CancellationToken.None,
        ImmediateDelay).GetAwaiter().GetResult();
    Check(inquiry.Advertised?.Inputs.Count == 2 && workingConnection.CapabilityReads == 3 &&
        workingConnection.Writes == 0, "Explicit inquiry retries transient capability failures without any writes");
    workingConnection = new ScriptedInputMonitor { CurrentValue = 15, CapabilityFailuresRemaining = 3 };
    inquiry = InputTesting.QueryAsync(workingConnection, () => true, CancellationToken.None,
        ImmediateDelay).GetAwaiter().GetResult();
    Check(inquiry.Advertised is null && inquiry.Current == 15 &&
        inquiry.Summary().Contains("Advertised inputs: unavailable") &&
        inquiry.Summary().Contains("Current input reported: 0x000F") &&
        inquiry.Diagnostics.Any(line => line.Contains("Capabilities read 3/3")) && workingConnection.Writes == 0,
        "Capability failure is reported separately from a successful current-input read without sending writes");
    workingConnection = new ScriptedInputMonitor { ReadFailuresRemaining = 3 };
    inquiry = InputTesting.QueryAsync(workingConnection, () => true, CancellationToken.None,
        ImmediateDelay).GetAwaiter().GetResult();
    Check(inquiry.Advertised?.Inputs.Count == 3 && inquiry.Current is null &&
        inquiry.Summary().Contains("Advertised inputs (unverified): 0x0005, 0x0006, 0x000F") &&
        inquiry.Summary().Contains("Current input: unavailable") &&
        inquiry.Diagnostics.Any(line => line.Contains("Input read 3/3")) && workingConnection.Writes == 0,
        "Current-input read failures remain visible even when advertised candidate inquiry succeeds");
    session = InputTesting.Create("device-a", testProfile, ["a"]);
    workingConnection = new ScriptedInputMonitor { CurrentValue = 5 };
    InputTesting.RunAsync(session, 0, workingConnection, () => true, Persist,
        CancellationToken.None, ImmediateDelay).GetAwaiter().GetResult();
    foreach (bool worked in new[] { true, false })
    {
        try { InputTesting.Confirm(session.Candidates[0], worked, "HDMI"); Check(false, "Already-selected input is not a transition"); }
        catch (InvalidOperationException) { Check(true, "Already-selected input cannot create false success or failure"); }
    }
    workingConnection.CurrentValue = 15;
    InputTesting.RunAsync(session, 0, workingConnection, () => true, Persist,
        CancellationToken.None, ImmediateDelay).GetAwaiter().GetResult();
    InputTesting.Confirm(session.Candidates[0], true, "HDMI");
    Persist();
    Check(InputTesting.Load(journal, "device-a").Candidates[0].Attempts.Count == 2 &&
        session.Candidates[0].Outcome == InputTestOutcome.ConfirmedWorking,
        "Repeating from another source preserves inconclusive history and validates the observed transition");
    workingConnection.CurrentValue = 15;
    workingConnection.IgnoreWrite = true;
    InputTesting.RunAsync(session, 0, workingConnection, () => true, Persist,
        CancellationToken.None, ImmediateDelay).GetAwaiter().GetResult();
    Check(session.Candidates[0].Outcome == InputTestOutcome.Inconclusive &&
        InputTesting.Propose(session, true).Inputs[0].Visible,
        "An uncertain repeat supersedes earlier success without silently hiding the input");
    var corruptEvidence = InputTesting.Clone(InputTesting.Propose(restoredSession, false));
    corruptEvidence.Inputs[0].TestEvidence[0].WriteAttempted = false;
    try { MonitorProfiles.Validate(corruptEvidence); Check(false, "Reject contradictory confirmation"); }
    catch (InvalidOperationException) { Check(true, "Saved confirmation cannot survive missing write evidence"); }
    corruptEvidence = InputTesting.Clone(InputTesting.Propose(restoredSession, false));
    corruptEvidence.Inputs[0].Value = "6";
    try { MonitorProfiles.Validate(corruptEvidence); Check(false, "Reject migrated evidence"); }
    catch (InvalidOperationException) { Check(true, "Saved evidence is pinned to its exact input command"); }
    File.WriteAllText(journal, "{\"Version\":1,\"MonitorIdentity\":null,\"Original\":null}");
    try { InputTesting.Load(journal, "device-a"); Check(false, "Reject missing session identity"); }
    catch (InvalidOperationException) { Check(true, "Corrupt resume identity reports a recoverable error"); }
    session = InputTesting.Create("device-a", testProfile, ["a"]);
    workingConnection = new ScriptedInputMonitor { CurrentValue = 15 };
    int saves = 0;
    try
    {
        InputTesting.RunAsync(session, 0, workingConnection, () => true, () =>
        {
            if (++saves > 1) throw new IOException("Disk unavailable after write");
            Persist();
        }, CancellationToken.None, ImmediateDelay).GetAwaiter().GetResult();
        Check(false, "Surface post-write journal failure");
    }
    catch (IOException)
    {
        Check(workingConnection.Writes == 1 && session.Candidates[0].Outcome == InputTestOutcome.Inconclusive &&
            InputTesting.Load(journal, "device-a").Candidates[0].Outcome == InputTestOutcome.Inconclusive,
            "Post-write disk failure sends no retry and retains a recoverable inconclusive intent");
    }
}
finally { Directory.Delete(testJournalDirectory, recursive: true); }
string loggingDirectory = Path.Combine(Path.GetTempPath(), "DisplayCommunicationTest-" + Guid.NewGuid().ToString("N"));
try
{
    string path = Path.Combine(loggingDirectory, "calls.jsonl");
    var trace = new MonitorCommunicationLog(path);
    int calls = 0;
    uint Read() { calls++; return 15; }
    trace.Invoke("G93SD", "monitor-a", "Read input", "VCP 0x60", Read, value => $"0x{value:X4}");
    Check(calls == 1 && !Directory.Exists(loggingDirectory),
        "Default-off communication logging neither creates files nor changes monitor calls");
    trace.Enabled = true;
    trace.Invoke("G93SD", "monitor-a", "Read input", "VCP 0x60", Read, value => $"0x{value:X4}");
    var nativeFailure = new System.ComponentModel.Win32Exception(123, "I2C failure");
    try
    {
        trace.Invoke<uint>("G93SD", "monitor-a", "Write input", "VCP 0x60 = 0x0005",
            () => throw nativeFailure, value => value.ToString());
        Check(false, "Preserve monitor failure");
    }
    catch (System.ComponentModel.Win32Exception error)
    {
        Check(ReferenceEquals(error, nativeFailure), "Logging retains the original monitor exception");
    }
    var lines = File.ReadAllLines(path);
    using (var read = JsonDocument.Parse(lines[0]))
    using (var failed = JsonDocument.Parse(lines[1]))
    {
        Check(read.RootElement.GetProperty("Reply").GetString() == "0x000F" &&
            read.RootElement.GetProperty("MonitorIdentity").GetString() == "monitor-a" &&
            read.RootElement.GetProperty("DurationMilliseconds").GetDouble() >= 0 &&
            read.RootElement.GetProperty("StartedUtc").GetDateTimeOffset().Offset == TimeSpan.Zero &&
            failed.RootElement.GetProperty("ErrorCode").GetInt32() == 123 &&
            !failed.RootElement.GetProperty("Success").GetBoolean(),
            "Detailed records preserve target, request/reply, UTC timing and native failure codes");
    }
    long originalLength = new FileInfo(path).Length;
    trace.Enabled = false;
    trace.Invoke("G93SD", "monitor-a", "Read input", "VCP 0x60", Read, value => value.ToString());
    Check(calls == 3 && new FileInfo(path).Length == originalLength,
        "Disabling detailed logging stops writes without suppressing monitor communications");
    trace.Enabled = true;
    trace.Invoke("G93SD", "monitor-a", "Read input", null, () =>
    {
        trace.Enabled = false;
        return 15u;
    }, value => value.ToString());
    Check(new FileInfo(path).Length == originalLength, "Disabling during an outstanding call prevents its later log write");
    trace.Enabled = true;
    for (int i = 0; i < 140; i++)
        trace.Invoke("G93SD", "monitor-a", "Read capabilities", null, () => new string('x', 20000), value => value);
    using (var record = JsonDocument.Parse(File.ReadLines(path).Last()))
        Check(File.Exists(trace.PreviousFilePath) && new FileInfo(path).Length <= MonitorCommunicationLog.MaximumFileBytes &&
            new FileInfo(trace.PreviousFilePath).Length <= MonitorCommunicationLog.MaximumFileBytes &&
            record.RootElement.GetProperty("ReplyTruncated").GetBoolean(),
            "Communication logs rotate to two bounded files and explicitly mark truncated large replies");
    string blocked = Path.Combine(loggingDirectory, "not-a-directory");
    File.WriteAllText(blocked, "fixture");
    var unavailable = new MonitorCommunicationLog(Path.Combine(blocked, "calls.jsonl")) { Enabled = true };
    uint result = unavailable.Invoke("G93SD", "monitor-a", "Read input", null, () => 5u, value => value.ToString());
    Check(result == 5 && unavailable.Failure is IOException && !unavailable.Enabled,
        "Disk failure explicitly stops logging while preserving the successful monitor result");
    string legacy = Path.Combine(loggingDirectory, "OdysseyInputSwitcher");
    Directory.CreateDirectory(legacy);
    File.WriteAllText(Path.Combine(legacy, "monitor-profiles.json"), "{\"saved-monitor\":{}}");
    Check(AppPaths.SettingsDirectory(loggingDirectory) == legacy, "Renamed app retains existing monitor settings in place");
    string currentSettingsDirectory = Path.Combine(loggingDirectory, AppPaths.DirectoryName);
    Directory.CreateDirectory(Path.Combine(currentSettingsDirectory, "diagnostics"));
    Check(AppPaths.SettingsDirectory(loggingDirectory) == legacy,
        "Creating branded diagnostic logs does not redirect the next launch away from existing profiles");
    File.WriteAllText(Path.Combine(currentSettingsDirectory, "preferences.json"), "{}");
    Check(AppPaths.SettingsDirectory(loggingDirectory) == currentSettingsDirectory, "Existing new-brand settings take priority over legacy settings");
    Check(!JsonSerializer.Deserialize<Preferences>("{}")!.DetailedMonitorLogging,
        "Older preferences keep detailed communication logging off by default");
}
finally { if (Directory.Exists(loggingDirectory)) Directory.Delete(loggingDirectory, recursive: true); }
var windowsTargets = new[]
{
    new WindowsDisplayTarget(@"\\.\DISPLAY1", "interface-a", "Odyssey G93SD", 5, 0x4C2D, 0x7196),
    new WindowsDisplayTarget(@"\\.\DISPLAY2", "interface-b", "Odyssey G93SD")
};
var odysseyIdentity = WindowsMonitorIdentity.Resolve(@"\\.\DISPLAY1", "interface-a",
    "Generic Monitor (Odyssey G93SD)", "Generic PnP Monitor", 1, windowsTargets, true);
Check(odysseyIdentity.Name == "Odyssey G93SD" && odysseyIdentity.StableId == "interface-a" &&
    odysseyIdentity.Identified && odysseyIdentity.Diagnostics.Contains("Generic PnP Monitor") &&
    odysseyIdentity.Diagnostics.Contains("EDID"),
    "Use the correctly matched Windows/EDID model instead of the generic physical-monitor label, retaining both diagnostic sources");
Check(WindowsMonitorIdentity.Resolve(@"\\.\DISPLAY2", "INTERFACE-B", "", "Generic PnP Monitor",
    1, windowsTargets, true).StableId == "interface-b",
    "Identical model names never collapse two distinct monitor interfaces");
Check(WindowsMonitorIdentity.Resolve(@"\\.\DISPLAY1", null, "", "Generic PnP Monitor",
    1, windowsTargets, true).StableId == "interface-a",
    "A unique complete active Windows target supplies an identity when EnumDisplayDevices cannot");
Check(WindowsMonitorIdentity.Resolve(@"\\.\DISPLAY1", null, "", "Generic PnP Monitor",
    1, windowsTargets, false).StableId is null,
    "An incomplete metadata query cannot turn a possibly ambiguous target into a unique identity");
var mirroredTargets = windowsTargets.Append(new WindowsDisplayTarget(@"\\.\DISPLAY1", "interface-c", "Other model")).ToArray();
Check(WindowsMonitorIdentity.Resolve(@"\\.\DISPLAY1", null, "", "Generic PnP Monitor",
    1, mirroredTargets, true).StableId is null &&
    WindowsMonitorIdentity.Resolve(@"\\.\DISPLAY1", "interface-a", "", "Generic PnP Monitor",
        2, windowsTargets, true).StableId is null,
    "Mirrored paths and multiple physical handles cannot inherit the first monitor's identity or model");
var conflictIdentity = WindowsMonitorIdentity.Resolve(@"\\.\DISPLAY1", "different-interface",
    "Wrong model", "Generic PnP Monitor", 1, windowsTargets, true);
Check(conflictIdentity.StableId is null && !conflictIdentity.Identified,
    "Conflicting Windows interface sources cannot attach another display's name or settings");
var genericIdentity = WindowsMonitorIdentity.Resolve(@"\\.\DISPLAY3", "interface-generic",
    "Generic Monitor", "Generic PnP Monitor", 1, [], true);
Check(!genericIdentity.Identified && genericIdentity.Name == "Unidentified monitor" &&
    genericIdentity.StableId == "interface-generic",
    "Unknown model names are stated plainly without discarding a reliable per-connection Windows identity");
Check(WindowsMonitorIdentity.Resolve(@"\\.\DISPLAY3", "interface-generic",
    "Generic Monitor (Odyssey G93SD)", "Generic PnP Monitor", 1, [], false).Name ==
    "Generic Monitor (Odyssey G93SD)",
    "Retain the richer EnumDisplayDevices name when active display metadata is unavailable");
var capabilityMonitor = new FakeMonitor { Capabilities = "(prot(monitor) model(Test) vcp(10 60(0f 10 11 12 99 11) D6(01 04)))" };
var discoveredInputs = MonitorProfiles.Discover(capabilityMonitor);
Check(discoveredInputs.Inputs.Select(input => input.Value).SequenceEqual(
    ["0x000F", "0x0010", "0x0011", "0x0012", "0x0099"]) &&
    discoveredInputs.Inputs.Select(input => input.Name).SequenceEqual(
    ["Input 1", "Input 2", "Input 3", "Input 4", "Input 5"]) &&
    !discoveredInputs.Configured && discoveredInputs.Source == InputConfigurationSource.Advertised,
    "Advertised values retain neutral numeric names and unreviewed provenance instead of assumed physical port mappings");
Check(MonitorProfiles.FromCapabilities("(vcp(60(05 06)))").Inputs.Select(input => input.Name)
    .SequenceEqual(["Input 1", "Input 2"]),
    "Odyssey custom HDMI values cannot be mislabeled as confirmed Composite inputs");
var numberedInputs = InputTesting.MergeInquiry(MonitorProfiles.FromCapabilities("(vcp(60(0F)))"),
    MonitorProfiles.FromCapabilities("(vcp(60(05 06)))"));
Check(numberedInputs.Inputs.Select(input => input.Name).SequenceEqual(["Input 1", "Input 2", "Input 3"]),
    "New queried values receive distinct neutral numbered names without replacing existing input names");
Check(capabilityMonitor.Reads == 1 && capabilityMonitor.Writes == 0,
    "First-run capability discovery performs exactly one read and no input writes");
foreach (string invalid in new[]
{
    "", "(vcp(10 D6(01 04)))", "(vcp(60))", "(vcp(60()))", "(vcp(60(0F GG)))",
    "(vcp(60(10000)))", "(vcp(60(0F))", "(vcp(60(0F))))", "(vcp(60(0F) 60(11)))",
    "(model(60(11)) vcp(10))", "(model(vcp(60(11))) vcp(10))"
})
{
    try
    {
        MonitorProfiles.FromCapabilities(invalid);
        Check(false, "Incomplete or unsupported capabilities require manual setup");
    }
    catch (InvalidOperationException)
    {
        Check(true, "Incomplete or unsupported capabilities require manual setup");
    }
}
string profilesDirectory = Path.Combine(Path.GetTempPath(), "OdysseyProfilesTest-" + Guid.NewGuid());
Directory.CreateDirectory(profilesDirectory);
try
{
    string path = Path.Combine(profilesDirectory, "profiles.json");
    var migrated = MonitorProfiles.FromLegacy(
        InputSettings.Resolve(new Dictionary<string, string?> { ["HDMI"] = "0x1234" }),
        InputDisplayNames.Resolve(new Dictionary<string, string?> { ["HDMI"] = "Work PC" }),
        InputVisibility.Resolve(new Dictionary<string, bool?> { ["Micro HDMI"] = false }));
    File.WriteAllText(path, JsonSerializer.Serialize(new Dictionary<string, MonitorProfile>
    {
        ["monitor-a"] = discoveredInputs, ["monitor-b"] = migrated
    }));
    var restored = MonitorProfiles.Load(path);
    Check(restored["MONITOR-A"].Inputs.Count == 5 &&
        restored["monitor-b"].Inputs[1].Name == "Work PC" &&
        restored["monitor-b"].Inputs[1].Value == "0x1234" && !restored["monitor-b"].Inputs[2].Visible,
        "Per-monitor profiles preserve generic inputs and explicitly imported legacy names, values and visibility");
    Check(!restored.ContainsKey("unrelated-monitor"),
        "Legacy migration never applies a profile to an unrelated monitor");
    Check(!restored["monitor-a"].Configured && restored["monitor-b"].Configured,
        "Persistence distinguishes advertised candidates from explicitly user-configured settings");
    var returningMonitor = new FakeMonitor { Capabilities = "not supported" };
    var remembered = MonitorProfiles.GetOrDiscover(returningMonitor, "MONITOR-B", restored);
    Check(remembered.Remembered && remembered.Profile == restored["monitor-b"] &&
        returningMonitor.Reads == 0 && returningMonitor.Writes == 0,
        "Returning monitors reuse all saved input settings without capability reads or writes");
    File.WriteAllText(path, JsonSerializer.Serialize(restored));
    var afterDisconnect = MonitorProfiles.Load(path);
    Check(MonitorProfiles.GetOrDiscover(returningMonitor, "monitor-b", afterDisconnect).Remembered &&
        afterDisconnect.Count == 2 && returningMonitor.Reads == 0,
        "Restarting with disconnected monitors retains their profiles for reconnection");
    var firstMonitor = new FakeMonitor { Capabilities = "(vcp(60(0F 11)))" };
    var unavailableMonitor = new FakeMonitor { Capabilities = "(vcp(10))" };
    var thirdMonitor = new FakeMonitor { Capabilities = "(vcp(60(12)))" };
    var discoveries = new[] { firstMonitor, unavailableMonitor, thirdMonitor }
        .Select(connection => MonitorProfiles.GetOrDiscover(connection, null, restored)).ToArray();
    Check(discoveries[0].Profile.Inputs.Count == 2 && discoveries[1].Error is InvalidOperationException &&
        discoveries[2].Profile.Inputs.Count == 1 && discoveries.All(discovery => !discovery.Remembered) &&
        new[] { firstMonitor, unavailableMonitor, thirdMonitor }.All(connection => connection.Reads == 1 && connection.Writes == 0),
        "First-run discovery includes every monitor and continues after unsupported capabilities without any writes");
    var ambiguous = MonitorProfiles.GetOrDiscover(thirdMonitor, null, restored);
    Check(!ambiguous.Remembered && thirdMonitor.Reads == 2,
        "A monitor without unique identity cannot inherit an unrelated saved profile");
    File.WriteAllText(path, "{\"monitor-a\":{\"Inputs\":[{\"Id\":\"x\",\"Name\":\"Wrong HDMI\",\"Value\":\"17\"}]}}");
    var oldProfile = MonitorProfiles.Load(path)["monitor-a"];
    Check(!oldProfile.Configured && oldProfile.Source == InputConfigurationSource.Unknown &&
        oldProfile.Inputs[0].Name == "Wrong HDMI" && oldProfile.Inputs[0].Value == "17",
        "Pre-provenance profiles keep all values for review without silently trusting old automatically discovered mappings");
    File.WriteAllText(path, "{\"monitor-a\":{\"Inputs\":[{\"Id\":\"x\",\"Name\":\"HDMI\",\"Value\":\"65536\"}]}}");
    try
    {
        MonitorProfiles.Load(path);
        Check(false, "Reject invalid saved profiles without substituting Odyssey defaults");
    }
    catch (InvalidOperationException)
    {
        Check(true, "Reject invalid saved profiles without substituting Odyssey defaults");
    }
}
finally { Directory.Delete(profilesDirectory, recursive: true); }
var primaryArea = new System.Drawing.Rectangle(0, 0, 1920, 1040);
var secondaryArea = new System.Drawing.Rectangle(-1280, 0, 1280, 984);
var windowSize = new System.Drawing.Size(500, 240);
Check(WindowPlacement.Resolve(null, windowSize, [secondaryArea, primaryArea], primaryArea) ==
    new System.Drawing.Point(710, 400), "First launch centers on the primary working area, not the cursor's monitor");
Check(WindowPlacement.Resolve(new WindowLocation { X = -1000, Y = 200 }, windowSize,
    [secondaryArea, primaryArea], primaryArea) == new System.Drawing.Point(-1000, 200),
    "Remember positions on secondary displays with negative coordinates");
Check(WindowPlacement.Resolve(new WindowLocation { X = -1000, Y = 200 }, windowSize,
    [primaryArea], primaryArea) == new System.Drawing.Point(710, 400),
    "Disconnected displays fall back to the primary display center");
Check(WindowPlacement.Resolve(new WindowLocation { X = 1800, Y = 950 }, windowSize,
    [primaryArea], primaryArea) == new System.Drawing.Point(1420, 800),
    "Clamp partly off-screen windows after resolution or DPI changes");
Check(WindowPlacement.Resolve(new WindowLocation { X = int.MaxValue, Y = int.MinValue }, windowSize,
    [primaryArea], primaryArea) == new System.Drawing.Point(710, 400),
    "Extreme saved coordinates recover without arithmetic overflow");
Check(InputVisibility.Resolve(null).Values.All(visible => visible),
    "All inputs are visible by default for existing installations");
var visibilitySettings = InputVisibility.Resolve(new Dictionary<string, bool?> { ["HDMI"] = false });
Check(!visibilitySettings["HDMI"] && visibilitySettings["DisplayPort"] && visibilitySettings["Micro HDMI"],
    "Explicitly hidden inputs stay hidden and missing visibility keys default to shown");
try
{
    InputVisibility.Resolve(new Dictionary<string, bool?> { ["HDMI"] = null });
    Check(false, "Reject corrupt visibility rather than silently hiding an input");
}
catch (InvalidOperationException)
{
    Check(true, "Reject corrupt visibility rather than silently hiding an input");
}
var customNames = InputDisplayNames.Resolve(new Dictionary<string, string?>
{
    ["HDMI"] = "  Work PC & console  "
});
Check(customNames["HDMI"] == "Work PC & console" && customNames["DisplayPort"] == "DisplayPort",
    "Names are trimmed and missing identities retain original labels");
Check(InputSettings.Resolve(new Dictionary<string, string?> { ["HDMI"] = "0x1234" })["HDMI"] == "0x1234",
    "Input mappings remain keyed by stable identity, not custom labels");
Check(InputDisplayNames.Resolve(new Dictionary<string, string?> { ["HDMI"] = new string('W', 48) })["HDMI"].Length == 48,
    "Accept the maximum-length display name");
foreach (string? invalid in new string?[] { null, "", "   ", new string('W', 49), "PC\r\nconsole", "PC\tconsole", "PC\0" })
{
    try
    {
        InputDisplayNames.Resolve(new Dictionary<string, string?> { ["HDMI"] = invalid });
        Check(false, "Reject invalid display name");
    }
    catch (InvalidOperationException)
    {
        Check(true, "Reject invalid display name");
    }
}
Check(InputDisplayNames.Resolve(new Dictionary<string, string?> { ["HDMI"] = "Caf\u00e9 PC" })["HDMI"] == "Caf\u00e9 PC",
    "Allow Unicode device names");
InputSwitch.Send(monitor, 0x1234);
Check(monitor.Writes == 1 && monitor.LastValue == 0x1234, "Send precisely one configured write");
Check(monitor.Reads == 0, "Do not read back after switch");
try
{
    InputSwitch.Send(null, 17);
    Check(false, "Require explicit monitor selection");
}
catch (InvalidOperationException)
{
    Check(true, "Require explicit monitor selection");
}
try
{
    InputSwitch.Send(monitor, 65536);
    Check(false, "Reject oversized write");
}
catch (ArgumentOutOfRangeException)
{
    Check(monitor.Writes == 1, "Rejected value does not write");
}
monitor.Fail = true;
try
{
    InputSwitch.Send(monitor, 17);
    Check(false, "Propagate write failure");
}
catch (InvalidOperationException)
{
    Check(monitor.Writes == 2 && monitor.Reads == 0, "No retry or success-shaped fallback on failure");
}
Check(Marshal.SizeOf<NativeMethods.PhysicalMonitor>() == IntPtr.Size + 256, "Native physical monitor layout");
var rollbackMonitor = new ScriptedInputMonitor { CurrentValue = 15 };
var rollbackWrites = new List<uint>();
void SendRollbackInput(IMonitorConnection target, uint input)
{
    rollbackWrites.Add(input);
    InputSwitch.Send(target, input);
}
bool SwitchAndConfirm(Func<uint, Task<bool>> confirm, bool requiresConfirmation = true,
    Func<bool>? current = null) => InputSwitch.SendWithRollbackAsync(rollbackMonitor, 5, requiresConfirmation,
        confirm, current ?? (() => true), target => target.ReadInput(), SendRollbackInput).GetAwaiter().GetResult();
Check(SwitchAndConfirm(previous =>
{
    Check(previous == 15 && rollbackMonitor.CurrentValue == 5, "Confirmation follows the write and receives the original input");
    return Task.FromResult(true);
}) && rollbackWrites.SequenceEqual([5u]) && rollbackMonitor.Reads == 1,
    "Confirmed switches send one command with one pre-switch read and no readback");
rollbackMonitor.CurrentValue = 15;
rollbackWrites.Clear();
Check(!SwitchAndConfirm(_ => Task.FromResult(false)) && rollbackWrites.SequenceEqual([5u, 15u]) &&
    rollbackMonitor.CurrentValue == 15, "Unconfirmed switches restore exactly the input read before switching");
rollbackMonitor.CurrentValue = 15;
rollbackWrites.Clear();
try
{
    SwitchAndConfirm(_ => throw new InvalidOperationException("Prompt interrupted"));
    Check(false, "Interrupted prompts fail explicitly");
}
catch (InvalidOperationException)
{
    Check(rollbackWrites.SequenceEqual([5u, 15u]), "A failed prompt restores the original input before reporting the error");
}
rollbackWrites.Clear();
rollbackMonitor.ReadFailuresRemaining = 1;
try
{
    SwitchAndConfirm(_ => Task.FromResult(true));
    Check(false, "Previous-input read failure blocks switching");
}
catch (System.ComponentModel.Win32Exception)
{
    Check(rollbackWrites.Count == 0, "Never switch when the previous input cannot be read");
}
try
{
    SwitchAndConfirm(_ => Task.FromResult(true), current: () => false);
    Check(false, "A stale monitor blocks switching");
}
catch (InvalidOperationException)
{
    Check(rollbackWrites.Count == 0, "A topology change during the previous-input read sends no command");
}
try
{
    SwitchAndConfirm(_ =>
    {
        rollbackMonitor.FailWrite = true;
        return Task.FromResult(false);
    });
    Check(false, "Disconnected rollback must report failure");
}
catch (InvalidOperationException error)
{
    Check(rollbackWrites.SequenceEqual([5u, 15u]) && error.Message.Contains("Source control"),
        "Failed rollback reports manual recovery without retrying or claiming restoration");
}
rollbackMonitor.FailWrite = false;
rollbackWrites.Clear();
int readsBeforeSkippedConfirmation = rollbackMonitor.Reads;
Check(SwitchAndConfirm(_ => throw new InvalidOperationException("Opted-out input should not prompt"), requiresConfirmation: false) &&
    rollbackWrites.SequenceEqual([5u]) && rollbackMonitor.Reads == readsBeforeSkippedConfirmation,
    "Opted-out inputs switch once without a prompt or unnecessary input read");
Check(Marshal.SizeOf<NativeMethods.MonitorInfo>() == 104, "Native MONITORINFOEXW layout");
Check(Marshal.SizeOf<NativeMethods.DisplayDevice>() == 840, "Native DISPLAY_DEVICEW layout");
Check(MonitorSelection.Choose([], "saved") == -1, "No selection when disconnected");
Check(MonitorSelection.Choose(["only"], "missing") == 0, "Auto-select the sole monitor");
Check(MonitorSelection.Choose([null], null) == 0, "Sole monitor does not require a persistable identity");
Check(MonitorSelection.Choose(["first", "second"], null) == -1, "Multiple monitors require a default or user choice");
Check(MonitorSelection.Choose(["first", "second"], "second") == 1, "Select the saved default, not the first display");
Check(MonitorSelection.Choose(["second", "first"], "second") == 0, "Default survives enumeration order changes");
Check(MonitorSelection.Choose(["first", "second"], "missing") == -1, "Do not fall back to another display when default is absent");
Check(MonitorSelection.Choose(["same", "SAME"], "same") == -1, "Duplicate identities never select an arbitrary display");
Check(MonitorSelection.FindUnique([null, "second"], "SECOND") == 1, "Windows interface identity matching is case-insensitive");
var persisted = JsonSerializer.Serialize(new Preferences
{
    DefaultMonitorId = "second",
    SuppressSwitchConfirmation = true
});
var restoredPreferences = JsonSerializer.Deserialize<Preferences>(persisted)!;
Check(MonitorSelection.Choose(["second", "first"], restoredPreferences.DefaultMonitorId) == 0,
    "Persisted default is restored by identity rather than list position");
Check(restoredPreferences.SuppressSwitchConfirmation,
    "Input confirmation preference persists with monitor preferences");
Check(!JsonSerializer.Deserialize<Preferences>("{}")!.SuppressSwitchConfirmation,
    "Missing confirmation preference retains the warning by default");
int releases = 0;
var zeroHandle = new PhysicalMonitorHandle(0, handle =>
{
    Check(handle == 0, "Preserve valid zero physical-monitor handle");
    releases++;
    return true;
});
Check(!zeroHandle.IsInvalid, "Zero is a valid physical-monitor handle");
zeroHandle.Dispose();
zeroHandle.Dispose();
Check(releases == 1, "Release even a zero handle exactly once");

void Reject<T>(Action action, string description) where T : Exception
{
    try { action(); Check(false, description); }
    catch (T) { Check(true, description); }
}
string ReleaseJson(string tag = "v1.3.0", bool prerelease = false, bool draft = false,
    string? digest = null, string? url = null, string runtime = "win-x64") =>
    JsonSerializer.Serialize(new
    {
        tag_name = tag, draft, prerelease,
        assets = new[] { new
        {
            name = $"ConnectedDisplayInputSelector-{runtime}.zip",
            browser_download_url = url ?? $"{ReleaseUpdater.RepositoryUrl}/releases/download/{tag}/ConnectedDisplayInputSelector-{runtime}.zip",
            digest = digest ?? "sha256:" + new string('a', 64)
        } }
    });
var current = new Version(1, 2, 0, 0);
Check(ReleaseUpdater.ParseRelease(ReleaseJson(), current, Architecture.X64)?.Version == new Version(1, 3, 0, 0),
    "Offer a newer stable release with normalized version components");
Check(ReleaseUpdater.ParseRelease(ReleaseJson("v2"), new Version(1, 4, 1), Architecture.X64)?.Version ==
    new Version(2, 0, 0, 0), "Offer the first whole-number release after a legacy release");
Check(ReleaseUpdater.ParseRelease(ReleaseJson("v3", runtime: "win-arm64"), new Version(2, 0, 0, 0),
    Architecture.Arm64)?.Version == new Version(3, 0, 0, 0), "Offer subsequent whole-number ARM64 releases");
foreach (string tag in new[] { "v2", "2", "v1", "v1.4.1" })
    Check(ReleaseUpdater.ParseRelease(ReleaseJson(tag), new Version(2, 0, 0, 0), Architecture.X64) is null,
        "Do not offer current or older releases after migration: " + tag);
foreach (string tag in new[] { "v0", "v02", "v2.1", "v-2", "v2-beta", "v2147483648" })
    Reject<InvalidDataException>(() => ReleaseUpdater.ParseVersion(tag), "Reject malformed whole-number version " + tag);
Check(ReleaseUpdater.FormatVersion(new Version(2, 0, 0, 0)) == "2" &&
    ReleaseUpdater.FormatVersion(ReleaseUpdater.ParseVersion("v3")) == "3",
    "Display whole-number versions without binary-version padding");
Check(ReleaseUpdater.FormatVersion(new Version(1, 4, 1, 0)) == "1.4.1" &&
    ReleaseUpdater.FormatVersion(new Version(1, 4, 1, 2)) == "1.4.1.2",
    "Preserve legacy version components for display");
Check(ReleaseUpdater.ParseRelease(ReleaseJson(runtime: "win-arm64"), current, Architecture.Arm64)!
    .DownloadUrl.AbsolutePath.EndsWith("ConnectedDisplayInputSelector-win-arm64.zip"), "Select native ARM64 asset");
foreach (string tag in new[] { "v1.2.0", "1.2.0.0", "v1.1.0" })
    Check(ReleaseUpdater.ParseRelease(ReleaseJson(tag), current, Architecture.X64) is null,
        "Do not offer current or older release " + tag);
Check(ReleaseUpdater.ParseRelease(ReleaseJson(prerelease: true), current, Architecture.X64) is null,
    "Do not offer prereleases");
Check(ReleaseUpdater.ParseRelease(ReleaseJson(draft: true), current, Architecture.X64) is null,
    "Do not offer drafts");
Reject<InvalidDataException>(() => ReleaseUpdater.ParseRelease(ReleaseJson("v2.0.0-beta"), current, Architecture.X64),
    "Reject non-stable version tag");
Reject<InvalidDataException>(() => ReleaseUpdater.ParseRelease(ReleaseJson(digest: ""), current, Architecture.X64),
    "Reject missing digest rather than silently skipping verification");
Reject<InvalidDataException>(() => ReleaseUpdater.ParseRelease(ReleaseJson(url: "https://example.com/update.zip"), current, Architecture.X64),
    "Reject assets outside the repository");
Reject<InvalidDataException>(() => ReleaseUpdater.ParseRelease(ReleaseJson(), current, Architecture.Arm64),
    "Reject missing matching architecture instead of installing x64 on ARM64");
Reject<PlatformNotSupportedException>(() => ReleaseUpdater.ParseRelease(ReleaseJson(), current, Architecture.X86),
    "Reject unsupported process architectures");
string testDirectory = UpdateInstaller.CreateDirectory();
Check(StartupRegistration.CreateCommand(@"C:\Program Files\Odyssey\Input Switcher.exe") ==
    "\"C:\\Program Files\\Odyssey\\Input Switcher.exe\" --tray",
    "Startup command quotes paths with spaces and launches directly in tray mode");
Reject<ArgumentException>(() => StartupRegistration.CreateCommand("relative.exe"),
    "Reject relative startup paths");
Reject<ArgumentException>(() => StartupRegistration.CreateCommand("C:\\bad\"path.exe"),
    "Reject quotes that could corrupt the startup command");
try
{
    UpdateInstaller.ValidateDirectory(testDirectory);
    if (!ReleaseUpdater.IsSingleFileBuild())
    {
        Reject<InvalidOperationException>(() => ReleaseUpdater.StartInstaller(testDirectory),
            "Source apphosts cannot be copied as standalone installers");
        Reject<InvalidOperationException>(() => StartupRegistration.SetEnabled(true),
            "Development builds reject startup registration before writing the registry");
    }
    Reject<InvalidDataException>(() => UpdateInstaller.ValidateDirectory(Path.GetTempPath()),
        "Reject cleanup of arbitrary directories");
    string archivePath = Path.Combine(testDirectory, "test.zip");
    void MakeArchive(params (string Name, byte[] Bytes)[] entries)
    {
        File.Delete(archivePath);
        using var archive = ZipFile.Open(archivePath, ZipArchiveMode.Create);
        foreach (var entry in entries)
        {
            using var stream = archive.CreateEntry(entry.Name).Open();
            stream.Write(entry.Bytes);
        }
    }
    byte[] executable = [(byte)'M', (byte)'Z', 1, 2];
    MakeArchive((ReleaseUpdater.ExecutableName, executable), ("../escaped.exe", executable));
    string payload = Path.Combine(testDirectory, "payload.exe");
    ReleaseUpdater.ExtractExecutable(archivePath, payload);
    Check(File.ReadAllBytes(payload).SequenceEqual(executable), "Extract exactly the root executable");
    Check(!File.Exists(Path.Combine(Path.GetDirectoryName(testDirectory)!, "escaped.exe")),
        "Ignore traversal entries instead of extracting them");
    Reject<InvalidDataException>(() => ReleaseUpdater.ValidateExecutable(payload, new Version(1, 3, 0),
        RuntimeInformation.ProcessArchitecture), "Reject MZ-only payload before installation");
    File.Delete(payload);
    MakeArchive(("nested/" + ReleaseUpdater.ExecutableName, executable));
    Reject<InvalidDataException>(() => ReleaseUpdater.ExtractExecutable(archivePath, payload),
        "Reject packages missing the root executable");
    MakeArchive((ReleaseUpdater.ExecutableName, executable), (ReleaseUpdater.ExecutableName, executable));
    Reject<InvalidDataException>(() => ReleaseUpdater.ExtractExecutable(archivePath, payload),
        "Reject duplicate executable entries");
    MakeArchive((ReleaseUpdater.ExecutableName, [1, 2, 3]));
    Reject<InvalidDataException>(() => ReleaseUpdater.ExtractExecutable(archivePath, payload),
        "Reject non-executable payload");
    File.Delete(payload);
    string fixture = Environment.ProcessPath!;
    var fixtureInfo = FileVersionInfo.GetVersionInfo(fixture);
    var fixtureVersion = new Version(fixtureInfo.FileMajorPart, fixtureInfo.FileMinorPart,
        fixtureInfo.FileBuildPart, fixtureInfo.FilePrivatePart);
    byte[] fixtureBytes = File.ReadAllBytes(fixture);
    MakeArchive((ReleaseUpdater.ExecutableName, fixtureBytes));
    byte[] zipBytes = File.ReadAllBytes(archivePath);
    var update = new ReleaseUpdate(fixtureVersion, new Uri(ReleaseUpdater.RepositoryUrl),
        Convert.ToHexString(SHA256.HashData(zipBytes)));
    using (var updater = new ReleaseUpdater(new HttpClient(new ArchiveHandler(zipBytes))))
    {
        string staged = await updater.StageAsync(update, CancellationToken.None);
        try
        {
            Check(File.ReadAllBytes(Path.Combine(staged, "payload.exe")).SequenceEqual(fixtureBytes),
                "Stage only SHA-256-verified bytes with valid architecture and version");
        }
        finally { Directory.Delete(staged, recursive: true); }
        try
        {
            await updater.StageAsync(update with { Sha256 = new string('0', 64) }, CancellationToken.None);
            Check(false, "Reject tampered download");
        }
        catch (InvalidDataException) { Check(true, "Reject tampered download"); }
        using var canceled = new CancellationTokenSource();
        canceled.Cancel();
        try
        {
            await updater.StageAsync(update, canceled.Token);
            Check(false, "Cancel update staging");
        }
        catch (OperationCanceledException) { Check(true, "Cancel update staging"); }
    }
    MakeArchive((ReleaseUpdater.ExecutableName, executable));
    byte[] invalidZip = File.ReadAllBytes(archivePath);
    using (var updater = new ReleaseUpdater(new HttpClient(new ArchiveHandler(invalidZip))))
    {
        try
        {
            await updater.StageAsync(update with { Sha256 = Convert.ToHexString(SHA256.HashData(invalidZip)) },
                CancellationToken.None);
            Check(false, "Reject invalid executable even when archive digest is correct");
        }
        catch (InvalidDataException) { Check(true, "Reject invalid executable even when archive digest is correct"); }
    }
    using (var updater = new ReleaseUpdater(new HttpClient(new ArchiveHandler(zipBytes))))
    {
        try
        {
            await updater.StageAsync(update with { Version = new Version(fixtureVersion.Major + 1, 0, 0) },
                CancellationToken.None);
            Check(false, "Reject version-mismatched executable during staging");
        }
        catch (InvalidDataException) { Check(true, "Reject version-mismatched executable during staging"); }
    }
    ReleaseUpdater.ValidateExecutable(fixture, fixtureVersion, RuntimeInformation.ProcessArchitecture);
    Reject<InvalidDataException>(() => ReleaseUpdater.ValidateExecutable(fixture,
        new Version(fixtureVersion.Major + 1, 0, 0), RuntimeInformation.ProcessArchitecture),
        "Reject executable whose embedded version differs from its release");
    Reject<InvalidDataException>(() => ReleaseUpdater.ValidateExecutable(fixture, fixtureVersion,
        RuntimeInformation.ProcessArchitecture == Architecture.Arm64 ? Architecture.X64 : Architecture.Arm64),
        "Reject executable with the wrong process architecture");
    File.WriteAllBytes(payload, fixtureBytes[..(fixtureBytes.Length / 2)]);
    Reject<InvalidDataException>(() => ReleaseUpdater.ValidateExecutable(payload, fixtureVersion,
        RuntimeInformation.ProcessArchitecture), "Reject truncated executable section data");
    using (var process = Process.GetCurrentProcess())
    {
        File.WriteAllText(Path.Combine(testDirectory, "ready"), "-1");
        Reject<TimeoutException>(() => UpdateInstaller.WaitForReady(process, testDirectory,
            TimeSpan.FromMilliseconds(150)), "Ignore readiness signals from another process");
        UpdateInstaller.SignalReady(testDirectory);
        UpdateInstaller.WaitForReady(process, testDirectory, TimeSpan.FromSeconds(1));
        Check(true, "Accept atomic initialization readiness signal for the expected process");
        File.Delete(Path.Combine(testDirectory, "ready"));
    }
    bool forceCloseOffered = false;
    Reject<OperationCanceledException>(() => UpdateInstaller.WaitForParentExit(
        Environment.ProcessId, Environment.ProcessPath!, TimeSpan.Zero, () =>
        {
            forceCloseOffered = true;
            return false;
        }), "Cancel update when user declines force-closing the app");
    Check(forceCloseOffered, "Offer force-close after graceful app exit times out");
    string testHost = Environment.ProcessPath!;
    var childStart = new ProcessStartInfo(testHost) { UseShellExecute = false };
    if (Path.GetFileNameWithoutExtension(testHost).Equals("dotnet", StringComparison.OrdinalIgnoreCase))
        childStart.ArgumentList.Add(System.Reflection.Assembly.GetExecutingAssembly().Location);
    childStart.ArgumentList.Add("--update-wait-test");
    string childReady = Path.Combine(testDirectory, "force-close-child-ready");
    childStart.ArgumentList.Add(childReady);
    using (var child = Process.Start(childStart) ?? throw new InvalidOperationException("Could not start update test child."))
    {
        try
        {
            var deadline = Stopwatch.StartNew();
            while (!File.Exists(childReady) && !child.HasExited && deadline.Elapsed < TimeSpan.FromSeconds(30))
                Thread.Sleep(50);
            if (!File.Exists(childReady))
                throw new InvalidOperationException("Update test child did not initialize.");
            UpdateInstaller.WaitForParentExit(child.Id, testHost, TimeSpan.Zero, () => true);
            Check(child.HasExited, "Force-close only the approved update parent process");
        }
        finally
        {
            if (!child.HasExited)
            {
                child.Kill();
                child.WaitForExit();
            }
        }
    }
    string target = Path.Combine(testDirectory, "installed.exe");
    string backup = target + ".update-backup";
    File.WriteAllText(target, "old");
    File.WriteAllText(payload, "new");
    UpdateInstaller.ReplaceExecutable(payload, target, backup);
    Check(File.ReadAllText(target) == "new" && File.ReadAllText(backup) == "old",
        "Atomic replacement keeps previous executable for rollback");
    Check(!File.Exists(target + ".update-new"), "Replacement removes temporary adjacent file");
    Reject<IOException>(() => UpdateInstaller.ReplaceExecutable(payload, target, backup),
        "Do not overwrite an unresolved backup");
    File.Move(backup, target, overwrite: true);
    using (var locked = new FileStream(target, FileMode.Open, FileAccess.Read, FileShare.Read))
        Reject<IOException>(() => UpdateInstaller.ReplaceExecutable(payload, target, backup),
            "Locked installation fails instead of corrupting existing executable");
    Check(File.ReadAllText(target) == "old" && !File.Exists(target + ".update-new"),
        "Failed replacement leaves original executable and cleans adjacent file");
    string previousBackup = backup + "." + Guid.NewGuid().ToString("N");
    string currentBackup = backup + "." + Path.GetFileName(testDirectory);
    File.WriteAllText(backup, "legacy backup");
    File.WriteAllText(previousBackup, "previous backup");
    Reject<System.ComponentModel.Win32Exception>(() => UpdateInstaller.Apply(int.MaxValue, target, testDirectory),
        "Restarting an invalid executable fails explicitly");
    Check(File.ReadAllText(target) == "old" && !File.Exists(currentBackup),
        "Failed process restart rolls back this update's executable");
    Check(File.ReadAllText(backup) == "legacy backup" && File.ReadAllText(previousBackup) == "previous backup",
        "Rollback preserves legacy and earlier update backups");
    string crashTarget = Path.Combine(AppContext.BaseDirectory, "crash-test-" + Guid.NewGuid().ToString("N") + ".exe");
    try
    {
        File.WriteAllText(crashTarget, "old");
        File.Copy(fixture, payload, overwrite: true);
        File.WriteAllText(Path.Combine(testDirectory, "crash-before-ready"), "");
        Reject<InvalidOperationException>(() => UpdateInstaller.Apply(int.MaxValue, crashTarget, testDirectory),
            "Immediate post-launch crash is treated as failed initialization");
        Check(File.ReadAllText(crashTarget) == "old",
            "Restore original executable after an updated process crashes before readiness");
    }
    finally { File.Delete(crashTarget); }
}
finally { Directory.Delete(testDirectory, recursive: true); }
UiTests:
Exception? layoutError = null;
var layoutThread = new Thread(() =>
{
    string placementDirectory = Path.Combine(Path.GetTempPath(), "OdysseyPlacementUi-" + Guid.NewGuid());
    string placementPath = Path.Combine(placementDirectory, "position.json");
    try
    {
        Application.SetUnhandledExceptionMode(UnhandledExceptionMode.CatchException);
        Application.ThreadException += (_, e) =>
        {
            Console.Error.WriteLine(e.Exception);
            Environment.Exit(1);
        };
        Application.SetHighDpiMode(args.Contains("--dpi-unaware")
            ? HighDpiMode.DpiUnaware : HighDpiMode.PerMonitorV2);
        var updateClock = new ManualTimeProvider(new DateTimeOffset(2030, 1, 1, 0, 0, 0, TimeSpan.Zero));
        var schedule = new UpdateCheckSchedule(updateClock);
        Check(schedule.IsDue, "Startup update check is initially due");
        schedule.CheckStarted();
        updateClock.Advance(TimeSpan.FromHours(24) - TimeSpan.FromTicks(1));
        Check(!schedule.IsDue, "Daily check does not run before exactly 24 hours");
        updateClock.Advance(TimeSpan.FromTicks(1));
        Check(schedule.IsDue, "Daily check becomes due at the 24-hour boundary");
        schedule.CheckStarted();
        updateClock.Advance(TimeSpan.FromDays(4));
        Check(schedule.IsDue, "A check missed during sleep is due on resume");
        schedule.CheckStarted();
        Check(!schedule.IsDue, "Resumed checks start a fresh interval instead of catching up in a burst");
        string runtime = RuntimeInformation.ProcessArchitecture == Architecture.Arm64 ? "win-arm64" : "win-x64";
        Action<CancellationToken>? duringRequest = null;
        bool failUpdate = false;
        using var updateHandler = new CallbackReleaseHandler((request, token) =>
        {
            Check(request.RequestUri!.AbsolutePath.EndsWith("/releases/latest"),
                "Daily checks fetch metadata only, never download an update");
            duringRequest?.Invoke(token);
            return new HttpResponseMessage(failUpdate ? System.Net.HttpStatusCode.BadGateway : System.Net.HttpStatusCode.OK)
            {
                Content = new StringContent(ReleaseJson("v99.0.0", runtime: runtime))
            };
        });
        using (var daily = new MainForm(startInTray: true, clock: updateClock,
            updaterFactory: () => new ReleaseUpdater(new HttpClient(updateHandler, disposeHandler: false)),
            windowPositionPath: placementPath))
        {
            var fields = System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic;
            var state = typeof(MainForm).GetMethod("SetStatus", fields)!;
            var message = (Label)typeof(MainForm).GetField("status", fields)!.GetValue(daily)!;
            var updateItem = (ToolStripMenuItem)typeof(MainForm).GetField("settingsUpdate", fields)!.GetValue(daily)!;
            var refreshButton = (Button)typeof(MainForm).GetField("refresh", fields)!.GetValue(daily)!;
            daily.CheckForUpdatesAsync(manual: false).GetAwaiter().GetResult();
            Check(updateHandler.Requests == 1 && !daily.Visible && !daily.IsHandleCreated,
                "Startup checking remains supported in tray mode");
            state.Invoke(daily, ["Monitor operation status"]);
            updateClock.Advance(TimeSpan.FromHours(24) - TimeSpan.FromTicks(1));
            daily.CheckForUpdatesIfDueAsync().GetAwaiter().GetResult();
            Check(updateHandler.Requests == 1, "Timer polling does not request metadata before the deadline");
            updateClock.Advance(TimeSpan.FromTicks(1));
            typeof(MainForm).GetField("busy", fields)!.SetValue(daily, true);
            daily.CheckForUpdatesIfDueAsync().GetAwaiter().GetResult();
            Check(updateHandler.Requests == 1, "Due checks defer while a monitor operation is busy");
            typeof(MainForm).GetField("busy", fields)!.SetValue(daily, false);
            typeof(MainForm).GetField("confirming", fields)!.SetValue(daily, true);
            daily.CheckForUpdatesIfDueAsync().GetAwaiter().GetResult();
            Check(updateHandler.Requests == 1, "Due checks defer while an input confirmation is active");
            typeof(MainForm).GetField("confirming", fields)!.SetValue(daily, false);
            duringRequest = _ =>
            {
                Check(!updateItem.Enabled && refreshButton.Enabled &&
                    !(bool)typeof(MainForm).GetField("busy", fields)!.GetValue(daily)!,
                    "Background requests disable overlapping update checks but not monitor controls");
                bool operationRan = false;
                var operation = (Task)typeof(MainForm).GetMethod("RunAsync", fields)!.Invoke(daily,
                    [(Func<Task>)(() => { operationRan = true; return Task.CompletedTask; }), false])!;
                operation.GetAwaiter().GetResult();
                Check(operationRan, "Monitor operations can run during a daily metadata request");
                daily.CheckForUpdatesAsync(manual: true).GetAwaiter().GetResult();
                updateClock.Advance(TimeSpan.FromHours(24));
                daily.CheckForUpdatesIfDueAsync().GetAwaiter().GetResult();
                updateClock.Advance(-TimeSpan.FromHours(24));
            };
            daily.CheckForUpdatesIfDueAsync().GetAwaiter().GetResult();
            Check(updateHandler.Requests == 2 && updateItem.Enabled,
                "Deferred daily checks run when idle and overlapping checks are suppressed");
            Check(!daily.Visible && !daily.IsHandleCreated && message.Text == "Monitor operation status",
                "Daily update offers preserve tray-only operation and monitor status");
            duringRequest = null;
            updateClock.Advance(TimeSpan.FromDays(3));
            failUpdate = true;
            daily.CheckForUpdatesIfDueAsync().GetAwaiter().GetResult();
            var diagnosticLog = (TextBox)typeof(MainForm).GetField("log", fields)!.GetValue(daily)!;
            var updateError = (Label)typeof(MainForm).GetField("errorStatus", fields)!.GetValue(daily)!;
            Check(updateHandler.Requests == 3 && diagnosticLog.Text.Contains("Automatic update check failed") &&
                updateItem.Enabled && message.Text == "Monitor operation status" &&
                updateError.Text.Contains("internet connection") && !updateError.Text.Contains("502"),
                "Network failures are reported without blocking controls or overwriting monitor status");
            daily.CheckForUpdatesIfDueAsync().GetAwaiter().GetResult();
            Check(updateHandler.Requests == 3, "Failed checks do not cause a request burst on every timer tick");
            updateClock.Advance(TimeSpan.FromHours(24));
            failUpdate = false;
            duringRequest = token => { daily.Dispose(); token.ThrowIfCancellationRequested(); };
            daily.CheckForUpdatesIfDueAsync().GetAwaiter().GetResult();
            daily.CheckForUpdatesIfDueAsync().GetAwaiter().GetResult();
            Check(daily.IsDisposed && updateHandler.Requests == 4,
                "Shutdown cancels background requests and prevents further checks without accessing disposed UI");
        }
        if (args.Contains("--daily-updates-only"))
            return;
        using (var firstTrayLaunch = new MainForm(startInTray: true,
            windowPositionPath: Path.Combine(placementDirectory, "first-tray.json")))
        {
            var flags = System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic;
            firstTrayLaunch.Show();
            var notify = (NotifyIcon)typeof(MainForm).GetField("tray", flags)!.GetValue(firstTrayLaunch)!;
            Check(!firstTrayLaunch.Visible && notify.Visible &&
                !(bool)typeof(MainForm).GetField("placementLoaded", flags)!.GetValue(firstTrayLaunch)!,
                "A fresh Windows startup launch stays tray-only without loading/showing the main form");
            typeof(MainForm).GetMethod("ReportFailure", flags)!.Invoke(firstTrayLaunch,
                [new IOException("Simulated first-run settings failure"), true]);
            var log = (TextBox)typeof(MainForm).GetField("log", flags)!.GetValue(firstTrayLaunch)!;
            Check(!firstTrayLaunch.Visible && log.Text.Contains("Simulated first-run settings failure"),
                "First-run tray failures are logged without opening a modal dialog or main form");
            var errorMessage = (Label)typeof(MainForm).GetField("errorStatus", flags)!.GetValue(firstTrayLaunch)!;
            Check(errorMessage.Text.Contains("Refresh") && !errorMessage.Text.Contains("Simulated"),
                "Friendly error guidance is retained separately from raw diagnostic details");
            typeof(MainForm).GetMethod("SetSelectionStatus", flags)!.Invoke(firstTrayLaunch, null);
            Check(errorMessage.Text.Contains("Refresh"),
                "Refreshing monitor status cannot erase an error raised while the window was hidden");
        }
        var setupProfile = MonitorProfiles.FromCapabilities("(vcp(60(0F 10 11 12 99)))");
        setupProfile.Source = InputConfigurationSource.UserConfigured;
        setupProfile.Inputs[2].Name = "HDMI 1";
        var setupOptions = new[]
        {
            new MonitorSetupOption("Work monitor", "monitor-a", new(setupProfile, true, null)),
            new MonitorSetupOption("New monitor", "monitor-b",
                new(new MonitorProfile(), false, new InvalidOperationException("Technical discovery failure"))),
            new MonitorSetupOption("Unidentified monitor", null, new(setupProfile, false, null)),
            new MonitorSetupOption("Unidentified new monitor", "monitor-c",
                new(MonitorProfiles.FromCapabilities("(vcp(60(05 06)))"), false, null), Identified: false)
        };
        using (var setup = new MonitorSetupDialog(setupOptions, SystemFonts.MessageBoxFont!, null))
        {
            Check(setup.MonitorChoice.Items.Count == 4 && setup.SelectedMonitorIndex == -1 &&
                !setup.SaveDefault.Enabled && !setup.ConfigureInputs.Enabled,
                "Default setup lists every monitor without silently choosing a default");
            setup.MonitorChoice.SelectedIndex = 0;
            Check(setup.SaveDefault.Enabled && setup.InputSummary.Text.Contains("Saved user-configured inputs") &&
                setup.InputSummary.Text.Contains("HDMI 1"),
                "Default setup shows remembered inputs and enables explicit default selection");
            setup.MonitorChoice.SelectedIndex = 1;
            Check(setup.SaveDefault.Enabled && setup.ConfigureInputs.Enabled &&
                setup.InputSummary.Text.Contains("documentation") &&
                !setup.InputSummary.Text.Contains("Technical discovery failure"),
                "Failed discovery offers friendly manual setup without blocking a default choice");
            setup.MonitorChoice.SelectedIndex = 2;
            Check(!setup.SaveDefault.Enabled && setup.ConfigureInputs.Enabled &&
                setup.InputSummary.Text.Contains("couldn't uniquely identify"),
                "Ambiguous monitor identity permits input editing but prevents saving a false default");
            setup.MonitorChoice.SelectedIndex = 3;
            Check(setup.InputSummary.Text.Contains("couldn't identify") && setup.InputSummary.Text.Contains("advertised") &&
                setup.ConfigureInputs.Text == "Review inputs..." && !setup.InputSummary.Text.Contains("Composite"),
                "Onboarding explains an unknown model and unverified advertised values instead of offering assumed working ports");
            setup.Font = new System.Drawing.Font(setup.Font.FontFamily, 18);
            setup.Show();
            for (int pass = 0; pass < 5; pass++)
                setup.PerformLayout();
            Check(setup.InputSummary.MaximumSize.Width > 0 &&
                setup.Width <= Screen.FromControl(setup).WorkingArea.Width &&
                setup.ClientSize.Width >= Math.Min(500 * setup.DeviceDpi / 96d,
                    Screen.FromControl(setup).WorkingArea.Width - 80) &&
                setup.MonitorChoice.Width > setup.ClientSize.Width / 2 &&
                setup.SaveDefault.RectangleToScreen(setup.SaveDefault.ClientRectangle).Bottom <=
                    Screen.FromControl(setup).WorkingArea.Bottom &&
                setup.ConfigureInputs.Width >= setup.ConfigureInputs.GetPreferredSize(System.Drawing.Size.Empty).Width,
                "Default setup retains a normal rectangular width and reachable controls through repeated initial layout at large fonts");
            setup.Close();
        }
        string setupDirectory = Path.Combine(placementDirectory, "remembered-setup");
        using (var rememberedForm = new MainForm(startInTray: true, settingsDirectory: setupDirectory))
        {
            var flags = System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic;
            var rememberedInventory = new MonitorInventory();
            var returning = new NativeMonitor(0, "Returning", "Returning", "monitor-a");
            rememberedInventory.Monitors.Add(returning);
            typeof(MainForm).GetField("inventory", flags)!.SetValue(rememberedForm, rememberedInventory);
            typeof(MainForm).GetField("profiles", flags)!.SetValue(rememberedForm,
                new Dictionary<string, MonitorProfile>(StringComparer.OrdinalIgnoreCase) { ["monitor-a"] = setupProfile });
            var rememberedPreferences = new Preferences { MonitorSetupCompleted = true, SuppressSwitchConfirmation = true };
            typeof(MainForm).GetField("preferences", flags)!.SetValue(rememberedForm, rememberedPreferences);
            typeof(MainForm).GetField("busy", flags)!.SetValue(rememberedForm, true);
            typeof(MainForm).GetField("stale", flags)!.SetValue(rememberedForm, false);
            var list = (ComboBox)typeof(MainForm).GetField("monitors", flags)!.GetValue(rememberedForm)!;
            list.Items.Add(returning);
            list.SelectedIndex = 0;
            typeof(MainForm).GetField("busy", flags)!.SetValue(rememberedForm, false);
            typeof(MainForm).GetMethod("PrepareMonitorProfile", flags)!.Invoke(rememberedForm, [false]);
            Check(((Button[])typeof(MainForm).GetField("switches", flags)!.GetValue(rememberedForm)!).Length == 5 &&
                !rememberedForm.Visible,
                "Reconnected monitor loads its saved UI without discovery or setup prompts");
            rememberedForm.CompleteMonitorSetup(DialogResult.Cancel, -1);
            var skipped = JsonSerializer.Deserialize<Preferences>(
                File.ReadAllText(Path.Combine(setupDirectory, "preferences.json")))!;
            Check(skipped.MonitorSetupCompleted && skipped.DefaultMonitorId is null,
                "Skipping first setup persists completion without silently choosing a default");
            rememberedForm.CompleteMonitorSetup(DialogResult.OK, 0);
            var persisted = JsonSerializer.Deserialize<Preferences>(
                File.ReadAllText(Path.Combine(setupDirectory, "preferences.json")))!;
            Check(persisted.DefaultMonitorId == "monitor-a" && persisted.MonitorSetupCompleted &&
                persisted.SuppressSwitchConfirmation,
                "Saving a default preserves setup completion and confirmation preferences");
            typeof(MainForm).GetMethod("ReleaseInventory", flags)!.Invoke(rememberedForm, [false]);
            Check(((Preferences)typeof(MainForm).GetField("preferences", flags)!.GetValue(rememberedForm)!)
                .DefaultMonitorId == "monitor-a" &&
                ((Dictionary<string, MonitorProfile>)typeof(MainForm).GetField("profiles", flags)!
                    .GetValue(rememberedForm)!).ContainsKey("monitor-a"),
                "Disconnecting a monitor retains both its default preference and saved profile");
            var log = (TextBox)typeof(MainForm).GetField("log", flags)!.GetValue(rememberedForm)!;
            rememberedForm.ReportError(new InvalidOperationException("Invalid input row"), ErrorContext.Settings,
                "Test validation", showDialog: false);
            Check(log.Text.Contains("Invalid input row") && !rememberedForm.Visible,
                "Friendly validation errors preserve technical diagnostics without opening a hidden window");
        }
        string directSetupDirectory = Path.Combine(placementDirectory, "direct-setup");
        using (var direct = new MainForm(startInTray: true, settingsDirectory: directSetupDirectory,
            showModelRecommendation: (_, _) => Task.FromResult<bool?>(true)))
        {
            var flags = System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic;
            typeof(MainForm).GetField("initializationQueued", flags)!.SetValue(direct, true);
            var directInventory = new MonitorInventory();
            var detected = new NativeMonitor(0, "New display", "New display", @"\\?\DISPLAY#DEL2000#new");
            directInventory.Monitors.Add(detected);
            typeof(MainForm).GetField("inventory", flags)!.SetValue(direct, directInventory);
            typeof(MainForm).GetField("modelDatabase", flags)!.SetValue(direct, FixtureDatabase());
            typeof(MainForm).GetField("defaultSetupPending", flags)!.SetValue(direct, true);
            typeof(MainForm).GetField("stale", flags)!.SetValue(direct, false);
            var list = (ComboBox)typeof(MainForm).GetField("monitors", flags)!.GetValue(direct)!;
            list.Items.Add(detected);
            typeof(MainForm).GetMethod("PresentMonitorSetup", flags)!.Invoke(direct, null);
            var settings = (Form)typeof(MainForm).GetField("advanced", flags)!.GetValue(direct)!;
            Check(!settings.Visible && !direct.Visible, "New-monitor setup never opens windows during tray-only startup");
            typeof(MainForm).GetMethod("ShowMainWindow", flags)!.Invoke(direct, null);
            var tabs = settings.Controls.OfType<TabControl>().Single();
            var initialSections = tabs.TabPages[1].Controls.OfType<TabControl>().Single();
            Check(settings.Visible && tabs.SelectedIndex == 1 &&
                initialSections.SelectedTab == (TabPage)typeof(MainForm).GetField("modelProfilesTab", flags)!.GetValue(direct)! &&
                ((Label)typeof(MainForm).GetField("modelProfileStatus", flags)!.GetValue(direct)!).Text.Contains("Recommended default:") &&
                list.SelectedItem == detected &&
                settings.Controls.OfType<ComboBox>().Single().SelectedItem == detected,
                "First-time onboarding presents the matched database recommendation without querying inputs");
            settings.Hide();
            typeof(MainForm).GetMethod("PresentMonitorSetup", flags)!.Invoke(direct, null);
            Check(!settings.Visible,
                "An unfinished setup is not repeatedly reopened on every refresh within the same session");
            var advancedSections = tabs.TabPages[1].Controls.OfType<TabControl>().Single();
            TabPage FindSection(string text) => advancedSections.TabPages.Cast<TabPage>().Single(tab => tab.Text == text);
            var manual = FindSection("Manual inputs");
            var diagnostic = FindSection("Diagnostics");
            Check(advancedSections.TabPages.Cast<TabPage>().All(tab => tab.Text != "Development") &&
                manual.Controls.OfType<TableLayoutPanel>().Single()
                    .Controls.OfType<TableLayoutPanel>().SelectMany(panel => panel.Controls.OfType<Button>())
                    .All(button => button.Text != "Use working Odyssey values"),
                "Development is removed while Manual inputs remain available");
            advancedSections.SelectedTab = manual;
            typeof(MainForm).GetMethod("ShowSettings", flags)!.Invoke(direct, [diagnostic]);
            Check(tabs.SelectedIndex == 1 && advancedSections.SelectedTab == diagnostic,
                "Error details can open Diagnostics after visiting Manual inputs");
            typeof(MainForm).GetMethod("ShowSettings", flags)!.Invoke(direct, [manual]);
            Check(settings.Visible && advancedSections.SelectedTab == manual,
                "Reopening an already-visible Settings window changes sections without a duplicate-show exception");
        }
        var catalogFlags = System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic;
        string catalogDirectory = Path.Combine(placementDirectory, "model-profiles");
        string modelIdentity = @"\\?\DISPLAY#DEL2000#test-path";
        int unexpectedQueries = 0;
        using (var catalogForm = new MainForm(startInTray: true, settingsDirectory: catalogDirectory,
            queryInputs: (_, _, _) => { unexpectedQueries++; throw new InvalidOperationException("Unexpected inquiry."); }))
        {
            object Field(string name) => typeof(MainForm).GetField(name, catalogFlags)!.GetValue(catalogForm)!;
            void Set(string name, object? value) => typeof(MainForm).GetField(name, catalogFlags)!.SetValue(catalogForm, value);
            var detectedInventory = new MonitorInventory();
            var supported = new NativeMonitor(0, "Test monitor", "Test monitor", modelIdentity);
            const string unmatchedId = @"\\?\DISPLAY#DELAAAA#unmatched";
            var unmatched = new NativeMonitor(0, "Unmatched", "Unmatched", unmatchedId);
            var g93sd = new NativeMonitor(0, "G93SD", "G93SD", @"\\?\DISPLAY#SAM773D#g93sd");
            detectedInventory.Monitors.AddRange([supported, unmatched, g93sd]);
            Set("inventory", detectedInventory);
            Set("modelDatabase", FixtureDatabase());
            Set("modelChoices", new Dictionary<string, MonitorProfile?>(StringComparer.OrdinalIgnoreCase)
            {
                ["DEL2000"] = FixtureDatabase().Match(modelIdentity)[0].Profile
            });
            Set("databaseAttempted", true);
            Set("initializationQueued", true);
            Set("stale", false);
            var selector = (ComboBox)Field("monitors");
            ((MonitorCommunicationLog)Field("communicationLog")).Enabled = true;
            selector.Items.AddRange([supported, unmatched, g93sd]);
            selector.SelectedIndex = 0;
            string path = Path.Combine(catalogDirectory, "monitor-profiles.json");
            Check(((MonitorProfile)Field("activeProfile")).DatabaseProfileId == "DEL2000" &&
                ((Button[])Field("switches")).All(button => button.Enabled) &&
                ((ToolStripMenuItem[])Field("trayInputs")).All(item => item.Enabled) &&
                !File.Exists(path),
                "The default database mapping enables main and tray switching without saving a synthetic user profile");
            var modelTab = (TabPage)Field("modelProfilesTab");
            typeof(MainForm).GetMethod("ShowSettings", catalogFlags)!.Invoke(catalogForm, [modelTab]);
            var choices = (ComboBox)Field("modelProfileChoice");
            var apply = (Button)Field("applyModelProfile");
            Check(choices.Items.Count == 2 && !apply.Enabled && ((Button)Field("browseModels")).Enabled,
                "The exact profile is active and both alternatives and the full model browser are available");
            choices.SelectedIndex = 1;
            Check(((MonitorProfile)Field("activeProfile")).DatabaseProfileId == "DEL2000",
                "Browsing database profiles doesn't change the active mapping");
            apply.PerformClick();
            var saved = MonitorProfiles.Load(path);
            Check(saved[modelIdentity].DatabaseProfileId == "DEL1001" &&
                ((MonitorProfile)Field("activeProfile")).DatabaseProfileId == "DEL1001",
                "Explicitly choosing an alternative changes the active mapping and persists it");
            var settingsSelector = ((Form)Field("advanced")).Controls.OfType<ComboBox>().Single();
            settingsSelector.SelectedIndex = 1;
            Check(((Button[])Field("switches")).Length == 0 && choices.Items.Count == 0 &&
                ((Label)Field("modelProfileStatus")).Text.Contains("No input mapping") &&
                ((Button)Field("browseModels")).Enabled,
                "A monitor missing from the catalog has no guessed switches and offers the model browser");
            string customPath = Path.Combine(catalogDirectory, MonitorModelLibrary.FileName);
            var customMapping = new MonitorProfile
            {
                Source = InputConfigurationSource.UserConfigured,
                Inputs = [new() { Id = "my-hdmi", Name = "My HDMI", Value = "17" }]
            };
            File.WriteAllText(customPath, JsonSerializer.Serialize(new[]
            {
                new MonitorModelEntry("Dell", "Z Custom Display", customMapping),
                new MonitorModelEntry("Zenith", "Custom Panel", customMapping)
            }));
            var catalogEntries = MonitorModelLibrary.Browse(FixtureDatabase(), MonitorModelLibrary.Load(customPath));
            Check(catalogEntries.Select(item => item.Manufacturer).Distinct().Take(2).SequenceEqual(["Dell", "Zenith"]) &&
                catalogEntries.Where(item => item.Manufacturer == "Dell").First().Custom &&
                catalogEntries.Any(item => item.Manufacturer == "Samsung" && item.Model.Contains("G93SD")) &&
                !catalogEntries.Any(item => item.Model.Contains("DEL2002")),
                "The browser lists custom manufacturers and models first, includes the built-in profile, and skips unusable mappings");
            Check(MonitorModelLibrary.Browse(null, MonitorModelLibrary.Load(customPath)).Count(item => item.Custom) == 2,
                "Custom models remain available without the downloaded database");
            typeof(MainForm).GetMethod("ApplyModelMapping", catalogFlags)!.Invoke(catalogForm,
                [unmatched, catalogEntries.First(item => !item.Custom && item.Manufacturer == "Dell").Profile, false]);
            Check(MonitorProfiles.Load(path)[unmatchedId].Source == InputConfigurationSource.ModelDatabase &&
                ((Button[])Field("switches")).Any(button => button.Enabled),
                "An explicitly selected catalog model is saved for the unrecognized display without testing or switching");
            ((Button)Field("configureManually")).PerformClick();
            Check(((TabControl)Field("advancedTabs")).SelectedTab == (TabPage)Field("manualInputsTab"),
                "Unrecognized monitors can open the manual editor directly from model profiles");
            var grid = (DataGridView)Field("profileGrid");
            grid.Rows.Clear();
            grid.Rows.Add("My HDMI", "17", true);
            ((CheckBox)Field("reviewInputs")).Checked = true;
            catalogForm.SaveMonitorProfile();
            saved = MonitorProfiles.Load(path);
            Check(saved[unmatchedId].Configured && saved[unmatchedId].Inputs.Single().Name == "My HDMI",
                "An unrecognized monitor's manual mapping is saved under its Windows identity");
            Set("modelDatabase", null);
            Set("databaseStatus", "ddccontrol-db is unavailable.");
            Set("profiles", saved);
            settingsSelector.SelectedIndex = 0;
            Check(((MonitorProfile)Field("activeProfile")).DatabaseProfileId == "DEL1001" &&
                ((Label)Field("modelProfileStatus")).Text.Contains("unavailable"),
                "A saved alternative remains active if the database is unavailable");
            selector.SelectedIndex = 2;
            var builtIn = (MonitorProfile)Field("activeProfile");
            Check(builtIn.Source == InputConfigurationSource.BuiltInModel &&
                builtIn.Inputs.Select(input => input.Value).SequenceEqual(["0x0F", "0x05", "0x06"]) &&
                choices.Items.Count == 1 && ((Button[])Field("switches")).All(button => button.Enabled) &&
                ((ToolStripMenuItem[])Field("trayInputs")).All(item => item.Enabled),
                "The G93SD receives an exact built-in mapping in both switching surfaces, even offline");
            Set("modelDatabase", FixtureDatabase());
            saved[g93sd.StableId!] = customMapping;
            Set("profiles", saved);
            selector.SelectedIndex = 0;
            selector.SelectedIndex = 2;
            Check(((MonitorProfile)Field("activeProfile")).Source == InputConfigurationSource.BuiltInModel &&
                ((Button)Field("browseModels")).Enabled && saved[g93sd.StableId!].Inputs.Single().Name == "My HDMI",
                "Reselecting a G93SD uses its defaults without deleting saved edits and still permits browsing");
            selector.SelectedIndex = 1;
            Check(((MonitorProfile)Field("activeProfile")).Inputs.Single().Name == "My HDMI",
                "Returning to the unrecognized monitor reuses its local mapping");
            saved[modelIdentity] = setupProfile;
            selector.SelectedIndex = 0;
            Check(ReferenceEquals(Field("activeProfile"), setupProfile),
                "A manually saved profile wins over the default database match");
            Check(unexpectedQueries == 0 && !File.Exists(((MonitorCommunicationLog)Field("communicationLog")).FilePath),
                "Monitor and profile selection issue no DDC/CI reads or writes even with communication logging enabled");
            string preferencesPath = Path.Combine(catalogDirectory, "preferences.json");
            File.WriteAllText(preferencesPath, """{"SuppressSwitchConfirmation":true}""");
            string choicesPath = Path.Combine(catalogDirectory, MonitorModelLibrary.ChoicesFileName);
            File.WriteAllText(choicesPath, JsonSerializer.Serialize(new Dictionary<string, MonitorProfile?>
            {
                ["DEL2000"] = FixtureDatabase().Match(modelIdentity)[0].Profile,
                ["DELAAAA"] = null
            }));
            var rememberedChoices = MonitorModelLibrary.LoadChoices(choicesPath);
            Check(rememberedChoices["DEL2000"]?.CanSwitch == true && rememberedChoices.ContainsKey("DELAAAA") &&
                rememberedChoices["DELAAAA"] is null,
                "Accepted and declined display-type decisions round-trip independently of instance settings");
            File.WriteAllText(choicesPath, """{"not-a-type":null}""");
            Reject<InvalidOperationException>(() => MonitorModelLibrary.LoadChoices(choicesPath),
                "Invalid type keys cannot suppress recommendation prompts");
            File.WriteAllText(choicesPath, """{"DEL2000":{"Source":"Advertised","Inputs":[]}}""");
            Reject<InvalidOperationException>(() => MonitorModelLibrary.LoadChoices(choicesPath),
                "Unreviewed profiles cannot become remembered consent");
            File.WriteAllText(choicesPath, JsonSerializer.Serialize(rememberedChoices));
            File.WriteAllText(Path.Combine(catalogDirectory, "ddccontrol-db-20261026.tar.gz"), "not user settings");
            string backup = Path.Combine(placementDirectory, "settings-backup.zip");
            SettingsBackup.Export(catalogDirectory, backup);
            Reject<InvalidOperationException>(() => SettingsBackup.Export(
                Path.Combine(placementDirectory, "missing-settings"), backup),
                "An empty export fails without replacing a valid backup");
            using var exported = ZipFile.OpenRead(backup);
            Check(exported.Entries.Select(item => item.FullName).Order()
                .SequenceEqual(new[] { MonitorModelLibrary.FileName, MonitorModelLibrary.ChoicesFileName,
                    "monitor-profiles.json", "preferences.json" }.Order()) &&
                exported.Entries.All(item =>
                {
                    using var reader = new StreamReader(item.Open());
                    return reader.ReadToEnd() == File.ReadAllText(Path.Combine(catalogDirectory, item.FullName));
                }), "Backup copies saved settings exactly without including the downloaded database or test data");
        }
        int modelPrompts = 0;
        string recommendationDirectory = Path.Combine(placementDirectory, "first-model-type");
        using (var recommendations = new MainForm(startInTray: true, settingsDirectory: recommendationDirectory,
            queryInputs: (_, _, _) => throw new InvalidOperationException("Recommendations must not query inputs."),
            showModelRecommendation: (_, recommendation) =>
            {
                modelPrompts++;
                return Task.FromResult<bool?>(recommendation.TypeKey == "DEL2000");
            }))
        {
            object Field(string name) => typeof(MainForm).GetField(name, catalogFlags)!.GetValue(recommendations)!;
            void Set(string name, object value) => typeof(MainForm).GetField(name, catalogFlags)!.SetValue(recommendations, value);
            var detected = new MonitorInventory();
            detected.Monitors.AddRange([
                new NativeMonitor(0, "Matched", "Dell Example", @"\\?\DISPLAY#DEL2000#first"),
                new NativeMonitor(0, "Named", "Dell Example", @"\\?\DISPLAY#DELAAAA#named"),
                new NativeMonitor(0, "Same type", "Dell Example", @"\\?\DISPLAY#DEL2000#second"),
                new NativeMonitor(0, "Known Samsung", "Odyssey G93SD", @"\\?\DISPLAY#SAM773D#samsung")
            ]);
            Set("inventory", detected);
            Set("modelDatabase", FixtureDatabase());
            Set("initializationQueued", true);
            Set("stale", false);
            var selector = (ComboBox)Field("monitors");
            selector.Items.AddRange(detected.Monitors.Cast<object>().ToArray());
            selector.SelectedIndex = 2;
            Check(((Button[])Field("switches")).Length == 0,
                "A new display type has no enabled database mapping before consent");
            ((Task)typeof(MainForm).GetMethod("PresentModelRecommendationsAsync", catalogFlags)!.Invoke(recommendations, null)!)
                .GetAwaiter().GetResult();
            Check(modelPrompts == 0, "First-type recommendations remain deferred during tray-only startup");
            typeof(MainForm).GetMethod("ShowMainWindow", catalogFlags)!.Invoke(recommendations, null);
            Check(modelPrompts == 2 && selector.SelectedIndex == 2 &&
                ((MonitorProfile)Field("activeProfile")).DatabaseProfileId == "DEL2000",
                "Opening the app prompts once per new type and applies consent to the selected instance without changing selection");
            selector.SelectedIndex = 1;
            Check(((Button[])Field("switches")).Length == 0, "Declining a recommendation leaves custom or manual selection available");
            selector.SelectedIndex = 2;
            Check(((MonitorProfile)Field("activeProfile")).DatabaseProfileId == "DEL2000",
                "A second instance of the accepted type reuses its chosen mapping");
            selector.SelectedIndex = 3;
            Check(((MonitorProfile)Field("activeProfile")).Source == InputConfigurationSource.BuiltInModel,
                "The already registered Samsung manual model remains intact");
            ((Task)typeof(MainForm).GetMethod("PresentModelRecommendationsAsync", catalogFlags)!.Invoke(recommendations, null)!)
                .GetAwaiter().GetResult();
            var choices = MonitorModelLibrary.LoadChoices(Path.Combine(recommendationDirectory, MonitorModelLibrary.ChoicesFileName));
            Check(modelPrompts == 2 && choices["DEL2000"]?.CanSwitch == true && choices["DELAAAA"] is null,
                "Both consent and refusal are persisted, so reconnecting does not repeat the first-type prompt");
        }
        using (var returningType = new MainForm(startInTray: true, settingsDirectory: recommendationDirectory,
            showModelRecommendation: (_, _) => throw new InvalidOperationException("An accepted type must not prompt again.")))
        {
            void Set(string name, object value) => typeof(MainForm).GetField(name, catalogFlags)!.SetValue(returningType, value);
            var detected = new MonitorInventory();
            detected.Monitors.Add(new NativeMonitor(0, "Returning type", "Dell Example", @"\\?\DISPLAY#DEL2000#third"));
            Set("inventory", detected);
            Set("initializationQueued", true);
            Set("stale", false);
            Set("modelChoices", MonitorModelLibrary.LoadChoices(Path.Combine(recommendationDirectory, MonitorModelLibrary.ChoicesFileName)));
            var selector = (ComboBox)typeof(MainForm).GetField("monitors", catalogFlags)!.GetValue(returningType)!;
            selector.Items.Add(detected.Monitors[0]);
            selector.SelectedIndex = 0;
            typeof(MainForm).GetMethod("ShowMainWindow", catalogFlags)!.Invoke(returningType, null);
            Check(((MonitorProfile)typeof(MainForm).GetField("activeProfile", catalogFlags)!.GetValue(returningType)!)
                .DatabaseProfileId == "DEL2000", "Accepted type choices survive restart and work without the downloaded database");
        }
        string failedChoiceDirectory = Path.Combine(placementDirectory, "unwritable-model-choice");
        Directory.CreateDirectory(Path.Combine(failedChoiceDirectory, MonitorModelLibrary.ChoicesFileName));
        using (var failedChoice = new MainForm(startInTray: true, settingsDirectory: failedChoiceDirectory,
            showModelRecommendation: (_, _) => Task.FromResult<bool?>(true)))
        {
            void Set(string name, object value) => typeof(MainForm).GetField(name, catalogFlags)!.SetValue(failedChoice, value);
            var detected = new MonitorInventory();
            detected.Monitors.Add(new NativeMonitor(0, "Cannot save", "Dell Example", @"\\?\DISPLAY#DEL2000#failed"));
            Set("inventory", detected);
            Set("initializationQueued", true);
            Set("stale", false);
            Set("modelDatabase", FixtureDatabase());
            var selector = (ComboBox)typeof(MainForm).GetField("monitors", catalogFlags)!.GetValue(failedChoice)!;
            selector.Items.Add(detected.Monitors[0]);
            selector.SelectedIndex = 0;
            typeof(MainForm).GetMethod("ShowMainWindow", catalogFlags)!.Invoke(failedChoice, null);
            Check(!(bool)typeof(MainForm).GetField("modelChoicesStoreAvailable", catalogFlags)!.GetValue(failedChoice)! &&
                ((Label)typeof(MainForm).GetField("errorStatus", catalogFlags)!.GetValue(failedChoice)!).Text.Length > 0 &&
                ((Button[])typeof(MainForm).GetField("switches", catalogFlags)!.GetValue(failedChoice)!).Length == 0,
                "Failed choice persistence reports an error and never enables an unsaved accepted mapping");
        }
        bool failSwitch = false;
        bool pauseSwitch = false;
        using var switchStarted = new ManualResetEventSlim();
        using var continueSwitch = new ManualResetEventSlim();
        var attemptedInputs = new List<uint>();
        using (var switching = new MainForm(startInTray: true, settingsDirectory: Path.Combine(placementDirectory, "switch-without-scan"),
            sendInput: (_, value) =>
            {
                attemptedInputs.Add(value);
                if (pauseSwitch)
                {
                    switchStarted.Set();
                    if (!continueSwitch.Wait(TimeSpan.FromSeconds(5)))
                        throw new TimeoutException("Timed out waiting to finish the fake switch.");
                }
                if (failSwitch)
                    throw new System.ComponentModel.Win32Exception(31, "Simulated disconnected display");
            }))
        {
            object Field(string name) => typeof(MainForm).GetField(name, catalogFlags)!.GetValue(switching)!;
            void Set(string name, object value) => typeof(MainForm).GetField(name, catalogFlags)!.SetValue(switching, value);
            var switchingInventory = new MonitorInventory();
            var display = new NativeMonitor(0, "Display", "Display", modelIdentity);
            switchingInventory.Monitors.Add(display);
            Set("inventory", switchingInventory);
            Set("modelDatabase", FixtureDatabase());
            Set("preferences", new Preferences
            {
                SuppressSwitchConfirmation = true,
                ConfirmedInputs = new() { [modelIdentity] = [0x1111] }
            });
            Set("modelChoices", new Dictionary<string, MonitorProfile?>(StringComparer.OrdinalIgnoreCase)
            {
                ["DEL2000"] = FixtureDatabase().Match(modelIdentity)[0].Profile
            });
            Set("stale", false);
            var selector = (ComboBox)Field("monitors");
            selector.Items.Add(display);
            selector.SelectedIndex = 0;
            void SwitchOnce()
            {
                var task = (Task)typeof(MainForm).GetMethod("SwitchAsync", catalogFlags)!.Invoke(switching, [0])!;
                var deadline = DateTime.UtcNow.AddSeconds(5);
                while (!task.IsCompleted && DateTime.UtcNow < deadline)
                {
                    Application.DoEvents();
                    Thread.Sleep(1);
                }
                Check(task.IsCompleted, "Fake input switch completes");
                task.GetAwaiter().GetResult();
            }
            SwitchOnce();
            Check(attemptedInputs.Count == 1 && !(bool)Field("refreshPending") && !(bool)Field("stale"),
                "A successful switch does not start automatic display discovery or invalidate the selection");
            failSwitch = true;
            SwitchOnce();
            Check(attemptedInputs.Count == 2 && !(bool)Field("refreshPending") && (bool)Field("stale") &&
                ((Label)Field("status")).Text.Contains("Refresh displays") && !((Button[])Field("switches"))[0].Enabled,
                "A failed switch requires an explicit refresh rather than automatically scanning or retrying");
            failSwitch = false;
            pauseSwitch = true;
            Set("stale", false);
            typeof(MainForm).GetMethod("UpdateControls", catalogFlags)!.Invoke(switching, null);
            var pendingSwitch = (Task)typeof(MainForm).GetMethod("SwitchAsync", catalogFlags)!.Invoke(switching, [0])!;
            Check(switchStarted.Wait(TimeSpan.FromSeconds(5)), "Fake switch started before the display change");
            typeof(MainForm).GetMethod("QueueRefresh", catalogFlags)!.Invoke(switching, ["Display changed during switch"]);
            ((System.Windows.Forms.Timer)Field("refreshTimer")).Stop();
            continueSwitch.Set();
            var deadline = DateTime.UtcNow.AddSeconds(5);
            while (!pendingSwitch.IsCompleted && DateTime.UtcNow < deadline)
            {
                Application.DoEvents();
                Thread.Sleep(1);
            }
            Check(pendingSwitch.IsCompleted, "Switch completes after a display change");
            pendingSwitch.GetAwaiter().GetResult();
            ((System.Windows.Forms.Timer)Field("refreshTimer")).Stop();
            Check(attemptedInputs.Count == 3 && (bool)Field("refreshPending") && (bool)Field("stale"),
                "A real display change still queues detection after the active switch completes");
        }
        int confirmationPrompts = 0, previousInputReads = 0;
        var confirmedWrites = new List<uint>();
        bool keepInput = true;
        string confirmedDirectory = Path.Combine(placementDirectory, "per-input-confirmation");
        using (var confirmedSwitch = new MainForm(startInTray: true, settingsDirectory: confirmedDirectory,
            readInput: _ => { previousInputReads++; return 15; },
            sendInput: (_, input) => confirmedWrites.Add(input),
            confirmSwitchedInput: (_, _, _, _) =>
            {
                confirmationPrompts++;
                return Task.FromResult((keepInput ? DialogResult.Yes : DialogResult.Cancel, true));
            }))
        {
            object Field(string name) => typeof(MainForm).GetField(name, catalogFlags)!.GetValue(confirmedSwitch)!;
            void Set(string name, object value) => typeof(MainForm).GetField(name, catalogFlags)!.SetValue(confirmedSwitch, value);
            var detected = new MonitorInventory();
            var display = new NativeMonitor(0, "Display", "Display", modelIdentity);
            detected.Monitors.Add(display);
            Set("inventory", detected);
            Set("initializationQueued", true);
            Set("stale", false);
            Set("preferences", new Preferences { SuppressSwitchConfirmation = true, MonitorSetupCompleted = true });
            Set("modelChoices", new Dictionary<string, MonitorProfile?> { ["DEL2000"] = FixtureDatabase().Match(modelIdentity)[0].Profile });
            var selector = (ComboBox)Field("monitors");
            selector.Items.Add(display);
            selector.SelectedIndex = 0;
            void Switch(int index)
            {
                var task = (Task)typeof(MainForm).GetMethod("SwitchAsync", catalogFlags)!.Invoke(confirmedSwitch, [index])!;
                var deadline = DateTime.UtcNow.AddSeconds(5);
                while (!task.IsCompleted && DateTime.UtcNow < deadline)
                {
                    Application.DoEvents();
                    Thread.Sleep(1);
                }
                Check(task.IsCompleted, "Post-switch confirmation completes without live monitor calls");
                task.GetAwaiter().GetResult();
            }
            Switch(0);
            var saved = JsonSerializer.Deserialize<Preferences>(File.ReadAllText(Path.Combine(confirmedDirectory, "preferences.json")))!;
            Check(confirmedSwitch.Visible && confirmationPrompts == 1 && previousInputReads == 1 &&
                confirmedWrites.SequenceEqual([0x1111u]) && saved.IsInputConfirmed(modelIdentity, 0x1111) &&
                !saved.IsInputConfirmed(modelIdentity, 18) && !saved.IsInputConfirmed("other-display", 0x1111),
                "Tray switching opens the prompt and persists opt-out only for the confirmed monitor/input");
            ((Preferences)Field("preferences")).SuppressSwitchConfirmation = false;
            Switch(0);
            Check(confirmationPrompts == 1 && previousInputReads == 1 && confirmedWrites.Count == 2,
                "Per-input opt-out skips both prompts and previous-input reads even with pre-switch warnings enabled");
            ((Preferences)Field("preferences")).SuppressSwitchConfirmation = true;
            keepInput = false;
            Switch(1);
            Check(confirmationPrompts == 2 && confirmedWrites.TakeLast(2).SequenceEqual([18u, 15u]) &&
                !((Preferences)Field("preferences")).IsInputConfirmed(modelIdentity, 18),
                "A canceled input is restored and its checked opt-out is never saved");
            typeof(MainForm).GetMethod("SaveDefault", catalogFlags)!.Invoke(confirmedSwitch, [false]);
            typeof(MainForm).GetMethod("LoadPreferences", catalogFlags)!.Invoke(confirmedSwitch, null);
            Check(((Preferences)Field("preferences")).IsInputConfirmed(modelIdentity.ToLowerInvariant(), 0x1111),
                "Per-input choices survive unrelated preference saves and reload with case-insensitive monitor identity");
            confirmedSwitch.Hide();
        }
        using (var nativeConfirmation = new MainForm(startInTray: true,
            settingsDirectory: Path.Combine(placementDirectory, "native-switch-confirmation")))
        using (var display = new NativeMonitor(0, "Test display", "Test display", "test"))
        {
            typeof(MainForm).GetField("initializationQueued", catalogFlags)!.SetValue(nativeConfirmation, true);
            typeof(MainForm).GetField("stale", catalogFlags)!.SetValue(nativeConfirmation, false);
            typeof(MainForm).GetMethod("ShowMainWindow", catalogFlags)!.Invoke(nativeConfirmation, null);
            var elapsed = Stopwatch.StartNew();
            var confirmation = (Task<(DialogResult Result, bool SuppressFuture)>)typeof(MainForm)
                .GetMethod("ConfirmSwitchedInputAsync", catalogFlags)!.Invoke(nativeConfirmation, [display, 0, 5u, 15u])!;
            Check(confirmation.GetAwaiter().GetResult().Result == DialogResult.Cancel &&
                elapsed.Elapsed >= TimeSpan.FromSeconds(9.5) && elapsed.Elapsed < TimeSpan.FromSeconds(12),
                "Native fallback expires its post-switch confirmation after 10 seconds without monitor API calls");
            using var cancel = new System.Windows.Forms.Timer { Interval = 100 };
            cancel.Tick += (_, _) =>
            {
                cancel.Stop();
                typeof(MainForm).GetMethod("CancelWebConfirmation", catalogFlags)!.Invoke(nativeConfirmation, null);
            };
            cancel.Start();
            elapsed.Restart();
            confirmation = (Task<(DialogResult Result, bool SuppressFuture)>)typeof(MainForm)
                .GetMethod("ConfirmSwitchedInputAsync", catalogFlags)!.Invoke(nativeConfirmation, [display, 0, 5u, 15u])!;
            Check(confirmation.GetAwaiter().GetResult().Result == DialogResult.Cancel && elapsed.Elapsed < TimeSpan.FromSeconds(2),
                "Native post-switch prompts close promptly on cancellation instead of keeping an unconfirmed input");
            nativeConfirmation.Hide();
        }
        int automaticQueries = 0, automaticDialogs = 0;
        string automaticDirectory = Path.Combine(placementDirectory, "automatic-input-setup");
        using (var automatic = new MainForm(startInTray: true, settingsDirectory: automaticDirectory,
            queryInputs: (monitor, current, cancellation) =>
            {
                automaticQueries++;
                return Task.FromResult(new MonitorInputInquiry(
                    MonitorProfiles.FromCapabilities("(vcp(60(05 06)))"), 15, []));
            },
            showInputTests: (dialog, owner) =>
            {
                automaticDialogs++;
                var list = dialog.Controls.OfType<TableLayoutPanel>().Single().Controls.OfType<ListBox>().Single();
                Check(list.Items.Count == 3,
                    "Guided setup includes every distinct existing and advertised input");
                if (automaticDialogs == 1)
                {
                    var fields = System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic;
                    var session = (InputTestSession)typeof(InputTestDialog).GetField("session", fields)!.GetValue(dialog)!;
                    var baseline = (MonitorProfile)typeof(InputTestDialog).GetField("baseline", fields)!.GetValue(dialog)!;
                    var persist = (Action)typeof(InputTestDialog).GetField("persist", fields)!.GetValue(dialog)!;
                    var save = (Action<MonitorProfile>)typeof(InputTestDialog).GetField("saveValidated", fields)!.GetValue(dialog)!;
                    foreach (var result in new[] { (Value: 5u, Worked: true), (Value: 6u, Worked: false) })
                    {
                        var candidate = session.Candidates.Single(candidate =>
                            InputValue.TryParse(candidate.Input.Value, out uint value) && value == result.Value);
                        candidate.Attempts.Add(new InputTestAttempt
                        {
                            Value = result.Value, Before = result.Worked ? 15u : 5u, After = 5,
                            WriteAttempted = true, WriteAccepted = true, Outcome = InputTestOutcome.Inconclusive
                        });
                        InputTesting.Confirm(candidate, result.Worked, candidate.Input.Name);
                        persist();
                        save(InputTesting.ValidatedConfiguration(session, baseline));
                    }
                }
                return DialogResult.Cancel;
            }))
        {
            var flags = System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic;
            typeof(MainForm).GetField("initializationQueued", flags)!.SetValue(automatic, true);
            typeof(MainForm).GetField("stale", flags)!.SetValue(automatic, false);
            typeof(MainForm).GetField("busy", flags)!.SetValue(automatic, true);
            var detectedInventory = new MonitorInventory();
            var otherDisplay = new NativeMonitor(0, "Other display", "Other display", "other-display");
            var newDisplay = new NativeMonitor(0, "New display", "New display", "automatic-display");
            detectedInventory.Monitors.AddRange([otherDisplay, newDisplay]);
            typeof(MainForm).GetField("inventory", flags)!.SetValue(automatic, detectedInventory);
            var rememberedProfiles = (Dictionary<string, MonitorProfile>)
                typeof(MainForm).GetField("profiles", flags)!.GetValue(automatic)!;
            rememberedProfiles["automatic-display"] = MonitorProfiles.FromCapabilities("(vcp(60(0F)))");
            var selector = (ComboBox)typeof(MainForm).GetField("monitors", flags)!.GetValue(automatic)!;
            selector.Items.AddRange([otherDisplay, newDisplay]);
            selector.SelectedIndex = 1;
            typeof(MainForm).GetField("busy", flags)!.SetValue(automatic, false);
            typeof(MainForm).GetMethod("PrepareMonitorProfile", flags)!.Invoke(automatic, [false]);
            var window = (Form)typeof(MainForm).GetField("advanced", flags)!.GetValue(automatic)!;
            var manualTab = (TabPage)typeof(MainForm).GetField("manualInputsTab", flags)!.GetValue(automatic)!;
            typeof(MainForm).GetMethod("ShowSettings", flags)!.Invoke(automatic, [manualTab]);
            var commitSelection = typeof(ComboBox).GetMethod("OnSelectionChangeCommitted", flags)!;
            commitSelection.Invoke(selector, [EventArgs.Empty]);
            Check(automaticQueries == 0 && automaticDialogs == 0 && selector.SelectedItem == newDisplay,
                "First user dropdown selection neither queries nor launches validation");
            var settingsSelector = window.Controls.OfType<ComboBox>().Single();
            commitSelection.Invoke(settingsSelector, [EventArgs.Empty]);
            Check(automaticQueries == 0 && automaticDialogs == 0,
                "Changing monitor selection in Settings also does not query");
            var buttons = manualTab
                .Controls.OfType<TableLayoutPanel>().Single().Controls.OfType<TableLayoutPanel>()
                .SelectMany(panel => panel.Controls.OfType<Button>()).ToArray();
            Check(buttons.Count(button => button.Text == "Query and validate inputs...") == 1 &&
                buttons.All(button => button.Text != "Query monitor" && button.Text != "Test inputs..."),
                "Inputs exposes one query-and-validation experience rather than separate query and test actions");
            buttons.Single(button => button.Text == "Query and validate inputs...").PerformClick();
            var savedInputs = MonitorProfiles.Load(Path.Combine(automaticDirectory, "monitor-profiles.json"))["automatic-display"];
            var recoveryFile = Directory.GetFiles(Path.Combine(automaticDirectory, "profile-recovery")).Single();
            var originalInputs = JsonSerializer.Deserialize<MonitorProfile>(File.ReadAllText(recoveryFile))!;
            Check(automaticQueries == 1 && savedInputs.Configured &&
                savedInputs.Inputs.Select(input => input.Value).SequenceEqual(["0x0005"]) &&
                originalInputs.Inputs.Select(input => input.Value).SequenceEqual(["0x000F"]),
                "Guided answers persist only confirmed inputs, remove failures, and retain the pre-session profile for recovery");
            buttons.Single(button => button.Text == "Resume input validation...").PerformClick();
            Check(automaticQueries == 1 && automaticDialogs == 2 &&
                MonitorProfiles.Load(Path.Combine(automaticDirectory, "monitor-profiles.json"))["automatic-display"]
                    .Inputs.Select(input => input.Value).SequenceEqual(["0x0005"]),
                "Resume restores remaining journal candidates without querying again or reintroducing removed failures");
            buttons.Single(button => button.Text == "Query and validate inputs...").PerformClick();
            var active = (MonitorProfile)typeof(MainForm).GetField("activeProfile", flags)!.GetValue(automatic)!;
            var staged = (DataGridView)typeof(MainForm).GetField("profileGrid", flags)!.GetValue(automatic)!;
            var inquiry = (TextBox)typeof(MainForm).GetField("inquiryResult", flags)!.GetValue(automatic)!;
            Check(automaticQueries == 2 && automaticDialogs == 3 && active.Configured &&
                active.Inputs.Select(input => input.Value).SequenceEqual(["0x0005"]) &&
                staged.Rows.Cast<DataGridViewRow>().Count(row => !row.IsNewRow) == 3 && inquiry.Visible,
                "Canceling revalidation keeps confirmed switching available and retains staged candidates and query results");
            settingsSelector.SelectedIndex = 0;
            commitSelection.Invoke(settingsSelector, [EventArgs.Empty]);
            Check(automaticQueries == 2 && automaticDialogs == 3 && selector.SelectedItem == otherDisplay,
                "Selecting another new monitor in Settings doesn't initiate a query");
            selector.SelectedIndex = 1;
            commitSelection.Invoke(selector, [EventArgs.Empty]);
            Check(automaticQueries == 2 && automaticDialogs == 3,
                "Returning to a saved monitor through the dropdown does not repeat validation");
            typeof(MainForm).GetField("profileStoreAvailable", flags)!.SetValue(automatic, false);
            typeof(MainForm).GetField("startInTray", flags)!.SetValue(automatic, true);
            buttons.Single(button => button.Text == "Query and validate inputs...").PerformClick();
            Check(automaticQueries == 2 && automaticDialogs == 3,
                "An unavailable profile store blocks validation before any test dialog or monitor calls");
        }
        int partialQueries = 0, partialDialogs = 0;
        using (var partial = new MainForm(startInTray: true,
            settingsDirectory: Path.Combine(placementDirectory, "partial-input-inquiry"),
            queryInputs: (monitor, current, cancellation) =>
            {
                partialQueries++;
                return Task.FromResult(partialQueries == 1
                    ? new MonitorInputInquiry(null, null, ["Capabilities and current input unavailable"])
                    : new MonitorInputInquiry(null, 5, ["Capabilities unavailable"]));
            },
            showInputTests: (dialog, owner) =>
            {
                partialDialogs++;
                var list = dialog.Controls.OfType<TableLayoutPanel>().Single().Controls.OfType<ListBox>().Single();
                Check(list.Items.Count == 1 && list.Items[0]!.ToString()!.Contains("0x0005"),
                    "A readable current input remains testable when capabilities inquiry fails");
                return DialogResult.Cancel;
            }))
        {
            var flags = System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic;
            typeof(MainForm).GetField("initializationQueued", flags)!.SetValue(partial, true);
            typeof(MainForm).GetField("stale", flags)!.SetValue(partial, false);
            typeof(MainForm).GetField("busy", flags)!.SetValue(partial, true);
            using var display = new NativeMonitor(0, "Partial display", "Partial display", "partial-display");
            var selector = (ComboBox)typeof(MainForm).GetField("monitors", flags)!.GetValue(partial)!;
            selector.Items.Add(display);
            selector.SelectedIndex = 0;
            typeof(MainForm).GetField("busy", flags)!.SetValue(partial, false);
            partial.RenderMonitorProfile(new MonitorProfile(), "partial-display", display);
            var window = (Form)typeof(MainForm).GetField("advanced", flags)!.GetValue(partial)!;
            SelectManualInputs(window);
            window.Show();
            var run = typeof(MainForm).GetMethod("QueryAndValidateInputsAsync", flags)!;
            ((Task)run.Invoke(partial, [false])!).GetAwaiter().GetResult();
            var result = (TextBox)typeof(MainForm).GetField("inquiryResult", flags)!.GetValue(partial)!;
            var error = (Label)typeof(MainForm).GetField("errorStatus", flags)!.GetValue(partial)!;
            Check(partialQueries == 1 && partialDialogs == 0 && result.Visible &&
                result.Text.Contains("No input values are available to test") &&
                result.Text.Contains("DDC/CI") && !error.Text.Contains("couldn't apply"),
                "A connected display with no readable inputs gets actionable guidance rather than a misleading settings error");
            ((Task)run.Invoke(partial, [false])!).GetAwaiter().GetResult();
            Check(partialQueries == 2 && partialDialogs == 1 &&
                result.Text.Contains("Current input reported: 0x0005") &&
                result.Text.Contains("not a list of all inputs"),
                "Partial inquiry exposes its unverified current reading and opens validation without assuming other inputs");
        }
        string sequenceDirectory = Path.Combine(placementDirectory, "all-input-sequence");
        string sequenceJournal = Path.Combine(sequenceDirectory, "tests.json");
        string validatedPath = Path.Combine(sequenceDirectory, "validated.json");
        var sequenceProfile = MonitorProfiles.FromCapabilities("(vcp(60(05 06 0F)))");
        var sequence = InputTesting.Create("sequence-display", sequenceProfile, sequenceProfile.Inputs.Select(input => input.Id));
        var sequenceMonitor = new ScriptedInputMonitor { CurrentValue = 17 };
        List<MonitorProfile> savedConfigurations = [];
        using (var sequenceDialog = new InputTestDialog(sequence, sequenceMonitor, () => true,
            () => InputTesting.Save(sequenceJournal, sequence), profile =>
            {
                savedConfigurations.Add(InputTesting.Clone(profile));
                File.WriteAllText(validatedPath, JsonSerializer.Serialize(profile));
                sequenceMonitor.IgnoreWrite = savedConfigurations.Count == 1;
            }, SystemFonts.MessageBoxFont!, null, delay: (_, _) => Task.CompletedTask))
        {
            void CompleteUiTask(Task task)
            {
                var deadline = DateTime.UtcNow.AddSeconds(5);
                while (!task.IsCompleted && DateTime.UtcNow < deadline)
                {
                    Application.DoEvents();
                    Thread.Sleep(1);
                }
                Check(task.IsCompleted, "Guided sequence completes its bounded fake monitor operation");
                task.GetAwaiter().GetResult();
            }
            CompleteUiTask(sequenceDialog.SendAsync());
            Check(sequenceMonitor.Writes == 0, "Automatic all-input testing sends nothing before recovery and Start approval");
            sequenceDialog.Controls.OfType<TableLayoutPanel>().Single().Controls.OfType<CheckBox>().Single().Checked = true;
            CompleteUiTask(sequenceDialog.SendAsync());
            Check(sequenceMonitor.Writes == 1 && savedConfigurations.Count == 0,
                "The sequence tests only the first input and waits for a physical answer before saving or advancing");
            CompleteUiTask(sequenceDialog.ObserveAsync(true));
            Check(sequenceMonitor.Writes == 2 && savedConfigurations.Count == 1 &&
                savedConfigurations[0].Configured && savedConfigurations[0].Inputs.Count == 1 &&
                savedConfigurations[0].Inputs[0].Name == "Input 1",
                "Yes saves the confirmed input under its neutral name, then automatically tests the next candidate");
            CompleteUiTask(sequenceDialog.ObserveAsync(false));
            Check(sequenceMonitor.Writes == 3 && sequence.Candidates[1].Outcome == InputTestOutcome.ConfirmedNotWorking &&
                savedConfigurations[1].Inputs.Count == 1 && savedConfigurations[1].Inputs.All(input => input.Value != "0x0006"),
                "Confirmed no change removes the candidate from saved inputs and advances to the remaining input");
            CompleteUiTask(sequenceDialog.SkipAsync());
            var retained = InputTesting.Load(sequenceJournal, "sequence-display");
            var persisted = JsonSerializer.Deserialize<MonitorProfile>(File.ReadAllText(validatedPath))!;
            Check(sequenceMonitor.Writes == 3 && persisted.Inputs.Count == 1 &&
                retained.Candidates.Count == 3 && retained.Candidates[2].Outcome == InputTestOutcome.Inconclusive,
                "Uncertain candidates remain recoverable in the journal, never become active inputs, and are not automatically retried");
            var previouslyReviewed = InputTesting.Clone(sequenceProfile);
            previouslyReviewed.Source = InputConfigurationSource.UserConfigured;
            Check(InputTesting.ValidatedConfiguration(sequence, previouslyReviewed).Inputs
                .Select(input => input.Value).SequenceEqual(["0x0005", "0x000F"]),
                "Revalidation removes confirmed failures but preserves previously reviewed inputs whose repeat remains uncertain");
        }
        string loggingUiDirectory = Path.Combine(placementDirectory, "logging-preferences");
        Directory.CreateDirectory(loggingUiDirectory);
        var savedLoggingPreferences = new Preferences
        {
            DefaultMonitorId = "saved-monitor", SuppressSwitchConfirmation = true, MonitorSetupCompleted = true
        };
        string loggingPreferencesPath = Path.Combine(loggingUiDirectory, "preferences.json");
        File.WriteAllText(loggingPreferencesPath, JsonSerializer.Serialize(savedLoggingPreferences));
        using (var loggingForm = new MainForm(startInTray: true, settingsDirectory: loggingUiDirectory))
        {
            var flags = System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic;
            typeof(MainForm).GetField("initialized", flags)!.SetValue(loggingForm, true);
            typeof(MainForm).GetMethod("LoadPreferences", flags)!.Invoke(loggingForm, null);
            var toggle = (CheckBox)typeof(MainForm).GetField("detailedLogging", flags)!.GetValue(loggingForm)!;
            var trace = (MonitorCommunicationLog)typeof(MainForm).GetField("communicationLog", flags)!.GetValue(loggingForm)!;
            Check(!toggle.Checked && !trace.Enabled && !File.Exists(trace.FilePath),
                "Advanced communication logging starts unchecked and inactive without a log file");
            toggle.Checked = true;
            typeof(MainForm).GetMethod("SaveDefault", flags)!.Invoke(loggingForm, [true]);
            var updated = JsonSerializer.Deserialize<Preferences>(File.ReadAllText(loggingPreferencesPath))!;
            Check(updated.DetailedMonitorLogging && updated.SuppressSwitchConfirmation && updated.MonitorSetupCompleted &&
                trace.Enabled, "Enabling logging persists and survives other preference changes");
            toggle.Checked = false;
            Check(!trace.Enabled && !JsonSerializer.Deserialize<Preferences>(
                File.ReadAllText(loggingPreferencesPath))!.DetailedMonitorLogging,
                "Advanced disable persists and immediately stops detailed communication logging");
            typeof(MainForm).GetField("preferencesStoreAvailable", flags)!.SetValue(loggingForm, false);
            toggle.Checked = true;
            Check(!toggle.Checked && !trace.Enabled,
                "A settings-save failure cannot silently activate logging or change the user's persisted choice");
        }
        using (var generic = new MainForm(startInTray: true, windowPositionPath: placementPath))
        {
            var flags = System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic;
            var monitorList = (ComboBox)typeof(MainForm).GetField("monitors", flags)!.GetValue(generic)!;
            using var genericMonitor = new NativeMonitor(0, "Generic test", "Generic test", "generic-test", identified: false);
            typeof(MainForm).GetField("busy", flags)!.SetValue(generic, true);
            typeof(MainForm).GetField("stale", flags)!.SetValue(generic, false);
            monitorList.Items.Add(genericMonitor);
            monitorList.SelectedIndex = 0;
            typeof(MainForm).GetField("busy", flags)!.SetValue(generic, false);
            generic.RenderMonitorProfile(MonitorProfiles.FromCapabilities("(vcp(60(0F 10 11 12)))"),
                "generic-test", genericMonitor);
            var genericButtons = (Button[])typeof(MainForm).GetField("switches", flags)!.GetValue(generic)!;
            var genericTray = (ToolStripMenuItem[])typeof(MainForm).GetField("trayInputs", flags)!.GetValue(generic)!;
            var review = (CheckBox)typeof(MainForm).GetField("reviewInputs", flags)!.GetValue(generic)!;
            var explanation = (Label)typeof(MainForm).GetField("allInputsHidden", flags)!.GetValue(generic)!;
            Check(genericButtons.Length == 0 && genericTray.Length == 0 && !review.Checked &&
                explanation.Text.Contains("couldn't identify") && explanation.Text.Contains("advertised"),
                "An unidentified display offers review guidance, never unverified main or tray switching actions");
            var inputSummary = (TextBox)typeof(MainForm).GetField("inquiryResult", flags)!.GetValue(generic)!;
            var cached = MonitorProfiles.FromCapabilities("(vcp(60(05 0F)))");
            cached.Inputs[0].Name = "Input 0x0005";
            cached.Inputs[1].Name = "My display";
            generic.RenderMonitorProfile(cached, "generic-test", genericMonitor);
            var cachedGrid = (DataGridView)typeof(MainForm).GetField("profileGrid", flags)!.GetValue(generic)!;
            Check(Convert.ToString(cachedGrid.Rows[0].Cells[0].Value) == "Input 1" &&
                Convert.ToString(cachedGrid.Rows[1].Cells[0].Value) == "My display" &&
                cached.Inputs[0].Name == "Input 0x0005",
                "Cached advertised hex labels become numbered names without overwriting custom names or saved data");
            cached.Source = InputConfigurationSource.UserConfigured;
            generic.RenderMonitorProfile(cached, "generic-test", genericMonitor);
            Check(Convert.ToString(cachedGrid.Rows[0].Cells[0].Value) == "Input 0x0005",
                "A reviewed user label is retained even when it resembles an old autogenerated label");
            var initialProfile = MonitorProfiles.FromCapabilities("(vcp(60(0F 10 11 12)))");
            var advertised = MonitorProfiles.FromCapabilities("(vcp(60(05 0F)))");
            generic.RenderMonitorProfile(initialProfile, "generic-test", genericMonitor);
            var inquiryWindow = (Form)typeof(MainForm).GetField("advanced", flags)!.GetValue(generic)!;
            SelectManualInputs(inquiryWindow);
            inquiryWindow.Show();
            generic.ApplyInquiryResult(initialProfile, new MonitorInputInquiry(advertised, 15, []), genericMonitor);
            Check(inputSummary.Text.Contains("Advertised inputs (unverified): 0x0005, 0x000F") &&
                inputSummary.Text.Contains("Current input reported: 0x000F") &&
                inputSummary.Visible && inputSummary.Height >= 60 && inputSummary.Width > 100 &&
                !review.Checked && ((Button[])typeof(MainForm).GetField("switches", flags)!.GetValue(generic)!).Length == 0 &&
                ((DataGridView)typeof(MainForm).GetField("profileGrid", flags)!.GetValue(generic)!).Rows
                    .Cast<DataGridViewRow>().Any(row => Convert.ToString(row.Cells[1].Value) == "0x0005"),
                "Inputs displays current reading separately and adds unverified candidates without enabling switching");
            var inquiryGrid = (DataGridView)typeof(MainForm).GetField("profileGrid", flags)!.GetValue(generic)!;
            inquiryGrid.Rows[0].Cells[0].Value = "Staged name";
            generic.ApplyInquiryResult(initialProfile, new MonitorInputInquiry(null, null, []), genericMonitor);
            Check(inputSummary.Text.Contains("Advertised inputs: unavailable") &&
                inputSummary.Text.Contains("Current input: unavailable") &&
                !inputSummary.Text.Contains("Advertised inputs (unverified)") &&
                Convert.ToString(inquiryGrid.Rows[0].Cells[0].Value) == "Staged name",
                "Failed inquiry replaces the prior result and leaves staged edits unchanged");
            var reviewedProfile = InputTesting.Clone(initialProfile);
            reviewedProfile.Source = InputConfigurationSource.UserConfigured;
            generic.RenderMonitorProfile(reviewedProfile, "generic-test", genericMonitor);
            generic.ApplyInquiryResult(reviewedProfile, new MonitorInputInquiry(null, 5, []), genericMonitor);
            var activeAfterInquiry = (MonitorProfile)typeof(MainForm).GetField("activeProfile", flags)!.GetValue(generic)!;
            Check(activeAfterInquiry.Configured && activeAfterInquiry.Inputs.Count == 4 &&
                ((Button[])typeof(MainForm).GetField("switches", flags)!.GetValue(generic)!).Length == 4 &&
                inquiryGrid.Rows.Cast<DataGridViewRow>().Any(row => Convert.ToString(row.Cells[1].Value) == "0x0005"),
                "Partial inquiry stages the current input without disabling or modifying reviewed switching inputs");
            generic.ApplyInquiryResult(reviewedProfile, new MonitorInputInquiry(advertised, 6, []), genericMonitor);
            var inquiryValues = inquiryGrid.Rows.Cast<DataGridViewRow>().Where(row => !row.IsNewRow)
                .Select(row => Convert.ToString(row.Cells[1].Value)).ToArray();
            Check(inquiryValues.Count(value => value == "0x0005") == 1 &&
                inquiryValues.Count(value => value == "0x0006") == 1 &&
                inquiryValues.Count(value => value == "0x000F") == 1,
                "A current input omitted by advertised capabilities is added once alongside distinct advertised values");
            inquiryWindow.Hide();
            var configuredFour = MonitorProfiles.FromCapabilities("(vcp(60(0F 10 11 12)))");
            configuredFour.Source = InputConfigurationSource.UserConfigured;
            generic.RenderMonitorProfile(configuredFour, "generic-test", genericMonitor);
            genericButtons = (Button[])typeof(MainForm).GetField("switches", flags)!.GetValue(generic)!;
            var fourPanel = (TableLayoutPanel)genericButtons[0].Parent!;
            Check(genericButtons.Select(button => fourPanel.GetCellPosition(button))
                    .SequenceEqual(new[] { new TableLayoutPanelCellPosition(0, 0), new(1, 0), new(0, 1), new(1, 1) }) &&
                genericButtons.All(button => fourPanel.GetColumnSpan(button) == 1),
                "Four user-configured inputs occupy two rows without dropping actions");
            generic.RenderMonitorProfile(new MonitorProfile { Inputs = configuredFour.Inputs },
                "generic-test", genericMonitor);
            Check(!review.Checked &&
                ((Button[])typeof(MainForm).GetField("switches", flags)!.GetValue(generic)!).Length == 0,
                "Older profiles without provenance reset review and cannot retain the previous monitor's active actions");
            generic.RenderMonitorProfile(MonitorProfiles.FromCapabilities("(vcp(60(0F 10 11 12)))"),
                "generic-test", genericMonitor);
            var grid = (DataGridView)typeof(MainForm).GetField("profileGrid", flags)!.GetValue(generic)!;
            var stageWebDraft = typeof(MainForm).GetMethod("ApplyWebInputDraft", flags)!;
            var unreviewedDraft = new WebUiCommand(WebUiCommandKind.QueryInputs, Checked: false,
                Inputs: [new WebInputEdit("0x000F", "Draft input", "0x0F", true)]);
            stageWebDraft.Invoke(generic, [unreviewedDraft, false]);
            Check(grid.Rows.Count == 2 && grid.Rows[0].Cells[0].Value is string name && name == "Draft input" && !review.Checked,
                "A web inquiry stages unsaved edits without marking them reviewed or activating switching");
            try
            {
                stageWebDraft.Invoke(generic, [unreviewedDraft, true]);
                Check(false, "Reject an unreviewed web save");
            }
            catch (System.Reflection.TargetInvocationException error) when (error.InnerException is InvalidOperationException)
            {
                Check(!review.Checked, "An unreviewed web save cannot enable reviewed inputs");
            }
            generic.RenderMonitorProfile(MonitorProfiles.FromCapabilities("(vcp(60(0F 10 11 12)))"),
                "generic-test", genericMonitor);
            grid.Rows[0].Cells[0].Value = "Work PC & dock";
            grid.Rows[0].Cells[1].Value = "0x1234";
            grid.Rows[1].Cells[2].Value = false;
            grid.Rows.RemoveAt(3);
            grid.Rows.Add("Extra source", "0x99", true);
            string directory = Path.Combine(Path.GetTempPath(), "OdysseyProfileUi-" + Guid.NewGuid());
            try
            {
                string path = Path.Combine(directory, "profiles.json");
                generic.SaveMonitorProfile(path);
                Check(!File.Exists(path) &&
                    ((Button[])typeof(MainForm).GetField("switches", flags)!.GetValue(generic)!).Length == 0,
                    "Saving without explicit review cannot persist or activate advertised mappings");
                review.Checked = true;
                generic.SaveMonitorProfile(path);
                var profile = MonitorProfiles.Load(path)["generic-test"];
                Check(profile.Inputs.Count == 4 && profile.Inputs[0].Name == "Work PC & dock" &&
                    profile.Inputs[0].Value == "0x1234" && !profile.Inputs[1].Visible &&
                    profile.Inputs[3].Value == "0x99" && profile.Configured,
                    "Explicit review saves additions, removals, names, values and visibility with user-configured provenance");
                genericButtons = (Button[])typeof(MainForm).GetField("switches", flags)!.GetValue(generic)!;
                genericTray = (ToolStripMenuItem[])typeof(MainForm).GetField("trayInputs", flags)!.GetValue(generic)!;
                Check(genericButtons.Length == 4 && genericTray.Length == 4 &&
                    genericButtons.Select(button => button.AccessibleName).SequenceEqual(genericTray.Select(item => item.AccessibleName)) &&
                    genericButtons.Where((_, i) => profile.Inputs[i].Visible).All(button => button.Enabled),
                    "Only user-reviewed inputs become consistent main and tray actions");
                var genericPanel = (TableLayoutPanel)genericButtons[0].Parent!;
                var shown = genericButtons.Where((_, i) => profile.Inputs[i].Visible).ToArray();
                Check(shown.Length == 3 &&
                    shown.Select(button => genericPanel.GetCellPosition(button)).SequenceEqual(
                        new[] { new TableLayoutPanelCellPosition(0, 0), new(1, 0), new(0, 1) }) &&
                    genericPanel.GetColumnSpan(shown[2]) == 2,
                    "Hidden profile inputs leave no gaps and the last odd card spans the row");
                var confirmation = generic.CreateInputConfirmation("Generic test", 0, 0x1234);
                using (confirmation.Dialog)
                    Check(confirmation.Dialog.Controls.OfType<TableLayoutPanel>().Single()
                        .Controls.OfType<Label>().First().Text == "Switch to Work PC & dock?",
                        "Generic confirmation uses the configured input name");
                typeof(MainForm).GetMethod("UseLegacyProfile", flags)!.Invoke(generic, [true]);
                Check(!review.Checked &&
                    ((Button[])typeof(MainForm).GetField("switches", flags)!.GetValue(generic)!).Length == 0 &&
                    Convert.ToString(grid.Rows[1].Cells[1].Value) == "0x05",
                    "Explicit Odyssey preset import retains known values but still requires review and Save before activation");
                var reviewWindow = (Form)typeof(MainForm).GetField("advanced", flags)!.GetValue(generic)!;
                var testProfileForUi = MonitorProfiles.Load(path)["generic-test"];
                var uiSession = InputTesting.Create("generic-test", testProfileForUi,
                    [testProfileForUi.Inputs[0].Id]);
                using (var testDialog = new InputTestDialog(uiSession, genericMonitor, () => false,
                    () => { }, _ => { }, generic.Font, null))
                {
                    testDialog.Show();
                    testDialog.PerformLayout();
                    var testActions = testDialog.Controls.OfType<TableLayoutPanel>().Single()
                        .Controls.OfType<FlowLayoutPanel>().SelectMany(panel => panel.Controls.OfType<Button>()).ToArray();
                    Check(testDialog.ClientSize.Width >= Math.Min(600 * testDialog.DeviceDpi / 96d,
                        Screen.FromControl(testDialog).WorkingArea.Width - 80) &&
                        !testActions.Single(button => button.Text == "Start testing all inputs").Enabled &&
                        !testActions.Single(button => button.Text == "Yes, input changed - save").Enabled,
                        "Test UI uses normal dimensions and blocks disconnected or unapproved hardware commands and unearned success");
                    testDialog.Close();
                }
                foreach (float size in new[] { 9f, 18f, 24f })
                {
                    using var testFont = new System.Drawing.Font(generic.Font.FontFamily, size);
                    using var connectedDialog = new InputTestDialog(uiSession, genericMonitor, () => true,
                        () => { }, _ => { }, testFont, null);
                    connectedDialog.Show();
                    var messageLoop = Stopwatch.StartNew();
                    while (messageLoop.ElapsedMilliseconds < 650)
                    {
                        Application.DoEvents();
                        Thread.Sleep(10);
                    }
                    var dialogArea = Screen.FromControl(connectedDialog).WorkingArea;
                    var actions = connectedDialog.Controls.OfType<TableLayoutPanel>().Single()
                        .Controls.OfType<FlowLayoutPanel>().SelectMany(panel => panel.Controls.OfType<Button>()).ToArray();
                    Check(connectedDialog.Width <= dialogArea.Width && connectedDialog.Height <= dialogArea.Height &&
                        !actions.Single(button => button.Text == "Start testing all inputs").Enabled &&
                        actions.Single(button => button.Text == "Stop / close").Enabled,
                        "Connected test dialog remains responsive and screen-bounded through timer/layout cycles at " + size + "pt");
                    connectedDialog.Close();
                }
                using (var reviewFont = new System.Drawing.Font(reviewWindow.Font.FontFamily, 18))
                {
                    reviewWindow.Font = reviewFont;
                    SelectManualInputs(reviewWindow);
                    reviewWindow.Show();
                    reviewWindow.PerformLayout();
                    var reviewBounds = reviewWindow.RectangleToClient(review.RectangleToScreen(review.ClientRectangle));
                    Check(reviewWindow.Width <= Screen.FromControl(reviewWindow).WorkingArea.Width &&
                        reviewWindow.Height <= Screen.FromControl(reviewWindow).WorkingArea.Height &&
                        reviewWindow.ClientRectangle.Contains(reviewBounds),
                        "The per-monitor review checkbox remains reachable within screen-sized settings at large fonts");
                    reviewWindow.Hide();
                    reviewWindow.Font = generic.Font;
                }
                generic.RenderMonitorProfile(new MonitorProfile(), "other-monitor", genericMonitor);
                Check(((Button[])typeof(MainForm).GetField("switches", flags)!.GetValue(generic)!).Length == 0 &&
                    !generic.Visible,
                    "Manual fallback clears unrelated mappings without showing a tray-started window");
            }
            finally { if (Directory.Exists(directory)) Directory.Delete(directory, recursive: true); }
        }
        string largePlacementPath = Path.Combine(Path.GetTempPath(), "OdysseyLargeLayout-" + Guid.NewGuid() + ".json");
        try
        {
            using var large = new MainForm(windowPositionPath: largePlacementPath);
            var flags = System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic;
            typeof(MainForm).GetField("initializationQueued", flags)!.SetValue(large, true);
            var profile = new MonitorProfile
            {
                Source = InputConfigurationSource.UserConfigured,
                Inputs = Enumerable.Range(0, 30).Select(i => new MonitorInput
                {
                    Id = $"input-{i}", Name = $"Input {i}", Value = i.ToString()
                }).ToList()
            };
            large.RenderMonitorProfile(profile, null, null);
            large.Show();
            large.PerformLayout();
            var cards = (Button[])typeof(MainForm).GetField("switches", flags)!.GetValue(large)!;
            Check(cards.Length == 30 && large.Height <= Screen.FromControl(large).WorkingArea.Height &&
                large.VerticalScroll.Visible,
                $"Many configured input cards remain reachable by scrolling within the screen " +
                $"(count={cards.Length}, size={large.Size}, workingArea={Screen.FromControl(large).WorkingArea}, " +
                $"scroll={large.VerticalScroll.Visible})");
            large.ScrollControlIntoView(cards[^1]);
            var lastCard = large.RectangleToClient(cards[^1].RectangleToScreen(cards[^1].ClientRectangle));
            Check(lastCard.Top >= 0 && lastCard.Bottom <= large.ClientSize.Height,
                "The final input card can be scrolled fully into view");
        }
        finally { if (File.Exists(largePlacementPath)) File.Delete(largePlacementPath); }
        using (var hidden = new MainForm(startInTray: true, windowPositionPath: placementPath))
        {
            hidden.Show();
            Check(!hidden.Visible && hidden.IsHandleCreated,
                "Tray startup creates the message-loop handle without showing the main window");
            var notify = (NotifyIcon)typeof(MainForm).GetField("tray",
                System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)!.GetValue(hidden)!;
            Check(notify.Visible, "Tray startup exposes its notification icon");
            typeof(MainForm).GetMethod("ShowMainWindow",
                System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)!.Invoke(hidden, null);
            Check(hidden.Visible, "Showing Odyssey exits hidden-startup mode");
            hidden.Hide();
            ((ToolStripMenuItem)hidden.MainMenuStrip!.Items[0]).DropDownItems
                .OfType<ToolStripMenuItem>().Single(item => item.Text == "E&xit").PerformClick();
            Check(hidden.IsDisposed, "Settings Exit stops the hidden app rather than hiding it again");
        }
        foreach (bool fromTray in new[] { false, true })
        foreach (string pendingOperation in new[] { "none", "busy", "confirming" })
        {
            using var waiting = new MainForm(startInTray: true, windowPositionPath: placementPath);
            _ = waiting.Handle;
            var flags = System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic;
            var pending = pendingOperation == "none" ? null : typeof(MainForm).GetField(pendingOperation, flags)!;
            pending?.SetValue(waiting, true);
            var items = fromTray
                ? ((ContextMenuStrip)typeof(MainForm).GetField("trayMenu", flags)!.GetValue(waiting)!).Items
                : ((ToolStripMenuItem)waiting.MainMenuStrip!.Items[0]).DropDownItems;
            var exit = items.OfType<ToolStripMenuItem>().Single(item => item.Text == (fromTray ? "&Quit" : "E&xit"));
            exit.PerformClick();
            if (pending is null)
            {
                Check(waiting.IsDisposed, $"{exit.Text} stops the hidden app while idle");
                continue;
            }
            Check(!waiting.IsDisposed && (bool)typeof(MainForm).GetField("closeWhenIdle", flags)!.GetValue(waiting)!,
                $"{exit.Text} waits for an outstanding {pendingOperation} operation");
            pending.SetValue(waiting, false);
            exit.PerformClick();
            Check(waiting.IsDisposed, $"{exit.Text} completes once {pendingOperation} is cleared");
        }
        // Forms must be disposed before the shared font used during their paint/teardown.
        using var originalFont = new System.Drawing.Font("Segoe UI", 9);
        using (var firstLaunch = new MainForm(windowPositionPath: placementPath))
        {
            if (File.Exists(placementPath)) File.Delete(placementPath);
            firstLaunch.Show();
            var area = Screen.PrimaryScreen!.WorkingArea;
            Check(firstLaunch.Location == WindowPlacement.Resolve(null, firstLaunch.Size, [area], area),
                "First shown main form is centered after its layout is complete");
            var remembered = new System.Drawing.Point(area.Left + 30, area.Top + 40);
            firstLaunch.Location = remembered;
            firstLaunch.Hide();
            Check(JsonSerializer.Deserialize<WindowLocation>(File.ReadAllText(placementPath)) is { } position &&
                position.X == remembered.X && position.Y == remembered.Y,
                "Hiding the main window persists its last normal location");
            typeof(MainForm).GetMethod("ShowMainWindow",
                System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)!.Invoke(firstLaunch, null);
            Check(firstLaunch.Location == remembered, "Tray reopening preserves the user's window position");
            firstLaunch.WindowState = FormWindowState.Minimized;
            Check(JsonSerializer.Deserialize<WindowLocation>(File.ReadAllText(placementPath)) is { } minimizedPosition &&
                minimizedPosition.X == remembered.X && minimizedPosition.Y == remembered.Y,
                "Minimizing never persists minimized window coordinates");
        }
        using (var restartedPosition = new MainForm(startInTray: true, windowPositionPath: placementPath))
        {
            restartedPosition.Show();
            Check(!restartedPosition.Visible, "Position restoration does not show a tray-started main form");
            typeof(MainForm).GetMethod("ShowMainWindow",
                System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)!.Invoke(restartedPosition, null);
            var area = Screen.PrimaryScreen!.WorkingArea;
            Check(restartedPosition.Location == new System.Drawing.Point(area.Left + 30, area.Top + 40),
                "A new app instance restores the persisted main-window location when opened");
        }
        using var main = new MainForm(windowPositionPath: placementPath);
        var menu = main.MainMenuStrip ?? throw new Exception("Standard menu bar is missing.");
        var settingsMenu = (ToolStripMenuItem)menu.Items[0];
        string[] expectedMenu = ["&General...", "&Advanced...", "Check for updates...",
            "About Connected Display Input Selector...", "E&xit"];
        Check(settingsMenu.Text == "&Settings" && settingsMenu.DropDownItems.OfType<ToolStripMenuItem>()
            .Select(item => item.Text).SequenceEqual(expectedMenu),
            "Standard Settings menu exposes preferences, logging, updates, About and Exit with keyboard mnemonics");
        var mainLayout = main.Controls.OfType<TableLayoutPanel>().Single();
        Check(mainLayout.RowCount == 7 && !mainLayout.Controls.OfType<FlowLayoutPanel>().Any() &&
            mainLayout.Controls.OfType<Label>().Any(label => mainLayout.GetRow(label) == 5),
            "Main window has no Run in tray button or empty footer row");
        var trayMenu = (ContextMenuStrip)typeof(MainForm).GetField("trayMenu",
            System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)!.GetValue(main)!;
        var trayMonitor = (ToolStripMenuItem)typeof(MainForm).GetField("trayMonitor",
            System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)!.GetValue(main)!;
        var menuInputs = (ToolStripMenuItem[])typeof(MainForm).GetField("trayInputs",
            System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)!.GetValue(main)!;
        var trayHiddenMessage = (ToolStripMenuItem)typeof(MainForm).GetField("trayAllInputsHidden",
            System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)!.GetValue(main)!;
        Check(trayMenu.Items.Count == 8 && trayMenu.Items[0] == trayMonitor &&
            trayMenu.Items[1] is ToolStripSeparator &&
            trayMenu.Items.Cast<ToolStripItem>().Skip(2).Take(4).SequenceEqual(
                menuInputs.Cast<ToolStripItem>().Append(trayHiddenMessage)) &&
            trayMenu.Items[6] is ToolStripSeparator && trayMenu.Items[7].Text == "&Quit" &&
            trayMenu.Items.OfType<ToolStripMenuItem>().All(item => !item.HasDropDownItems),
            "Tray menu contains the monitor heading, input choices, all-hidden guidance and Quit");
        Check(main.FormBorderStyle == FormBorderStyle.FixedSingle && !main.MaximizeBox,
            "Main window cannot be manually resized or maximized");
        var advanced = (Form)typeof(MainForm).GetField("advanced",
            System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)!.GetValue(main)!;
        Check(advanced.FormBorderStyle == FormBorderStyle.FixedSingle && !advanced.MaximizeBox,
            "Advanced window cannot be manually resized or maximized");
        var settingsTabs = advanced.Controls.OfType<TabControl>().Single();
        var settingsVersion = advanced.Controls.OfType<Label>().Single();
        Check(settingsVersion.Text ==
            $"Build version: {ReleaseUpdater.FormatVersion(ReleaseUpdater.CurrentVersion)}",
            "Settings footer displays the running assembly version");
        Check(settingsTabs.TabPages.Cast<TabPage>().Select(tab => tab.Text)
            .SequenceEqual(["General", "Advanced"]),
            "Settings keeps manual input configuration out of everyday preferences");
        var generalPanel = settingsTabs.TabPages[0].Controls.OfType<TableLayoutPanel>().Single();
        Check(generalPanel.Controls.OfType<CheckBox>().Select(control => control.Text)
            .SequenceEqual(["Run at Windows startup", "Ask before switching inputs"]) &&
            generalPanel.Controls.OfType<TableLayoutPanel>().Single().Controls.OfType<Button>()
                .Select(button => button.Text).SequenceEqual(["Save selected monitor as default", "Clear default monitor", "Export settings backup..."]),
            "General groups startup, confirmation, default-monitor actions, and settings backup");
        var technicalTabs = settingsTabs.TabPages[1].Controls.OfType<TabControl>().Single();
        Check(technicalTabs.TabPages.Cast<TabPage>().Select(tab => tab.Text)
            .SequenceEqual(["Model profiles", "Manual inputs", "Diagnostics"]),
            "Advanced groups model profiles, manual inputs and diagnostics without Development");
        var namesPage = technicalTabs.TabPages[1];
        var diagnosticsPage = technicalTabs.TabPages[2];
        IEnumerable<Control> Descendants(Control parent) =>
            parent.Controls.Cast<Control>().SelectMany(child => new[] { child }.Concat(Descendants(child)));
        var help = (ToolTip)typeof(MainForm).GetField("buttonHelp",
            System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)!.GetValue(main)!;
        Check(Descendants(main).Concat(Descendants(advanced)).OfType<Button>().All(button =>
            !string.IsNullOrWhiteSpace(button.AccessibleDescription) &&
            help.GetToolTip(button) == button.AccessibleDescription),
            "Every main and settings button has accessible hover help");
        double Luminance(System.Drawing.Color color)
        {
            double Channel(byte component)
            {
                double value = component / 255d;
                return value <= 0.04045 ? value / 12.92 : Math.Pow((value + 0.055) / 1.055, 2.4);
            }
            return 0.2126 * Channel(color.R) + 0.7152 * Channel(color.G) + 0.0722 * Channel(color.B);
        }
        Check(Descendants(main).Concat(Descendants(advanced)).OfType<Button>().All(button =>
        {
            double foreground = Luminance(button.ForeColor);
            double background = Luminance(button.BackColor);
            return (Math.Max(foreground, background) + 0.05) /
                (Math.Min(foreground, background) + 0.05) >= 4.5 &&
                button.TabStop && !string.IsNullOrWhiteSpace(button.AccessibilityObject.Name);
        }), "Styled main and settings actions retain keyboard access, meaningful names, and 4.5:1 text contrast");
        Check(Descendants(advanced).OfType<Button>().All(button =>
            button.Parent!.Controls.OfType<Label>().Any(label => label.Text == button.AccessibleDescription)),
            "Every settings button has an always-visible description");
        var nameFields = (TextBox[])typeof(MainForm).GetField("nameFields",
            System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)!.GetValue(main)!;
        var switches = (Button[])typeof(MainForm).GetField("switches",
            System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)!.GetValue(main)!;
        var inputValues = (TextBox[])typeof(MainForm).GetField("values",
            System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)!.GetValue(main)!;
        string[] valuesBeforeNavigation = inputValues.Select(field => field.Text).ToArray();
        for (int index = 0; index < 2; index++)
        {
            settingsMenu.DropDownItems[index].PerformClick();
            Check(advanced.Visible && settingsTabs.SelectedIndex == index &&
                (index != 1 || technicalTabs.SelectedTab?.Text == "Model profiles"),
                $"{settingsMenu.Text} shortcut opens the matching settings section {index}");
            advanced.Hide();
            main.Hide();
        }
        Check(inputValues.Select(field => field.Text).SequenceEqual(valuesBeforeNavigation),
            "Opening settings from the main menu preserves staged VCP values");
        main.Show();
        main.PerformLayout();
        Check(main.ClientSize.Width <= 460 * main.DeviceDpi / 96d &&
            main.ClientSize.Height <= 380 * main.DeviceDpi / 96d,
            $"Default main window stays compact (client={main.ClientSize}, DPI={main.DeviceDpi}, " +
            $"rows={string.Join(",", mainLayout.GetRowHeights())}, " +
            $"controls={string.Join("; ", mainLayout.Controls.Cast<Control>().Select(control => $"{control.GetType().Name}: {control.Bounds}"))})");
        Check(advanced.ClientSize.Width == Math.Ceiling(650 * advanced.DeviceDpi / 96d) &&
            advanced.ClientSize.Height - settingsVersion.Height <= 600 * advanced.DeviceDpi / 96d,
            $"Settings initially fits a DPI-scaled compact window plus its version footer " +
            $"(client={advanced.ClientSize}, footer={settingsVersion.Height}, DPI={advanced.DeviceDpi})");
        inputValues[1].Text = "0x1234";
        string[] originalValues = inputValues.Select(field => field.Text).ToArray();
        string namesDirectory = Path.Combine(AppContext.BaseDirectory, "names-test-" + Guid.NewGuid().ToString("N"));
        string namesPath = Path.Combine(namesDirectory, "input-names.json");
        string[] labels = [new string('W', 48), "Work PC & console", "Living room gaming PC and streaming device"];
        try
        {
            for (int i = 0; i < nameFields.Length; i++)
                nameFields[i].Text = labels[i];
            main.SaveInputNames(namesPath);
            Check(switches.Select(button => button.Text).SequenceEqual(labels) &&
                switches.All(button => !button.UseMnemonic),
                "Saved custom names appear literally in main buttons");
            Check(trayMenu.Items.OfType<ToolStripMenuItem>().Skip(1).Take(3).Select(item => item.Text)
                .SequenceEqual(labels.Select(label => label.Replace("&", "&&"))),
                "Tray labels preserve custom names including literal ampersands");
            Check(inputValues.Select(field => field.Text).SequenceEqual(originalValues),
                "Saving names does not change the configured VCP values");
            var namesFromDisk = JsonSerializer.Deserialize<Dictionary<string, string?>>(File.ReadAllText(namesPath))!;
            Check(namesFromDisk.Keys.Order().SequenceEqual(new[] { "DisplayPort", "HDMI", "Micro HDMI" }.Order()),
                "Names persist under stable input identities");
            using (var restarted = new MainForm(windowPositionPath: placementPath))
            {
                restarted.LoadInputNames(namesPath);
                var restoredButtons = (Button[])typeof(MainForm).GetField("switches",
                    System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)!.GetValue(restarted)!;
                Check(restoredButtons.Select(button => button.Text).SequenceEqual(labels),
                    "Restart restores custom names from disk");
            }
            var namesLayout = (TableLayoutPanel)namesPage.Controls[0];
            var actions = (TableLayoutPanel)namesLayout.GetControlFromPosition(0, 4)!;
            var restoreNames = actions.Controls.OfType<Button>().Single(button => button.Text == "Restore default names");
            typeof(Button).GetMethod("OnClick",
                System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)!.Invoke(restoreNames, [EventArgs.Empty]);
            Check(nameFields.Select(field => field.Text).SequenceEqual(["DisplayPort", "HDMI", "Micro HDMI"]) &&
                switches.Select(button => button.Text).SequenceEqual(labels),
                "Restore defaults stages original names without changing saved labels before Save");
            main.SaveInputNames(namesPath);
            Check(switches.Select(button => button.Text).SequenceEqual(["DisplayPort", "HDMI", "Micro HDMI"]) &&
                InputDisplayNames.Resolve(JsonSerializer.Deserialize<Dictionary<string, string?>>(File.ReadAllText(namesPath)))
                    .Values.SequenceEqual(["DisplayPort", "HDMI", "Micro HDMI"]),
                "Saving restored defaults updates buttons and disk");
            for (int i = 0; i < nameFields.Length; i++)
                nameFields[i].Text = labels[i];
            main.SaveInputNames(namesPath);
        }
        finally { if (Directory.Exists(namesDirectory)) Directory.Delete(namesDirectory, recursive: true); }
        var visibilityFields = (CheckBox[])typeof(MainForm).GetField("visibilityFields",
            System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)!.GetValue(main)!;
        var trayInputs = (ToolStripMenuItem[])typeof(MainForm).GetField("trayInputs",
            System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)!.GetValue(main)!;
        var hiddenMessage = (Label)typeof(MainForm).GetField("allInputsHidden",
            System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)!.GetValue(main)!;
        var inputPanel = (TableLayoutPanel)switches[0].Parent!;
        string visibilityDirectory = Path.Combine(AppContext.BaseDirectory, "visibility-test-" + Guid.NewGuid().ToString("N"));
        string visibilityPath = Path.Combine(visibilityDirectory, "input-visibility.json");
        string combinedNamesPath = Path.Combine(visibilityDirectory, "input-names.json");
        main.Show();
        try
        {
            main.SaveInputNames(combinedNamesPath);
            string originalNamesFile = File.ReadAllText(combinedNamesPath);
            foreach (float size in new[] { 10f, 16f, 24f })
            {
                using var font = new System.Drawing.Font("Segoe UI", size);
                main.Font = font;
                for (int mask = 0; mask < 8; mask++)
                {
                    bool[] expected = Enumerable.Range(0, 3).Select(i => (mask & (1 << i)) != 0).ToArray();
                    for (int i = 0; i < visibilityFields.Length; i++)
                        visibilityFields[i].Checked = expected[i];
                    main.SaveInputVisibility(visibilityPath);
                    main.PerformLayout();
                    inputPanel.PerformLayout();
                    Check(switches.Select(button => button.Visible).SequenceEqual(expected) &&
                        trayInputs.Select(item => item.Available).SequenceEqual(expected),
                        $"Visibility updates main and tray actions for mask {mask} at {size}pt");
                    int count = expected.Count(visible => visible);
                    var visibleButtons = switches.Where((_, i) => expected[i]).ToArray();
                    Check(count == 0 ? inputPanel.RowStyles[0].Height == 0 :
                        visibleButtons.Select((button, index) =>
                            inputPanel.GetCellPosition(button) == new TableLayoutPanelCellPosition(index % 2, index / 2) &&
                            inputPanel.GetColumnSpan(button) == (index == count - 1 && count % 2 != 0 ? 2 : 1))
                        .All(matches => matches),
                        $"Visible cards reflow in two columns with an optional full-width final card for mask {mask} at {size}pt");
                    Check(hiddenMessage.Visible == (count == 0) &&
                        trayMenu.Items.OfType<ToolStripMenuItem>().Single(item =>
                            item.Text == "All inputs hidden - Advanced > Manual inputs").Available == (count == 0) &&
                        (count != 0 || (hiddenMessage.Text.Contains("Advanced > Manual inputs") &&
                        hiddenMessage.Height >= hiddenMessage.GetPreferredSize(new System.Drawing.Size(hiddenMessage.Width, 0)).Height &&
                        hiddenMessage.Right <= inputPanel.ClientSize.Width)),
                        $"All-hidden state directs users to Settings without clipping at {size}pt");
                    Check(switches.Select(button => button.Text).SequenceEqual(labels) &&
                        inputValues.Select(field => field.Text).SequenceEqual(originalValues),
                        $"Visibility preserves custom names and VCP values for mask {mask} at {size}pt");
                    Check(Enumerable.Range(0, 3).Where(i => expected[i]).All(i =>
                        switches[i].Bottom <= inputPanel.ClientSize.Height &&
                        switches[i].Height >= TextRenderer.MeasureText(switches[i].Text, switches[i].Font,
                            new System.Drawing.Size(Math.Max(1, switches[i].Width - switches[i].Padding.Horizontal - 8), int.MaxValue),
                            TextFormatFlags.WordBreak | TextFormatFlags.TextBoxControl | TextFormatFlags.NoPrefix).Height +
                            switches[i].Padding.Vertical + (int)Math.Ceiling(28 * main.DeviceDpi / 96d)),
                        $"Reflowed custom labels fit for mask {mask} at {size}pt");
                }
                main.Font = originalFont;
            }
            visibilityFields[0].Checked = visibilityFields[2].Checked = false;
            main.SaveInputVisibility(visibilityPath);
            Check(File.ReadAllText(combinedNamesPath) == originalNamesFile,
                "Saving visibility leaves the persisted custom-name file unchanged");
            using (var restarted = new MainForm(windowPositionPath: placementPath))
            {
                restarted.LoadInputNames(combinedNamesPath);
                restarted.LoadInputVisibility(visibilityPath);
                var restoredFields = (CheckBox[])typeof(MainForm).GetField("visibilityFields",
                    System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)!.GetValue(restarted)!;
                var restoredTray = (ToolStripMenuItem[])typeof(MainForm).GetField("trayInputs",
                    System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)!.GetValue(restarted)!;
                Check(restoredFields.Select(field => field.Checked).SequenceEqual([false, true, false]) &&
                    restoredTray.Select(item => item.Available).SequenceEqual([false, true, false]) &&
                    restoredTray.Select(item => item.Text).SequenceEqual(labels.Select(label => label.Replace("&", "&&"))),
                    "Restart restores saved visibility independently of custom names and VCP mappings");
            }
            foreach (var field in visibilityFields)
                field.Checked = true;
            main.SaveInputVisibility(visibilityPath);
            Check(switches.All(button => button.Visible) && !hiddenMessage.Visible,
                "All hidden inputs remain available in Settings and can be restored");
        }
        finally
        {
            main.Hide();
            if (Directory.Exists(visibilityDirectory)) Directory.Delete(visibilityDirectory, recursive: true);
        }
        typeof(MainForm).GetMethod("SetStatus",
            System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)!.Invoke(main, [""]);
        main.Show();
        advanced.Show(main);
        foreach (float size in new[] { 10f, 16f, 24f, 10f })
        {
            using var font = new System.Drawing.Font("Segoe UI", size);
            try
            {
                main.Font = font;
                _ = main.Handle;
                typeof(MainForm).GetMethod("SetScaledMinimumSize",
                    System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)!.Invoke(main, null);
                main.PerformLayout();
                var mainContent = mainLayout;
                mainContent.PerformLayout();
                Check(menu.Bottom <= mainContent.Top,
                    $"Top menu does not overlap main content at {size}pt");
                Check(menu.Font.Size == main.Font.Size,
                    $"Menu follows the main window font at {size}pt");
                advanced.Font = font;
                var namesTabs = advanced.Controls.OfType<TabControl>().Single();
                namesTabs.SelectedIndex = 1;
                technicalTabs.SelectedTab = namesPage;
                _ = advanced.Handle;
                _ = namesTabs.Handle;
                _ = namesPage.Handle;
                advanced.PerformAutoScale();
                advanced.PerformLayout();
                namesTabs.PerformLayout();
                namesPage.PerformLayout();
                var namesPanel = (TableLayoutPanel)namesPage.Controls[0];
                namesPanel.PerformLayout();
                typeof(MainForm).GetMethod("SizeSettingsWindow",
                    System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)!.Invoke(main, null);
                Check(nameFields.All(field => field.Width > 0 && field.Right <= namesPanel.ClientSize.Width) &&
                    visibilityFields.All(field => field.Right <= namesPanel.ClientSize.Width &&
                        field.Height >= field.GetPreferredSize(System.Drawing.Size.Empty).Height) &&
                    namesPanel.Controls.OfType<Label>().All(label => label.Right <= namesPanel.ClientSize.Width),
                    $"Custom-name settings fit without clipping at {size}pt " +
                    $"(panel={namesPanel.ClientSize}, labels={string.Join("; ", namesPanel.Controls.OfType<Label>().Select(label => label.Bounds))})");
                foreach (var page in new[] { settingsTabs.TabPages[0], namesPage, technicalTabs.TabPages[0], diagnosticsPage })
                {
                    settingsTabs.SelectedIndex = settingsTabs.TabPages.Contains(page)
                        ? settingsTabs.TabPages.IndexOf(page) : 1;
                    technicalTabs.SelectedIndex = technicalTabs.TabPages.Contains(page)
                        ? technicalTabs.TabPages.IndexOf(page) : 0;
                    _ = page.Handle;
                    advanced.PerformLayout();
                    settingsTabs.PerformLayout();
                    technicalTabs.PerformLayout();
                    page.PerformLayout();
                    typeof(MainForm).GetMethod("SizeSettingsWindow",
                        System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)!.Invoke(main, null);
                    Check(settingsVersion.Visible && settingsVersion.Font.Size < advanced.Font.Size &&
                        settingsVersion.Height >= settingsVersion.GetPreferredSize(
                            new System.Drawing.Size(settingsVersion.Width, 0)).Height &&
                        settingsVersion.Bottom == advanced.ClientSize.Height &&
                        settingsTabs.Bottom <= settingsVersion.Top,
                        $"Build version remains readable below every settings tab at {size}pt");
                    var panel = page.Controls.OfType<TableLayoutPanel>().Single();
                    panel.PerformLayout();
                    foreach (var actions in panel.Controls.OfType<TableLayoutPanel>())
                        actions.PerformLayout();
                    Check(panel.Controls.Cast<Control>().All(control =>
                        control.Right <= panel.ClientSize.Width &&
                        (control is not Label && control is not CheckBox ||
                            control.Height >= control.GetPreferredSize(new System.Drawing.Size(control.Width, 0)).Height)) &&
                        panel.Controls.OfType<TableLayoutPanel>().SelectMany(actions => actions.Controls.Cast<Control>())
                            .All(control => control.Right <= control.Parent!.ClientSize.Width &&
                                control.Bottom <= control.Parent.ClientSize.Height &&
                                control.Height >= control.GetPreferredSize(new System.Drawing.Size(control.Width, 0)).Height) &&
                        panel.Top >= page.Padding.Top &&
                        (panel.Bottom <= page.ClientSize.Height - page.Padding.Bottom &&
                            !page.AutoScroll && !page.VerticalScroll.Visible && !page.HorizontalScroll.Visible ||
                            advanced.Height == Screen.FromControl(advanced).WorkingArea.Height &&
                            panel.GetPreferredSize(new System.Drawing.Size(panel.Width, 0)).Height +
                                page.Padding.Vertical > page.ClientSize.Height &&
                            page.AutoScroll && page.VerticalScroll.Visible),
                        $"{page.Text} preferences, descriptions, and actions fit without scrolling at {size}pt " +
                        $"(page={page.ClientSize}, panel={panel.Bounds}, scroll={page.VerticalScroll.Visible}, " +
                        $"settings={advanced.ClientSize}, tabs={settingsTabs.Bounds}, selector={advanced.Controls.OfType<ComboBox>().Single().Bounds}, " +
                        $"area={Screen.FromControl(advanced).WorkingArea}, window={advanced.Size}, measured={typeof(MainForm).GetMethod("SettingsContentHeight", System.Reflection.BindingFlags.Static | System.Reflection.BindingFlags.NonPublic)!.Invoke(null, [settingsTabs, true])}, " +
                        $"controls={string.Join("; ", panel.Controls.Cast<Control>().Select(control => $"{control.Text}: {control.Bounds}, preferred={control.GetPreferredSize(new System.Drawing.Size(control.Width, 0))}"))}, " +
                        $"buttons={string.Join("; ", panel.Controls.OfType<TableLayoutPanel>().SelectMany(actions => actions.Controls.Cast<Control>()).Select(control => $"{control.Text}: {control.Bounds}, parent={control.Parent!.ClientSize}"))})");
                }
                technicalTabs.SelectedTab = diagnosticsPage;
                var diagnosticPage = technicalTabs.SelectedTab!;
                diagnosticPage.PerformLayout();
                var diagnosticPanel = diagnosticPage.Controls.OfType<TableLayoutPanel>().Single();
                diagnosticPanel.PerformLayout();
                Check((!diagnosticPage.VerticalScroll.Visible && !diagnosticPage.HorizontalScroll.Visible ||
                    advanced.Height == Screen.FromControl(advanced).WorkingArea.Height &&
                    diagnosticPanel.GetPreferredSize(new System.Drawing.Size(diagnosticPanel.Width, 0)).Height +
                        diagnosticPage.Padding.Vertical > diagnosticPage.ClientSize.Height &&
                    diagnosticPage.AutoScroll && diagnosticPage.VerticalScroll.Visible) &&
                    diagnosticPanel.Controls.Cast<Control>().All(control =>
                        control.Right <= diagnosticPanel.ClientSize.Width &&
                        control.Bottom <= diagnosticPanel.ClientSize.Height) &&
                    advanced.Width <= Screen.FromControl(advanced).WorkingArea.Width &&
                    advanced.Height <= Screen.FromControl(advanced).WorkingArea.Height,
                    $"Diagnostics controls fit and settings stay within the screen at {size}pt " +
                    $"(window={advanced.Size}, area={Screen.FromControl(advanced).WorkingArea}, " +
                    $"panel={diagnosticPanel.ClientSize}, controls={string.Join("; ", diagnosticPanel.Controls.Cast<Control>().Select(control => control.Bounds))})");
                Check(main.Width >= main.MinimumSize.Width && main.ClientSize.Width >= 440 * main.DeviceDpi / 96d,
                    $"Content sizing preserves the designed minimum window width at {size}pt " +
                    $"(width={main.Width}, minimum={main.MinimumSize}, client={main.ClientSize}, DPI={main.DeviceDpi})");
                Check(mainContent.Bottom <= main.ClientSize.Height || main.VerticalScroll.Visible,
                    $"Fixed main window fits content or allows scrolling at {size}pt");
                Check(mainContent.Controls.Cast<Control>().Where(control => control.Visible).All(control =>
                    control.Right <= mainContent.ClientSize.Width - mainContent.Padding.Right),
                    $"Compact main rows stay within the window width at {size}pt");
                Check(main.ClientSize.Height - mainContent.Bottom <= 1,
                    $"Main window has no unused height below its content at {size}pt");
                foreach (var button in switches)
                {
                    var required = TextRenderer.MeasureText(button.Text, button.Font,
                        new System.Drawing.Size(Math.Max(1, button.Width - button.Padding.Horizontal - 8), int.MaxValue),
                        TextFormatFlags.WordBreak | TextFormatFlags.TextBoxControl | TextFormatFlags.NoPrefix);
                    Check(button.Height >= required.Height + button.Padding.Vertical +
                            (int)Math.Ceiling(28 * main.DeviceDpi / 96d) &&
                        button.Right <= button.Parent!.ClientSize.Width && button.Bottom <= button.Parent.ClientSize.Height,
                        $"Maximum-length custom button names wrap without clipping at {size}pt");
                }
                int compactHeight = main.ClientSize.Height;
                string compactLayout = $"client={main.ClientSize}, content={mainContent.Bounds}, " +
                    $"rows={string.Join(",", mainContent.GetRowHeights())}, inputs={inputPanel.Bounds}, " +
                    $"scroll={main.VerticalScroll.Visible}";
                var setStatus = typeof(MainForm).GetMethod("SetStatus",
                    System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)!;
                setStatus.Invoke(main, ["Downloading and verifying the update. Please wait for this operation to finish."]);
                main.PerformLayout();
                Check((main.ClientSize.Height > compactHeight || main.VerticalScroll.Visible) &&
                    (mainContent.Bottom <= main.ClientSize.Height || main.VerticalScroll.Visible),
                    $"Status messages expand the compact window without clipping at {size}pt");
                setStatus.Invoke(main, [""]);
                main.PerformLayout();
                Check(main.ClientSize.Height == compactHeight,
                    $"Clearing status restores compact height at {size}pt " +
                    $"(before={compactLayout}, after={main.ClientSize}, content={mainContent.Bounds}, " +
                    $"rows={string.Join(",", mainContent.GetRowHeights())}, inputs={inputPanel.Bounds}, scroll={main.VerticalScroll.Visible})");
                foreach (var button in Descendants(main).OfType<Button>().Where(button => button.Visible))
                {
                    using var bitmap = new System.Drawing.Bitmap(button.Width, button.Height);
                    button.DrawToBitmap(bitmap, new System.Drawing.Rectangle(System.Drawing.Point.Empty, bitmap.Size));
                }
                var (dialog, suppress) = main.CreateInputConfirmation(
                    "Samsung Odyssey OLED G9 - a long monitor description", 0, 15);
                using (dialog)
                {
                    // Create handles and lay out without showing the dialog or discovering monitors.
                    _ = dialog.Handle;
                    dialog.PerformAutoScale();
                    dialog.PerformLayout();
                    var content = (TableLayoutPanel)dialog.Controls[0];
                    content.PerformLayout();
                    var warning = (Label)content.GetControlFromPosition(0, 1)!;
                    var heading = (Label)content.GetControlFromPosition(0, 0)!;
                    Check(heading.Text == $"Switch to {labels[0]}?" && !heading.UseMnemonic &&
                        heading.Height >= heading.GetPreferredSize(new System.Drawing.Size(heading.Width, 0)).Height &&
                        heading.Right <= content.ClientSize.Width && heading.Bottom <= warning.Top,
                        $"Confirmation uses the saved name and wraps without overlap at {size}pt " +
                        $"(text={heading.Text}, heading={heading.Bounds}, preferred={heading.GetPreferredSize(new System.Drawing.Size(heading.Width, 0))}, " +
                        $"content={content.ClientSize}, warning={warning.Bounds})");
                    Check(warning.Height >= warning.GetPreferredSize(new System.Drawing.Size(warning.Width, 0)).Height,
                        $"Full confirmation warning fits at {size}pt");
                    Check(warning.Bottom <= suppress.Top,
                        $"Confirmation warning does not overlap preference at {size}pt");
                    Check(content.Bottom <= dialog.ClientSize.Height,
                        $"All confirmation rows fit inside the dialog at {size}pt");
                    Check(dialog.AcceptButton is Button button && button.Text == "Cancel",
                        $"Cancel remains default at {size}pt");
                }
            }
            finally
            {
                main.Font = originalFont;
                advanced.Font = originalFont;
            }
        }
        using (var errorFont = new System.Drawing.Font(main.Font.FontFamily, 18))
        {
            main.Font = errorFont;
            main.ReportError(new IOException("Detailed local failure"), ErrorContext.Monitor,
                "Visual regression", showDialog: false);
            main.PerformLayout();
            var errorLabel = (Label)typeof(MainForm).GetField("errorStatus",
                System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)!.GetValue(main)!;
            Check(errorLabel.Right <= errorLabel.Parent!.ClientSize.Width &&
                errorLabel.Height >= errorLabel.GetPreferredSize(new System.Drawing.Size(errorLabel.Width, 0)).Height &&
                main.Height <= Screen.FromControl(main).WorkingArea.Height &&
                (main.Controls.OfType<TableLayoutPanel>().Single().Bottom <= main.ClientSize.Height ||
                    main.VerticalScroll.Visible),
                "Friendly error panel wraps without clipping and the main window scrolls within the display at large fonts");
            main.Font = originalFont;
        }
    }
    catch (Exception error) { layoutError = error; }
    finally { if (Directory.Exists(placementDirectory)) Directory.Delete(placementDirectory, recursive: true); }
});
layoutThread.SetApartmentState(ApartmentState.STA);
layoutThread.Start();
layoutThread.Join();
if (layoutError is not null)
    throw new Exception("Font scaling regression failed.", layoutError);
Console.WriteLine($"PASS: {assertions} hardware-free assertions. No monitor API calls or writes.");

internal sealed class ArchiveHandler(byte[] bytes) : HttpMessageHandler
{
    protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        return Task.FromResult(new HttpResponseMessage(System.Net.HttpStatusCode.OK)
        {
            Content = new ByteArrayContent(bytes)
        });
    }
}

internal sealed class ManualTimeProvider(DateTimeOffset now) : TimeProvider
{
    private DateTimeOffset current = now;
    public override DateTimeOffset GetUtcNow() => current;
    internal void Advance(TimeSpan elapsed) => current += elapsed;
}

internal sealed class CallbackReleaseHandler(
    Func<HttpRequestMessage, CancellationToken, HttpResponseMessage> respond) : HttpMessageHandler
{
    internal int Requests;
    protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
    {
        Requests++;
        return Task.FromResult(respond(request, cancellationToken));
    }
}

internal sealed class FakeMonitor : IMonitorConnection
{
    public string Description => "Test monitor";
    internal int Writes, Reads;
    internal uint LastValue;
    internal bool Fail;
    internal string Capabilities = "";
    public uint ReadInput() { Reads++; return LastValue; }
    public string ReadCapabilities() { Reads++; return Capabilities; }
    public void WriteInput(uint value)
    {
        Writes++;
        if (Fail)
            throw new InvalidOperationException("Simulated disconnected control path.");
        LastValue = value;
    }

    public void Dispose() { }
}

internal sealed class ScriptedInputMonitor : IMonitorConnection
{
    public string Description => "Scripted monitor";
    internal uint CurrentValue;
    internal int Reads, Writes, ReadFailuresRemaining, CapabilityReads, CapabilityFailuresRemaining;
    internal bool FailWrite, IgnoreWrite, LoseReadsAfterWrite;
    internal string Capabilities = "(vcp(60(05 06 0F)))";
    internal Action? BeforeWrite, AfterRead;
    public uint ReadInput()
    {
        Reads++;
        if (ReadFailuresRemaining-- > 0 || LoseReadsAfterWrite && Writes > 0)
            throw new System.ComponentModel.Win32Exception(31, "Simulated read failure");
        AfterRead?.Invoke();
        return CurrentValue;
    }
    public string ReadCapabilities()
    {
        CapabilityReads++;
        if (CapabilityFailuresRemaining-- > 0)
            throw new System.ComponentModel.Win32Exception(31, "Simulated capability failure");
        return Capabilities;
    }
    public void WriteInput(uint value)
    {
        BeforeWrite?.Invoke();
        Writes++;
        if (FailWrite)
            throw new System.ComponentModel.Win32Exception(31, "Simulated lost write response");
        if (!IgnoreWrite)
            CurrentValue = value;
    }
    public void Dispose() { }
}
