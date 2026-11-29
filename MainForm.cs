using System.ComponentModel;
using System.Drawing.Drawing2D;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Text.Json;

namespace ConnectedDisplayInputSelector;

internal sealed class MainForm : Form
{
    internal const string AppName = "Connected Display Input Selector";
    internal static readonly Color Canvas = Color.FromArgb(245, 248, 252);
    internal static readonly Color Ink = Color.FromArgb(18, 39, 68);
    internal static readonly Color Accent = Color.FromArgb(30, 82, 190);
    private static readonly Color Outline = Color.FromArgb(194, 205, 222);
    private readonly ComboBox monitors = new()
    {
        DropDownStyle = ComboBoxStyle.DropDownList, Dock = DockStyle.Fill,
        AccessibleName = "Monitor", DropDownWidth = 650, BackColor = Color.White, ForeColor = Ink,
        FlatStyle = FlatStyle.Standard
    };
    private readonly Button refresh = MakeButton("Refresh");
    private readonly Button saveDefault = MakeButton("Save selected monitor as default");
    private readonly MenuStrip menuBar = new() { Dock = DockStyle.Top };
    private readonly ToolStripMenuItem settingsMenu = new("&Settings");
    private readonly CheckBox runAtStartup = new() { Text = "Run at Windows startup", AutoSize = true };
    private readonly ToolStripMenuItem settingsUpdate = new("Check for updates...");
    private readonly TabControl settingsTabs = new()
    {
        Dock = DockStyle.Fill, Padding = new Point(14, 7), AccessibleName = "Settings sections"
    };
    private readonly Label settingsVersion = new()
    {
        AutoSize = true, Dock = DockStyle.Bottom, Padding = new Padding(12, 6, 12, 6),
        ForeColor = Color.FromArgb(90, 103, 122), AccessibleName = "Build version"
    };
    private readonly ToolTip buttonHelp = new() { AutoPopDelay = 15000 };
    private bool settingsReady;
    private bool sizingSettings;
    private readonly Button diagnostics = MakeButton("Read monitor diagnostics");
    private readonly Button clearDefault = MakeButton("Clear default monitor");
    private readonly CheckBox confirmSwitch = new()
    {
        Text = "Ask before switching inputs", AutoSize = true, Checked = true
    };
    private readonly Label status = new()
    {
        AutoSize = true, Visible = false, ForeColor = Color.FromArgb(90, 103, 122)
    };
    private readonly Label errorStatus = new()
    {
        AutoSize = true, Dock = DockStyle.Top, ForeColor = Color.FromArgb(150, 45, 35),
        AccessibleName = "Latest application error"
    };
    private readonly TableLayoutPanel errorPanel = new()
    {
        AutoSize = true, Dock = DockStyle.Top, ColumnCount = 1, Visible = false
    };
    private readonly Label defaultLabel = new() { AutoSize = true, ForeColor = Color.FromArgb(90, 103, 122) };
    private readonly Label settingsMonitor = new() { AutoSize = true, Dock = DockStyle.Fill };
    private readonly Label diagnosticSummary = new() { AutoSize = true };
    private readonly TextBox log = new()
    {
        Multiline = true, ReadOnly = true, ScrollBars = ScrollBars.Both,
        WordWrap = false, Dock = DockStyle.Fill, AccessibleName = "Diagnostic log",
        Font = new Font("Consolas", 9), BackColor = Color.White
    };
    private string[] inputNames = ["DisplayPort", "HDMI", "Micro HDMI"];
    private string[] displayNames = ["DisplayPort", "HDMI", "Micro HDMI"];
    private readonly TextBox[] nameFields = new TextBox[3];
    private bool[] visibleInputs = [true, true, true];
    private readonly CheckBox[] visibilityFields = new CheckBox[3];
    private readonly Label allInputsHidden = new()
    {
        Text = "All inputs are hidden. Open Settings > Advanced > Manual inputs to show them again.",
        AutoSize = true, Dock = DockStyle.Fill, Visible = false
    };
    private readonly TextBox[] values = new TextBox[3];
    private Button[] switches = new Button[3];
    private ToolStripMenuItem[] trayInputs = new ToolStripMenuItem[3];
    private TableLayoutPanel mainInputs = null!;
    private readonly DataGridView profileGrid = new()
    {
        Dock = DockStyle.Top, Height = 180, AutoSizeColumnsMode = DataGridViewAutoSizeColumnsMode.Fill,
        AllowUserToAddRows = true, AllowUserToDeleteRows = true, RowHeadersVisible = true,
        AccessibleName = "Selected monitor input configuration",
        BackgroundColor = Color.White, BorderStyle = BorderStyle.FixedSingle,
        GridColor = Outline, EnableHeadersVisualStyles = false
    };
    private readonly Label profileExplanation = new() { AutoSize = true, Dock = DockStyle.Fill };
    private readonly TextBox inquiryResult = new()
    {
        Multiline = true, ReadOnly = true, ScrollBars = ScrollBars.Vertical, Height = 80,
        Dock = DockStyle.Fill, Visible = false, AccessibleName = "Monitor inquiry results"
    };
    private readonly ComboBox settingsMonitorChoice = new()
    {
        Dock = DockStyle.Top, DropDownStyle = ComboBoxStyle.DropDownList, AccessibleName = "Monitor to configure"
    };
    private bool syncingSettingsMonitor, presentingSetup;
    private readonly CheckBox detailedLogging = new()
    {
        Text = "Log detailed monitor communications (off by default)",
        AutoSize = true, Dock = DockStyle.Top, AccessibleName = "Detailed monitor communication logging"
    };
    private readonly Label loggingStatus = new()
    {
        AutoSize = true, Dock = DockStyle.Fill, Margin = new Padding(3, 0, 3, 0)
    };
    private readonly Button openLogFolder = MakeButton("Open communication log folder");
    private readonly MonitorCommunicationLog communicationLog;
    private Exception? reportedLogFailure;
    private readonly CheckBox reviewInputs = new()
    {
        Text = "I have reviewed these input names and values for this monitor.",
        AutoSize = true, Dock = DockStyle.Top, AccessibleName = "Confirm monitor input review"
    };
    private Dictionary<string, MonitorProfile> profiles = new(StringComparer.OrdinalIgnoreCase);
    private MonitorProfile? activeProfile;
    private MonitorProfile? legacyProfile;
    private NativeMonitor? profileMonitor;
    private string? profileIdentity;
    private bool profileStoreAvailable = true;
    private bool preferencesStoreAvailable = true;
    private bool profileEditorReady;
    private bool defaultSetupPending;
    private readonly Dictionary<NativeMonitor, MonitorProfile> connectionProfiles = [];
    private DdcControlDatabase? modelDatabase;
    private bool databaseAttempted;
    private string databaseStatus = "The database loads when Windows identifies a connected monitor.";
    private readonly ComboBox modelProfileChoice = new()
    {
        Dock = DockStyle.Fill, DropDownStyle = ComboBoxStyle.DropDownList, AccessibleName = "Monitor model profile"
    };
    private readonly Label modelProfileStatus = new() { AutoSize = true, Dock = DockStyle.Fill };
    private readonly Button applyModelProfile = MakeButton("Use selected profile");
    private readonly Button configureManually = MakeButton("Set up inputs manually...");
    private readonly Button browseModels = MakeButton("Browse by manufacturer and model...");
    private readonly Button retryDatabase = MakeButton("Retry database download");
    private readonly Button exportSettings = MakeButton("Export settings backup...");
    private readonly TabPage manualInputsTab = new("Manual inputs") { BackColor = Canvas, Padding = new Padding(12) };
    private readonly TabPage modelProfilesTab = new("Model profiles") { BackColor = Canvas, Padding = new Padding(12) };
    private readonly TabPage diagnosticTab = new("Diagnostics") { BackColor = Canvas, Padding = new Padding(12) };
    private readonly TabControl advancedTabs = new()
    {
        Dock = DockStyle.Fill, Padding = new Point(14, 7), AccessibleName = "Advanced settings sections"
    };
    private readonly Func<IMonitorConnection, Func<bool>, CancellationToken, Task<MonitorInputInquiry>> queryInputs;
    private readonly Func<InputTestDialog, Form, DialogResult> showInputTests;
    private readonly Action<IMonitorConnection, uint> sendInput;
    private readonly Func<IMonitorConnection, uint> readInput;
    private readonly Func<NativeMonitor, int, uint, uint, Task<(DialogResult Result, bool SuppressFuture)>>? confirmSwitchedInput;
    private Form? postSwitchConfirmation;
    private readonly Func<NativeMonitor, MonitorModelRecommendation, Task<bool?>>? showModelRecommendation;
    private Dictionary<string, MonitorProfile?> modelChoices = new(StringComparer.OrdinalIgnoreCase);
    private bool modelChoicesStoreAvailable = true;
    private bool presentingModelRecommendation;
    private string ProfilesPath => Path.Combine(SettingsDirectory, "monitor-profiles.json");
    private string CustomModelsPath => Path.Combine(SettingsDirectory, MonitorModelLibrary.FileName);
    private string ModelChoicesPath => Path.Combine(SettingsDirectory, MonitorModelLibrary.ChoicesFileName);
    private readonly ToolStripMenuItem trayAllInputsHidden = new("All inputs hidden - Advanced > Manual inputs")
    {
        Enabled = false, Visible = false
    };
    private readonly ToolStripMenuItem trayMonitor = new("Discovering monitors...") { Enabled = false };
    private readonly CancellationTokenSource updateCancellation = new();
    private readonly NotifyIcon tray = new();
    private readonly ContextMenuStrip trayMenu = new();
    private readonly System.Windows.Forms.Timer refreshTimer = new() { Interval = 650 };
    private readonly System.Windows.Forms.Timer updateTimer = new() { Interval = 60_000 };
    private readonly UpdateCheckSchedule updateSchedule;
    private readonly Func<ReleaseUpdater> createUpdater;
    private bool checkingForUpdates;
    private readonly Form advanced = new();
    private MonitorInventory? inventory;
    private Preferences preferences = new();
    private bool busy;
    private bool confirming;
    private bool stale = true;
    private bool refreshPending;
    private bool exiting;
    private bool closeWhenIdle;
    private bool initialized;
    private bool resourcesDisposed;
    private bool explainedTray;
    private bool startInTray;
    private bool initializationQueued;
    private readonly bool useWebUi;
    private WebUiHost? webUi;
    private bool webUiReady;
    private bool webInitializationFailed;
    private int webStateGeneration;
    private int webProfileRevision;
    private int webProfileMonitorRevision;
    private string webError = "";
    private int webConfirmationId;
    private WebSwitchConfirmation? webConfirmation;
    private TaskCompletionSource<(DialogResult Result, bool SuppressFuture)>? webConfirmationResult;
    private readonly TaskCompletionSource<bool> webReadyResult = new(TaskCreationOptions.RunContinuationsAsynchronously);
    private int webUpdateConfirmationId;
    private WebUpdateConfirmation? webUpdateConfirmation;
    private TaskCompletionSource<bool>? webUpdateConfirmationResult;
    private WebInputTestController? webInputTests;
    private int webInputTestId;
    private bool webInputTestsStopping;
    private WebModelDialog? webModelDialog;
    private TaskCompletionSource<MonitorModelEntry?>? webModelDialogResult;
    private Action? webModelDialogDeclined;
    private MonitorModelEntry[] webModelEntries = [];
    private MonitorProfile? webCustomModelMapping;
    private int webModelDialogId;
    private int webNavigationRevision;
    private string webSettingsTab = "general";
    private int? webPendingSettingsTab;
    private readonly string windowPositionPath;
    private WindowLocation? normalLocation;
    private bool placementLoaded;
    private bool positioningWindow;
    private bool hasUserPlacement;
    private int displayGeneration;
    private string SettingsDirectory { get; }
    private string SettingsPath => Path.Combine(SettingsDirectory, "inputs.json");
    private string PreferencesPath => Path.Combine(SettingsDirectory, "preferences.json");
    private string InputNamesPath => Path.Combine(SettingsDirectory, "input-names.json");
    private string InputVisibilityPath => Path.Combine(SettingsDirectory, "input-visibility.json");
    private NativeMonitor? SelectedMonitor => !stale ? monitors.SelectedItem as NativeMonitor : null;
    private Form SettingsOwner => useWebUi && !webInitializationFailed ? this : advanced;
    internal event EventHandler? InitializationCompleted;

    internal MainForm(bool startInTray = false, TimeProvider? clock = null,
        Func<ReleaseUpdater>? updaterFactory = null, string? windowPositionPath = null,
        string? settingsDirectory = null,
        Func<IMonitorConnection, Func<bool>, CancellationToken, Task<MonitorInputInquiry>>? queryInputs = null,
        Func<InputTestDialog, Form, DialogResult>? showInputTests = null, bool useWebUi = false,
        Action<IMonitorConnection, uint>? sendInput = null,
        Func<NativeMonitor, MonitorModelRecommendation, Task<bool?>>? showModelRecommendation = null,
        Func<IMonitorConnection, uint>? readInput = null,
        Func<NativeMonitor, int, uint, uint, Task<(DialogResult Result, bool SuppressFuture)>>? confirmSwitchedInput = null)
    {
        this.startInTray = startInTray;
        this.queryInputs = queryInputs ?? ((monitor, current, cancellation) =>
            InputTesting.QueryAsync(monitor, current, cancellation));
        this.showInputTests = showInputTests ?? ((dialog, owner) => dialog.ShowDialog(owner));
        this.sendInput = sendInput ?? InputSwitch.Send;
        this.readInput = readInput ?? (monitor => monitor.ReadInput());
        this.confirmSwitchedInput = confirmSwitchedInput;
        this.showModelRecommendation = showModelRecommendation;
        this.useWebUi = useWebUi;
        SettingsDirectory = settingsDirectory ?? AppPaths.SettingsDirectory(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData));
        string logRoot = settingsDirectory ?? Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), AppPaths.DirectoryName);
        communicationLog = new MonitorCommunicationLog(Path.Combine(logRoot, "diagnostics", "monitor-communications.jsonl"));
        this.windowPositionPath = windowPositionPath ?? Path.Combine(SettingsDirectory, "window-position.json");
        updateSchedule = new UpdateCheckSchedule(clock ?? TimeProvider.System);
        createUpdater = updaterFactory ?? (() => new ReleaseUpdater());
        Text = AppName;
        StartPosition = FormStartPosition.Manual;
        AutoScaleMode = AutoScaleMode.Dpi;
        Font = new Font("Segoe UI", 9);
        BackColor = Canvas;
        ForeColor = Ink;
        ClientSize = new Size(440, 1);
        MinimumSize = SizeFromClientSize(ClientSize);
        FormBorderStyle = FormBorderStyle.FixedSingle;
        MaximizeBox = false;
        AutoSize = true;
        AutoSizeMode = AutoSizeMode.GrowAndShrink;
        using var iconStream = Assembly.GetExecutingAssembly()
            .GetManifestResourceStream("ConnectedDisplayInputSelector.assets.monitor.ico")
            ?? throw new InvalidOperationException("The monitor icon resource is missing.");
        using var sourceIcon = new Icon(iconStream);
        Icon = (Icon)sourceIcon.Clone();

        BuildMainWindow();
        BuildAdvancedWindow();
        BuildTray();
        ApplyInputNames(InputDisplayNames.Resolve(null));
        ApplySettings(InputSettings.Resolve(null));
        monitors.SelectedIndexChanged += (_, _) =>
        {
            if (resourcesDisposed)
                return;
            UpdateControls();
            if (!busy && !stale)
            {
                SetSelectionStatus();
                PrepareMonitorProfile();
            }
        };
        refresh.Click += (_, _) => QueueRefresh("Manual refresh");
        saveDefault.Click += (_, _) => SaveDefault();
        clearDefault.Click += (_, _) => SaveDefault(clear: true);
        diagnostics.Click += async (_, _) => await DiagnosticsAsync();
        confirmSwitch.CheckedChanged += (_, _) => SaveConfirmationPreference();
        detailedLogging.CheckedChanged += (_, _) => SaveLoggingPreference();
        openLogFolder.Click += (_, _) => OpenLogFolder();
        runAtStartup.Click += (_, _) => ApplyStartupSetting();
        refreshTimer.Tick += async (_, _) =>
        {
            if (busy || confirming || exiting)
                return;
            refreshTimer.Stop();
            refreshPending = false;
            await RefreshAsync();
        };
        updateTimer.Tick += async (_, _) => await CheckForUpdatesIfDueAsync();
        Resize += (_, _) =>
        {
            if (WindowState == FormWindowState.Minimized)
                Hide();
        };
        ResizeEnd += (_, _) => SaveWindowPosition();
        VisibleChanged += (_, _) =>
        {
            if (!Visible)
            {
                SaveWindowPosition();
                CancelWebConfirmation();
                CancelWebUpdateConfirmation();
                StopWebInputTests();
            }
        };
        FormClosing += (_, e) =>
        {
            SaveWindowPosition();
            if (!exiting)
            {
                e.Cancel = true;
                advanced.Hide();
                Hide();
                if (!explainedTray)
                {
                    explainedTray = true;
                    tray.ShowBalloonTip(4000, AppName + " is still running",
                        "Right-click the monitor icon to switch inputs or Quit. Double-click it for Settings.", ToolTipIcon.Info);
                }

            }
            else if (busy || confirming)
            {
                e.Cancel = true;
                closeWhenIdle = true;
                SetStatus("Waiting for the current operation before exiting...");
            }
        };
        Layout += (_, _) =>
        {
            SetScaledMinimumSize();
            RestoreWindowPosition();
        };
        status.TextChanged += (_, _) => PublishWebState();
        allInputsHidden.TextChanged += (_, _) => PublishWebState();
        errorStatus.TextChanged += (_, _) => PublishWebState();
        errorPanel.VisibleChanged += (_, _) => PublishWebState();
        UpdateControls();
    }

    internal static Button MakeButton(string text, bool primary = false) => new()
    {
        Text = text, AccessibleName = text.Replace("&", ""), AutoSize = true, FlatStyle = FlatStyle.Flat,
        BackColor = primary ? Accent : Color.White, ForeColor = primary ? Color.White : Ink,
        Padding = primary ? new Padding(8, 3, 8, 3) : new Padding(12, 5, 12, 5), Cursor = Cursors.Hand,
        FlatAppearance =
        {
            BorderSize = 1, BorderColor = primary ? Accent : Outline,
            MouseOverBackColor = primary ? Color.FromArgb(22, 64, 151) : Color.FromArgb(232, 239, 250),
            MouseDownBackColor = primary ? Color.FromArgb(15, 48, 119) : Color.FromArgb(218, 229, 246)
        }
    };

    private void OpenLogFolder()
    {
        try
        {
            using var process = System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(
                Path.GetDirectoryName(communicationLog.FilePath)!) { UseShellExecute = true });
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or
            System.ComponentModel.Win32Exception or InvalidOperationException)
        {
            ReportSettingsFailure(error);
        }
    }

    private void ApplyStartupSetting()
    {
        try
        {
            StartupRegistration.SetEnabled(runAtStartup.Checked);
            RefreshStartupSetting();
            Append(runAtStartup.Checked ? "Enabled Windows startup in the system tray."
                : "Disabled Windows startup.");
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or
            System.Security.SecurityException or InvalidOperationException)
        {
            runAtStartup.Checked = !runAtStartup.Checked;
            ReportSettingsFailure(error);
        }
    }

    private static TableLayoutPanel MakeSettingsActions()
    {
        var panel = new TableLayoutPanel
        {
            AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink, Dock = DockStyle.Top, ColumnCount = 2,
            Margin = new Padding(0, 10, 0, 0)
        };
        panel.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 45));
        panel.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 55));
        panel.Layout += (_, _) =>
        {
            foreach (Control control in panel.Controls)
            {
                float fraction = panel.GetColumn(control) == 0 ? 0.45f : 0.55f;
                int minimumWidth = control is Button ? control.Padding.Horizontal + 8 : 1;
                control.MaximumSize = new Size(
                    Math.Max(minimumWidth, (int)(panel.ClientSize.Width * fraction) - control.Margin.Horizontal), 0);
            }
        };
        return panel;
    }

    private void DescribeButton(Button button, string description)
    {
        button.AccessibleDescription = description;
        buttonHelp.SetToolTip(button, description);
    }

    private void AddSettingsAction(TableLayoutPanel panel, Button button, string description)
    {
        DescribeButton(button, description);
        int row = panel.RowCount++;
        panel.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        button.Dock = DockStyle.Top;
        panel.Controls.Add(button, 0, row);
        panel.Controls.Add(new Label
        {
            Text = description, AutoSize = true, Dock = DockStyle.Top,
            ForeColor = status.ForeColor, Margin = new Padding(10, 6, 3, 6)
        }, 1, row);
    }

    protected override void OnLoad(EventArgs e)
    {
        base.OnLoad(e);
        SetScaledMinimumSize();
        if (!placementLoaded)
        {
            try
            {
                if (File.Exists(windowPositionPath))
                {
                    normalLocation = JsonSerializer.Deserialize<WindowLocation>(File.ReadAllText(windowPositionPath))
                        ?? throw new InvalidOperationException("Saved main-window position is empty.");
                    hasUserPlacement = true;
                }
            }
            catch (Exception error) when (error is IOException or UnauthorizedAccessException or
                JsonException or InvalidOperationException)
            {
                ReportSettingsFailure(error);
            }
            placementLoaded = true;
        }
        RestoreWindowPosition();
    }

    protected override void OnShown(EventArgs e)
    {
        base.OnShown(e);
        RestoreWindowPosition();
        if (useWebUi && webUi is null)
            _ = InitializeWebUiAsync();
    }

    private async Task InitializeWebUiAsync()
    {
        var host = new WebUiHost { Dock = DockStyle.Fill, Visible = false };
        webUi = host;
        host.CommandReceived += HandleWebCommand;
        host.Failed += error => RestoreNativeUi(error);
        Controls.Add(host);
        try
        {
            await host.InitializeAsync(Path.Combine(SettingsDirectory, "webview2"));
        }
        catch (ObjectDisposedException) when (host.IsDisposed)
        {
        }
        catch (Exception error) when (error is InvalidOperationException or IOException or
            UnauthorizedAccessException or System.Runtime.InteropServices.COMException or
            Microsoft.Web.WebView2.Core.WebView2RuntimeNotFoundException)
        {
            RestoreNativeUi(error);
        }
    }

    private void RestoreNativeUi(Exception error)
    {
        if (resourcesDisposed)
            return;
        CancelWebConfirmation();
        CancelWebUpdateConfirmation();
        StopWebInputTests();
        webReadyResult.TrySetResult(false);
        webUiReady = false;
        webInitializationFailed = true;
        if (webUi is not null)
        {
            Controls.Remove(webUi);
            webUi.Dispose();
            webUi = null;
        }
        Controls.OfType<TableLayoutPanel>().Single().Visible = true;
        menuBar.Visible = true;
        AutoSize = true;
        ReportError(error, ErrorContext.Settings, "Web interface failed", showDialog: false);
        if (webPendingSettingsTab is int pendingTab)
        {
            webPendingSettingsTab = null;
            ShowSettings(pendingTab == 0 ? null : advancedTabs.TabPages[pendingTab - 1]);
        }
        PresentMonitorSetup();
    }

    private async void HandleWebCommand(WebUiCommand command)
    {
        if (resourcesDisposed || exiting)
            return;
        try
        {
            if (command.Kind == WebUiCommandKind.Ready)
            {
                if (!webUiReady && webUi is not null)
                {
                    webUiReady = true;
                    Controls.OfType<TableLayoutPanel>().Single().Visible = false;
                    menuBar.Visible = false;
                    AutoSize = false;
                    ClientSize = new Size((int)Math.Ceiling(440 * DeviceDpi / 96d),
                        (int)Math.Ceiling(490 * DeviceDpi / 96d));
                    webUi.Visible = true;
                    webUi.BringToFront();
                    webReadyResult.TrySetResult(true);
                }
                webPendingSettingsTab = null;
                PublishWebState();
                PresentMonitorSetup();
                return;
            }
            if (command.Generation is int generation && generation != webStateGeneration)
                throw new InvalidOperationException("The display list changed. Please select an action again.");
            switch (command.Kind)
            {
                case WebUiCommandKind.Refresh:
                    if (!refresh.Enabled)
                        throw new InvalidOperationException("Refresh is unavailable while an operation is in progress.");
                    QueueRefresh("Manual refresh");
                    break;
                case WebUiCommandKind.SelectMonitor:
                    if (!monitors.Enabled || command.Index is not int monitorIndex || monitorIndex >= monitors.Items.Count)
                        throw new InvalidOperationException("The selected monitor is unavailable.");
                    monitors.SelectedIndex = monitorIndex;
                    break;
                case WebUiCommandKind.SwitchInput:
                    if (command.Index is not int inputIndex || inputIndex >= switches.Length || !switches[inputIndex].Enabled)
                        throw new InvalidOperationException("The selected input is unavailable.");
                    await SwitchAsync(inputIndex);
                    break;
                case WebUiCommandKind.SetStartup:
                    if (!runAtStartup.Enabled || command.Checked is not bool startup)
                        throw new InvalidOperationException("Startup settings are unavailable.");
                    if (runAtStartup.Checked != startup)
                    {
                        runAtStartup.Checked = startup;
                        ApplyStartupSetting();
                    }
                    PublishWebState();
                    break;
                case WebUiCommandKind.SetConfirmation:
                    if (!confirmSwitch.Enabled || !preferencesStoreAvailable || command.Checked is not bool confirmation)
                        throw new InvalidOperationException("Confirmation settings are unavailable.");
                    confirmSwitch.Checked = confirmation;
                    PublishWebState();
                    break;
                case WebUiCommandKind.SetLogging:
                    if (!detailedLogging.Enabled || command.Checked is not bool logging)
                        throw new InvalidOperationException("Logging settings are unavailable.");
                    detailedLogging.Checked = logging;
                    PublishWebState();
                    break;
                case WebUiCommandKind.SaveDefault:
                    if (!saveDefault.Enabled)
                        throw new InvalidOperationException("The selected monitor cannot be saved as default.");
                    SaveDefault();
                    break;
                case WebUiCommandKind.ClearDefault:
                    if (!clearDefault.Enabled)
                        throw new InvalidOperationException("There is no default monitor to clear.");
                    SaveDefault(clear: true);
                    break;
                case WebUiCommandKind.ReadDiagnostics:
                    if (!diagnostics.Enabled)
                        throw new InvalidOperationException("Select a monitor before reading diagnostics.");
                    await DiagnosticsAsync();
                    break;
                case WebUiCommandKind.CheckUpdates:
                    if (!settingsUpdate.Enabled)
                        throw new InvalidOperationException("An update check is unavailable right now.");
                    await CheckForUpdatesAsync(manual: true);
                    break;
                case WebUiCommandKind.OpenLogFolder:
                    if (!openLogFolder.Enabled)
                        throw new InvalidOperationException("The communication log folder is unavailable.");
                    OpenLogFolder();
                    break;
                case WebUiCommandKind.DismissError:
                    webError = "";
                    errorPanel.Visible = false;
                    PublishWebState();
                    break;
                case WebUiCommandKind.SaveInputs:
                    ApplyWebInputDraft(command, requireReview: true);
                    SaveMonitorProfile();
                    break;
                case WebUiCommandKind.QueryInputs:
                    ApplyWebInputDraft(command, requireReview: false);
                    await QueryAndValidateInputsAsync();
                    break;
                case WebUiCommandKind.StartInputTests:
                case WebUiCommandKind.ResumeInputTests:
                    ApplyWebInputDraft(command, requireReview: false);
                    await QueryAndValidateInputsAsync(resume: command.Kind == WebUiCommandKind.ResumeInputTests);
                    break;
                case WebUiCommandKind.ExportSettings:
                    if (!exportSettings.Enabled)
                        throw new InvalidOperationException("Settings backup is unavailable right now.");
                    ExportSettingsBackup();
                    break;
                case WebUiCommandKind.BrowseModels:
                    if (!browseModels.Enabled)
                        throw new InvalidOperationException("Model browsing is unavailable right now.");
                    await BrowseMonitorModelsAsync();
                    break;
                case WebUiCommandKind.SaveCustomModel:
                    ApplyWebInputDraft(command, requireReview: true);
                    await SaveCustomModelAsync();
                    break;
                case WebUiCommandKind.ChooseLibraryModel:
                    if (webModelDialog is not { Naming: false } choosing || command.RequestId != choosing.Id ||
                        command.Index is not int modelIndex || modelIndex >= webModelEntries.Length)
                        throw new InvalidOperationException("The model selection is no longer active.");
                    webModelDialogResult?.TrySetResult(webModelEntries[modelIndex]);
                    break;
                case WebUiCommandKind.NameLibraryModel:
                    if (webModelDialog is not { Naming: true } naming || command.RequestId != naming.Id ||
                        webCustomModelMapping is null)
                        throw new InvalidOperationException("The custom model form is no longer active.");
                    var named = new MonitorModelEntry(command.Manufacturer ?? "", command.Model ?? "", webCustomModelMapping);
                    MonitorModelLibrary.Validate(named);
                    webModelDialogResult?.TrySetResult(named);
                    break;
                case WebUiCommandKind.CancelModelDialog:
                    if (webModelDialog is null || command.RequestId != webModelDialog.Id)
                        throw new InvalidOperationException("The model form is no longer active.");
                    webModelDialogDeclined?.Invoke();
                    webModelDialogResult?.TrySetResult(null);
                    break;
                case WebUiCommandKind.ApplyModelProfile:
                    if (!modelProfileChoice.Enabled || command.Index is not int profileIndex ||
                        profileIndex >= modelProfileChoice.Items.Count)
                        throw new InvalidOperationException("The model profile is unavailable.");
                    modelProfileChoice.SelectedIndex = profileIndex;
                    var chosenProfile = (DdcControlProfile)modelProfileChoice.SelectedItem!;
                    bool overwriteApproved = false;
                    if (activeProfile?.Configured == true)
                    {
                        var approval = await ShowWebModelDialogAsync(
                            [new MonitorModelEntry(chosenProfile.Id[..3], chosenProfile.Name, chosenProfile.Profile)], null);
                        if (approval is null)
                            break;
                        overwriteApproved = true;
                    }
                    if (SelectedMonitor is { } chosenMonitor)
                        ApplyModelMapping(chosenMonitor, chosenProfile.Profile, overwriteApproved);
                    break;
                case WebUiCommandKind.RetryModelDatabase:
                    if (!retryDatabase.Enabled)
                        throw new InvalidOperationException("The database retry is unavailable.");
                    await RetryModelDatabaseAsync();
                    break;
                case WebUiCommandKind.SendInputTest:
                    var testing = RequireWebInputTests(command);
                    try
                    {
                        if (testing.Sequential)
                        {
                            if (testing.ActiveIndex >= 0 && testing.ActiveIndex != command.Index)
                                throw new InvalidOperationException("This input is no longer selected for testing.");
                            await testing.RunSequenceAsync(command.Checked == true);
                        }
                        else
                            await testing.RunAsync(command.Index ?? -1, command.Checked == true);
                    }
                    finally
                    {
                        if (webInputTests == testing && webInputTestsStopping)
                            FinishWebInputTests();
                    }
                    break;
                case WebUiCommandKind.ObserveInputTest:
                    var observing = RequireWebInputTests(command);
                    if (observing.Sequential && observing.ActiveIndex != command.Index)
                        throw new InvalidOperationException("This input is no longer awaiting observation.");
                    observing.Observe(command.Index ?? -1, command.Accepted == true,
                        command.Observation ?? "");
                    if (observing.Sequential)
                        await observing.RunSequenceAsync(true);
                    break;
                case WebUiCommandKind.SkipInputTest:
                    await RequireWebInputTests(command).SkipAsync(command.Index ?? -1);
                    break;
                case WebUiCommandKind.ApplyInputTests:
                    var proposal = RequireWebInputTests(command).Propose(command.Checked == true);
                    var monitor = profileMonitor;
                    var identity = profileIdentity;
                    FinishWebInputTests();
                    RenderMonitorProfile(proposal, identity, monitor);
                    SetStatus("Test proposal loaded. Review it, then save; previous settings remain unchanged.");
                    break;
                case WebUiCommandKind.StopInputTests:
                    RequireWebInputTests(command);
                    StopWebInputTests();
                    break;
                case WebUiCommandKind.RestoreInputs:
                    if (!profileGrid.Enabled || profileIdentity is null || SelectedMonitor != profileMonitor)
                        throw new InvalidOperationException("Previous inputs are unavailable for this monitor.");
                    RestorePreviousProfile();
                    break;
                case WebUiCommandKind.ImportPreviousInputs:
                    if (!profileGrid.Enabled || legacyProfile is null || SelectedMonitor != profileMonitor)
                        throw new InvalidOperationException("Previous settings are unavailable for this monitor.");
                    UseLegacyProfile(usePreset: false);
                    break;
                case WebUiCommandKind.ConfirmInput:
                    if (webConfirmation is null || command.RequestId != webConfirmation.Id ||
                        command.Accepted is not bool accepted || command.Checked is not bool suppress ||
                        (suppress && !webConfirmation.CanSuppress))
                        throw new InvalidOperationException("The switch confirmation is no longer active.");
                    webConfirmationResult?.TrySetResult((accepted ? DialogResult.Yes : DialogResult.Cancel, suppress));
                    break;
                case WebUiCommandKind.ConfirmUpdate:
                    if (webUpdateConfirmation is null || command.RequestId != webUpdateConfirmation.Id ||
                        command.Accepted is not bool install)
                        throw new InvalidOperationException("The update confirmation is no longer active.");
                    webUpdateConfirmationResult?.TrySetResult(install);
                    break;
                case WebUiCommandKind.Exit:
                    ExitApplication();
                    break;
            }
        }
        catch (Exception error) when (error is InvalidOperationException or IOException or UnauthorizedAccessException)
        {
            if (resourcesDisposed || exiting)
            {
                System.Diagnostics.Trace.TraceError("Web action failed during shutdown: {0}", error);
                return;
            }
            if (webInputTests is not null)
            {
                Append("Input test paused: " + error);
                webInputTests.ReportError(error.Message);
            }
            else
                webUi?.SendState(new { error = error.Message });
        }
    }

    private void PublishWebState()
    {
        if (!webUiReady || webUi is null || resourcesDisposed)
            return;
        webStateGeneration++;
        webUi.SendState(new
        {
            generation = webStateGeneration,
            monitors = monitors.Items.Cast<NativeMonitor>().Select(monitor => monitor.DisplayName).ToArray(),
            selectedIndex = monitors.SelectedIndex,
            canSelect = monitors.Enabled,
            canRefresh = refresh.Enabled,
            monitorStatus = defaultLabel.Text,
            status = status.Text,
            inputs = switches.Select((button, index) => new
            {
                index, name = button.Text, visible = visibleInputs[index], enabled = button.Enabled
            }).ToArray(),
            emptyMessage = visibleInputs.Any(visible => visible) ? "" : allInputsHidden.Text,
            error = webError,
            startup = runAtStartup.Checked,
            canSetStartup = runAtStartup.Enabled,
            askBeforeSwitching = confirmSwitch.Checked,
            canSetConfirmation = confirmSwitch.Enabled && preferencesStoreAvailable,
            logging = detailedLogging.Checked,
            canSetLogging = detailedLogging.Enabled,
            canSaveDefault = saveDefault.Enabled,
            canClearDefault = clearDefault.Enabled,
            canReadDiagnostics = diagnostics.Enabled,
            canCheckUpdates = settingsUpdate.Enabled,
            canOpenLogFolder = openLogFolder.Enabled,
            canExportSettings = exportSettings.Enabled,
            canBrowseModels = browseModels.Enabled,
            canRetryModelDatabase = retryDatabase.Enabled,
            canChooseModel = modelProfileChoice.Enabled,
            modelProfiles = modelProfileChoice.Items.Cast<DdcControlProfile>().Select(item => item.ToString()).ToArray(),
            selectedModelProfile = modelProfileChoice.SelectedIndex,
            modelProfileStatus = modelProfileStatus.Text,
            inquiryResult = inquiryResult.Visible ? inquiryResult.Text : "",
            monitorDetails = settingsMonitor.Text,
            loggingStatus = loggingStatus.Text,
            diagnosticSummary = diagnosticSummary.Text,
            diagnosticLog = log.Text,
            version = ReleaseUpdater.FormatVersion(ReleaseUpdater.CurrentVersion),
            architecture = RuntimeInformation.ProcessArchitecture.ToString(),
            profileRevision = webProfileRevision,
            profileMonitorRevision = webProfileMonitorRevision,
            canEditInputs = profileGrid.Enabled && activeProfile is not null,
            canImportPreviousInputs = profileGrid.Enabled && activeProfile is not null && legacyProfile is not null,
            canRestoreInputs = profileGrid.Enabled && activeProfile is not null && profileIdentity is not null &&
                File.Exists(ProfileRecoveryPath),
            profileReviewed = reviewInputs.Checked,
            profileExplanation = profileExplanation.Text,
            profileInputs = profileGrid.Rows.Cast<DataGridViewRow>().Where(row => !row.IsNewRow).Select(row => new
            {
                id = row.Tag as string ?? "", name = Convert.ToString(row.Cells[0].Value) ?? "",
                value = Convert.ToString(row.Cells[1].Value) ?? "",
                visible = row.Cells[2].Value is not bool visible || visible,
                evidence = Convert.ToString(row.Cells[3].Value) ?? ""
            }).ToArray(),
            confirmation = webConfirmation,
            modelDialog = webModelDialog,
            updateConfirmation = webUpdateConfirmation,
            inputTests = webInputTests is null ? null : new
            {
                id = webInputTestId,
                running = webInputTests.Running,
                stopping = webInputTestsStopping,
                connected = webInputTests.Connected,
                journalAvailable = webInputTests.JournalAvailable,
                status = webInputTests.Status,
                candidates = webInputTests.Session.Candidates.Select(candidate => new
                {
                    name = candidate.Input.Name, value = candidate.Input.Value, outcome = candidate.Outcome.ToString(),
                    diagnostics = candidate.Attempts.LastOrDefault()?.Diagnostics.ToArray() ?? [],
                    attempts = candidate.Attempts.Count,
                    canConfirmWorked = candidate.Attempts.LastOrDefault() is
                        { WriteAttempted: true, Outcome: InputTestOutcome.Inconclusive, Before: not null } attempt &&
                        attempt.Before != attempt.Value,
                    canConfirmFailed = webInputTests.Connected && candidate.Attempts.LastOrDefault() is
                        { WriteAttempted: true, WriteAccepted: true, Outcome: InputTestOutcome.Inconclusive,
                          Before: not null, After: not null } failed &&
                        failed.Before != failed.Value && failed.Before == failed.After
                }).ToArray(),
                sequential = webInputTests.Sequential,
                completed = webInputTests.Completed,
                activeIndex = webInputTests.ActiveIndex,
                canApply = webInputTests.Session.Candidates.Any(candidate => candidate.Attempts.Count > 0)
            },
            navigationRevision = webNavigationRevision,
            settingsTab = webSettingsTab
        });
    }

    private void CancelWebConfirmation()
    {
        if (postSwitchConfirmation is { IsDisposed: false } dialog)
        {
            dialog.DialogResult = DialogResult.Cancel;
            dialog.Close();
        }
        webModelDialogResult?.TrySetResult(null);
        webConfirmationResult?.TrySetResult((DialogResult.Cancel, preferences.SuppressSwitchConfirmation));
    }

    private void CancelWebUpdateConfirmation() => webUpdateConfirmationResult?.TrySetResult(false);

    private WebInputTestController RequireWebInputTests(WebUiCommand command)
    {
        if (webInputTests is null || command.RequestId != webInputTestId || webInputTestsStopping)
            throw new InvalidOperationException("The input test session is no longer active.");
        return webInputTests;
    }

    private void StartWebInputTests(WebUiCommand command)
    {
        NativeMonitor? selectedMonitor = SelectedMonitor;
        if (webInputTests is not null || selectedMonitor is null || profileIdentity is null)
            throw new InvalidOperationException("Input testing requires a selected monitor with an unambiguous identity.");
        ApplyWebInputDraft(command, requireReview: false);
        var editor = ReadProfileEditor();
        string path = TestSessionPath;
        InputTestSession session;
        if (command.Kind == WebUiCommandKind.ResumeInputTests)
        {
            session = InputTesting.Load(path, profileIdentity);
            InputTesting.Propose(session, false, editor);
        }
        else
        {
            var selected = command.Inputs!.Select((input, index) => (input, index))
                .Where(item => item.input.Test)
                .Select(item => (string)profileGrid.Rows[item.index].Tag!).ToArray();
            session = InputTesting.Create(profileIdentity, editor, selected);
            if (File.Exists(path))
                File.Copy(path, path + "." + DateTime.UtcNow.ToString("yyyyMMddHHmmss") +
                    "." + Guid.NewGuid().ToString("N") + ".previous.json");
        }
        InputTesting.Save(path, session);
        int generation = displayGeneration;
        bool Current() => !exiting && !stale && generation == displayGeneration &&
            profileMonitor == selectedMonitor && SelectedMonitor == selectedMonitor;
        webInputTestId++;
        webInputTestsStopping = false;
        webInputTests = new WebInputTestController(session, selectedMonitor, Current,
            () => InputTesting.Save(path, session), editor, PublishWebState);
        confirming = true;
        UpdateControls();
    }

    private void StopWebInputTests()
    {
        if (webInputTests is null)
            return;
        webInputTestsStopping = true;
        webInputTests.Stop();
        if (!webInputTests.Running)
            FinishWebInputTests();
        else
            PublishWebState();
    }

    private void FinishWebInputTests()
    {
        if (webInputTests is null || webInputTests.Running)
            return;
        webInputTests.Dispose();
        webInputTests = null;
        webInputTestsStopping = false;
        confirming = false;
        UpdateControls();
        if (refreshPending)
            refreshTimer.Start();
        if (closeWhenIdle)
            Close();
    }

    private async Task<bool> EnsureWebUiReadyAsync()
    {
        if (!useWebUi || resourcesDisposed)
            return false;
        if (!Visible || startInTray)
            ShowMainWindow();
        if (webInitializationFailed)
            return false;
        if (webUiReady)
            return true;
        ShowMainWindow();
        if (webUi is null)
            _ = InitializeWebUiAsync();
        try { return await webReadyResult.Task.WaitAsync(TimeSpan.FromSeconds(15), updateCancellation.Token); }
        catch (TimeoutException)
        {
            RestoreNativeUi(new InvalidOperationException("The web interface did not become ready."));
            return false;
        }
        catch (OperationCanceledException) when (updateCancellation.IsCancellationRequested)
        {
            return false;
        }
    }

    private async Task<(DialogResult Result, bool SuppressFuture)> ConfirmInputSwitchAsync(
        NativeMonitor monitor, int index, uint value)
    {
        bool ready = await EnsureWebUiReadyAsync();
        if (exiting || (useWebUi && !Visible))
            return (DialogResult.Cancel, preferences.SuppressSwitchConfirmation);
        if (!ready)
        {
            return ConfirmInputSwitch(monitor, index, value);
        }
        webConfirmation = new WebSwitchConfirmation(++webConfirmationId, displayNames[index], monitor.DisplayName,
            value, CanSuppress: preferencesStoreAvailable);
        webConfirmationResult = new(TaskCreationOptions.RunContinuationsAsynchronously);
        PublishWebState();
        try { return await webConfirmationResult.Task; }
        finally
        {
            webConfirmation = null;
            webConfirmationResult = null;
            PublishWebState();
        }
    }

    private async Task<(DialogResult Result, bool SuppressFuture)> ConfirmSwitchedInputAsync(
        NativeMonitor monitor, int index, uint value, uint previous)
    {
        if (exiting || stale || !Visible)
            return (DialogResult.Cancel, false);
        var elapsed = System.Diagnostics.Stopwatch.StartNew();
        if (confirmSwitchedInput is not null)
        {
            try
            {
                var response = await confirmSwitchedInput(monitor, index, value, previous)
                    .WaitAsync(InputSwitch.ConfirmationTimeout);
                return elapsed.Elapsed < InputSwitch.ConfirmationTimeout ? response : (DialogResult.Cancel, false);
            }
            catch (TimeoutException) { return (DialogResult.Cancel, false); }
        }
        if (useWebUi && webUiReady && !webInitializationFailed)
        {
            webConfirmation = new WebSwitchConfirmation(++webConfirmationId, displayNames[index],
                monitor.DisplayName, value, PreviousInput: previous,
                CanSuppress: profileIdentity is not null && preferencesStoreAvailable);
            webConfirmationResult = new(TaskCreationOptions.RunContinuationsAsynchronously);
            PublishWebState();
            try
            {
                var response = await webConfirmationResult.Task.WaitAsync(InputSwitch.ConfirmationTimeout);
                return elapsed.Elapsed < InputSwitch.ConfirmationTimeout ? response : (DialogResult.Cancel, false);
            }
            catch (TimeoutException) { return (DialogResult.Cancel, false); }
            finally
            {
                webConfirmation = null;
                webConfirmationResult = null;
                PublishWebState();
            }
        }
        var (dialog, suppress) = CreateInputConfirmation(monitor.DisplayName, index, value, previous);
        using (dialog)
        using (var timer = new System.Windows.Forms.Timer { Interval = 100 })
        {
            var warning = dialog.Controls.OfType<TableLayoutPanel>().Single().Controls
                .OfType<Label>().Single(label => label.Name == "switchWarning");
            string warningText = warning.Text;
            timer.Tick += (_, _) =>
            {
                warning.Text = warningText.Replace("10 seconds",
                    $"{Math.Max(0, (int)Math.Ceiling((InputSwitch.ConfirmationTimeout - elapsed.Elapsed).TotalSeconds))} seconds");
                if (elapsed.Elapsed >= InputSwitch.ConfirmationTimeout)
                {
                    dialog.DialogResult = DialogResult.Cancel;
                    dialog.Close();
                }
            };
            postSwitchConfirmation = dialog;
            timer.Start();
            try
            {
                var response = (dialog.ShowDialog(this), suppress.Checked);
                return elapsed.Elapsed < InputSwitch.ConfirmationTimeout ? response : (DialogResult.Cancel, false);
            }
            finally { postSwitchConfirmation = null; }
        }
    }

    private void ApplyWebInputDraft(WebUiCommand command, bool requireReview)
    {
        if (!profileGrid.Enabled || activeProfile is null || SelectedMonitor != profileMonitor ||
            command.Inputs is null || command.Checked is null)
            throw new InvalidOperationException("Select a monitor before editing its input settings.");
        if (requireReview && command.Checked != true)
            throw new InvalidOperationException("Confirm that you reviewed the input settings before saving.");
        var edited = new MonitorProfile
        {
            Inputs = command.Inputs.Select(input => new MonitorInput
            {
                Id = input.Id.Length == 0 ? Guid.NewGuid().ToString("N") : input.Id,
                Name = input.Name.Trim(),
                Value = input.Value.Trim(),
                Visible = input.Visible
            }).ToList()
        };
        edited = MonitorProfiles.PrepareEditedProfile(edited, activeProfile);
        profileGrid.Rows.Clear();
        foreach (var input in edited.Inputs)
        {
            int row = profileGrid.Rows.Add(input.Name, input.Value, input.Visible, TestSummary(input));
            profileGrid.Rows[row].Tag = input.Id;
        }
        reviewInputs.Checked = command.Checked.Value;
    }

    protected override void OnLocationChanged(EventArgs e)
    {
        base.OnLocationChanged(e);
        if (IsHandleCreated)
            SetScaledMinimumSize();
        if (placementLoaded && !positioningWindow && Visible && WindowState == FormWindowState.Normal)
        {
            normalLocation = new WindowLocation { X = Left, Y = Top };
            hasUserPlacement = true;
        }
    }

    private void RestoreWindowPosition()
    {
        if (!placementLoaded || positioningWindow || resourcesDisposed || WindowState != FormWindowState.Normal)
            return;
        positioningWindow = true;
        try
        {
            var areas = Screen.AllScreens.Select(screen => screen.WorkingArea).ToArray();
            var primary = (Screen.PrimaryScreen ?? Screen.FromControl(this)).WorkingArea;
            Location = WindowPlacement.Resolve(hasUserPlacement ? normalLocation : null, Size, areas, primary);
            normalLocation = new WindowLocation { X = Left, Y = Top };
        }
        finally { positioningWindow = false; }
    }

    private void SaveWindowPosition()
    {
        if (!placementLoaded || normalLocation is null || resourcesDisposed || positioningWindow)
            return;
        try
        {
            WriteSettings(windowPositionPath, normalLocation);
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            ReportSettingsFailure(error);
        }
    }

    protected override void OnHandleCreated(EventArgs e)
    {
        base.OnHandleCreated(e);
        if (initializationQueued)
            return;
        initializationQueued = true;
        BeginInvoke(async () =>
        {
            if (exiting)
                return;
            initialized = true;
            LoadSettings();
            LoadInputNames(InputNamesPath);
            LoadInputVisibility(InputVisibilityPath);
            if (File.Exists(SettingsPath) || File.Exists(InputNamesPath) || File.Exists(InputVisibilityPath))
                legacyProfile = MonitorProfiles.FromLegacy(
                    inputNames.Select((name, i) => (name, i)).ToDictionary(entry => entry.name, entry => values[entry.i].Text),
                    inputNames.Select((name, i) => (name, i)).ToDictionary(entry => entry.name, entry => displayNames[entry.i]),
                    inputNames.Select((name, i) => (name, i)).ToDictionary(entry => entry.name, entry => visibleInputs[entry.i]));
            try
            {
                profiles = MonitorProfiles.Load(ProfilesPath);
            }
            catch (Exception error) when (error is IOException or UnauthorizedAccessException or
                JsonException or InvalidOperationException)
            {
                profileStoreAvailable = false;
                ReportSettingsFailure(error);
            }
            try
            {
                modelChoices = MonitorModelLibrary.LoadChoices(ModelChoicesPath);
            }
            catch (Exception error) when (error is IOException or UnauthorizedAccessException or
                JsonException or InvalidOperationException)
            {
                modelChoicesStoreAvailable = false;
                ReportSettingsFailure(error);
            }
            LoadPreferences();
            RefreshStartupSetting();
            InitializationCompleted?.Invoke(this, EventArgs.Empty);
            updateTimer.Start();
            await RefreshAsync();
            await CheckForUpdatesAsync(manual: false);
        });
    }

    protected override void SetVisibleCore(bool value)
    {
        if (value && startInTray)
        {
            if (!IsHandleCreated)
                CreateHandle();
            value = false;
        }
        base.SetVisibleCore(value);
    }

    protected override void OnDpiChanged(DpiChangedEventArgs e)
    {
        base.OnDpiChanged(e);
        SetScaledMinimumSize();
        RestoreWindowPosition();
    }

    private void SetScaledMinimumSize()
    {
        var area = Screen.FromRectangle(Bounds).WorkingArea;
        if (MaximumSize != area.Size)
            MaximumSize = area.Size;
        // ClientSize excludes visible scrollbars as well as the native window frame.
        MinimumSize = new Size((int)Math.Ceiling(440 * DeviceDpi / 96d) + Width - ClientSize.Width,
            SizeFromClientSize(Size.Empty).Height);
        if (mainInputs is not null)
            SizeInputButtons(mainInputs);
    }

    private void BuildMainWindow()
    {
        var layout = new TableLayoutPanel
        {
            Dock = DockStyle.Top, AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink,
            Padding = new Padding(18, 12, 18, 12), ColumnCount = 1, RowCount = 7, BackColor = Color.White
        };
        layout.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        AutoScroll = true;
        for (int i = 0; i < 7; i++)
            layout.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        var selection = new TableLayoutPanel
        {
            Dock = DockStyle.Top, AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink,
            ColumnCount = 1, Padding = new Padding(10), BackColor = Color.FromArgb(224, 238, 255),
            Margin = new Padding(0, 0, 0, 4)
        };
        selection.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        selection.Controls.Add(new Label
        {
            Text = "Selected display", AutoSize = true, ForeColor = Color.FromArgb(69, 104, 148),
            Font = new Font(Font, FontStyle.Bold), Margin = new Padding(0, 0, 0, 7)
        }, 0, 0);
        monitors.Margin = new Padding(0, 0, 0, 3);
        selection.Controls.Add(monitors, 0, 1);
        defaultLabel.Dock = DockStyle.Fill;
        defaultLabel.Margin = new Padding(0, 4, 0, 0);
        selection.Controls.Add(defaultLabel, 0, 2);
        layout.Controls.Add(selection, 0, 1);
        layout.Controls.Add(new Label
        {
            Text = "Switch input", AutoSize = true,
            Font = new Font(Font, FontStyle.Bold), Margin = new Padding(0, 8, 0, 4)
        }, 0, 2);
        var inputs = new TableLayoutPanel
        {
            Dock = DockStyle.Top, AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink,
            ColumnCount = 2, Margin = new Padding(0, 0, 0, 6)
        };
        mainInputs = inputs;
        inputs.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 50));
        inputs.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 50));
        for (int i = 0; i < inputNames.Length; i++)
        {
            int index = i;
            switches[i] = MakeInputButton(inputNames[i]);
            DescribeButton(switches[i], "Switch the selected monitor to " + inputNames[i] + ".");
            switches[i].Click += async (_, _) => await SwitchAsync(index);
            switches[i].FontChanged += (_, _) => SizeInputButtons(inputs);
        }
        ReflowInputButtons();
        inputs.SizeChanged += (_, _) => SizeInputButtons(inputs);
        layout.Controls.Add(inputs, 0, 3);
        refresh.Margin = new Padding(0, 4, 0, 0);
        refresh.Padding = new Padding(8, 3, 8, 3);
        refresh.Anchor = AnchorStyles.Right;
        DescribeButton(refresh, "Find connected monitors again. Does not switch inputs.");
        layout.Controls.Add(refresh, 0, 4);
        status.Dock = DockStyle.Fill;
        status.Margin = new Padding(0, 6, 0, 0);
        layout.Controls.Add(status, 0, 5);
        errorPanel.Padding = new Padding(10);
        errorPanel.BackColor = Color.FromArgb(255, 241, 242);
        errorPanel.BorderStyle = BorderStyle.FixedSingle;
        errorPanel.Controls.Add(errorStatus, 0, 0);
        var errorActions = new FlowLayoutPanel { AutoSize = true, Dock = DockStyle.Top };
        var details = MakeButton("Details...");
        DescribeButton(details, "Open Diagnostics to see the technical details of the error.");
        details.Click += (_, _) => ShowSettings(diagnosticTab);
        var dismiss = MakeButton("Dismiss");
        DescribeButton(dismiss, "Hide this error message. Technical details remain in Diagnostics.");
        dismiss.Click += (_, _) => errorPanel.Visible = false;
        errorActions.Controls.AddRange([details, dismiss]);
        errorPanel.Controls.Add(errorActions, 0, 1);
        errorPanel.Layout += (_, _) =>
            errorStatus.MaximumSize = new Size(Math.Max(1, errorPanel.ClientSize.Width - errorPanel.Padding.Horizontal - 8), 0);
        layout.Controls.Add(errorPanel, 0, 6);
        Controls.Add(layout);
        menuBar.Font = Font;
        menuBar.BackColor = Canvas;
        menuBar.ForeColor = Ink;
        menuBar.RenderMode = ToolStripRenderMode.System;
        menuBar.Items.Add(settingsMenu);
        MainMenuStrip = menuBar;
        Controls.Add(menuBar);
        FontChanged += (_, _) => menuBar.Font = Font;
    }

    private static Button MakeInputButton(string name) => new InputCardButton
    {
        Text = name, UseMnemonic = false, AccessibleName = "Switch to " + name,
        Dock = DockStyle.Fill, Margin = new Padding(3), Padding = new Padding(12, 6, 12, 6),
        MinimumSize = new Size(0, 64), Cursor = Cursors.Hand
    };

    private void ReflowInputButtons()
    {
        var inputs = mainInputs;
        inputs.SuspendLayout();
        try
        {
            inputs.Controls.Clear();
            inputs.RowStyles.Clear();
            int count = visibleInputs.Count(visible => visible);
            int rows = (count + 1) / 2;
            inputs.RowCount = Math.Max(1, rows) + 1 + switches.Length - count;
            for (int i = 0; i < Math.Max(1, rows); i++)
                inputs.RowStyles.Add(new RowStyle(SizeType.Absolute, 0));
            inputs.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            int visibleIndex = 0, hiddenIndex = 0;
            for (int i = 0; i < switches.Length; i++)
            {
                var button = switches[i];
                button.Visible = visibleInputs[i];
                if (visibleInputs[i])
                {
                    int row = visibleIndex / 2;
                    inputs.Controls.Add(button, visibleIndex % 2, row);
                    inputs.SetColumnSpan(button, visibleIndex == count - 1 && count % 2 != 0 ? 2 : 1);
                    visibleIndex++;
                }
                else
                {
                    inputs.RowStyles.Add(new RowStyle(SizeType.Absolute, 0));
                    inputs.Controls.Add(button, 0, Math.Max(1, rows) + 1 + hiddenIndex++);
                }
            }
            inputs.Controls.Add(allInputsHidden, 0, Math.Max(1, rows));
            inputs.SetColumnSpan(allInputsHidden, 2);
            allInputsHidden.Visible = count == 0;
            SizeInputButtons(inputs);
        }
        finally { inputs.ResumeLayout(performLayout: true); }
    }

    private void SizeInputButtons(TableLayoutPanel inputs)
    {
        if (inputs.ClientSize.Width > 0)
            allInputsHidden.MaximumSize = new Size(inputs.ClientSize.Width, 0);
        int count = visibleInputs.Count(visible => visible);
        if (count == 0)
        {
            inputs.RowStyles[0].Height = 0;
            return;
        }
        int width = inputs.ClientSize.Width;
        if (width <= 0 || switches.Any(button => button is null))
            return;
        int visibleIndex = 0;
        var heights = new int[(count + 1) / 2];
        for (int i = 0; i < switches.Length; i++)
        {
            if (!visibleInputs[i])
                continue;
            var button = switches[i];
            int buttonWidth = visibleIndex == count - 1 && count % 2 != 0 ? width : width / 2;
            button.MaximumSize = new Size(Math.Max(1, buttonWidth - button.Margin.Horizontal), 0);
            int textWidth = Math.Max(1, buttonWidth - button.Margin.Horizontal - button.Padding.Horizontal - 8);
            var textSize = TextRenderer.MeasureText(button.Text, button.Font,
                new Size(textWidth, int.MaxValue),
                TextFormatFlags.WordBreak | TextFormatFlags.TextBoxControl | TextFormatFlags.NoPrefix);
            int iconHeight = (int)Math.Ceiling(26 * DeviceDpi / 96d);
            int height = Math.Max(button.MinimumSize.Height,
                textSize.Height + button.Padding.Vertical + iconHeight + 8) + button.Margin.Vertical;
            int row = visibleIndex++ / 2;
            heights[row] = Math.Max(heights[row], height);
        }
        for (int row = 0; row < heights.Length; row++)
            if (inputs.RowStyles[row].Height != heights[row])
                inputs.RowStyles[row].Height = heights[row];
    }

    private void BuildAdvancedWindow()
    {
        advanced.Text = AppName + " - Settings";
        advanced.Font = Font;
        advanced.BackColor = Canvas;
        advanced.ForeColor = Ink;
        advanced.AutoScaleMode = AutoScaleMode.Dpi;
        advanced.AutoScaleDimensions = new SizeF(96, 96);
        advanced.ClientSize = new Size(650, 480);
        advanced.FormBorderStyle = FormBorderStyle.FixedSingle;
        advanced.MaximizeBox = false;
        advanced.StartPosition = FormStartPosition.CenterParent;
        advanced.Icon = Icon;
        advanced.FormClosing += (_, e) =>
        {
            if (!exiting)
            {
                e.Cancel = true;
                advanced.Hide();
            }
        };
        var diagnosticLayout = new TableLayoutPanel
        {
            Dock = DockStyle.Top, AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink,
            ColumnCount = 1, RowCount = 5, BackColor = Color.White, Padding = new Padding(12)
        };
        diagnosticLayout.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        diagnosticLayout.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        diagnosticLayout.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        diagnosticLayout.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        diagnosticLayout.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        diagnosticLayout.RowStyles.Add(new RowStyle(SizeType.Absolute, 160));
        diagnosticSummary.Dock = DockStyle.Fill;
        diagnosticSummary.Margin = new Padding(3, 0, 3, 6);
        diagnosticLayout.Controls.Add(diagnosticSummary, 0, 0);
        diagnosticLayout.Controls.Add(detailedLogging, 0, 1);
        diagnosticLayout.Controls.Add(loggingStatus, 0, 2);
        var diagnosticActions = MakeSettingsActions();
        AddSettingsAction(diagnosticActions, diagnostics,
            "Read the current input and monitor capabilities. Does not switch inputs.");
        AddSettingsAction(diagnosticActions, openLogFolder,
            "Open local call logs (two files, up to 2 MB each).");
        diagnosticLayout.Controls.Add(diagnosticActions, 0, 3);
        diagnosticLayout.Controls.Add(log, 0, 4);
        diagnosticTab.Controls.Add(diagnosticLayout);

        for (int i = 0; i < inputNames.Length; i++)
        {
            values[i] = new TextBox { Dock = DockStyle.Fill, AccessibleName = inputNames[i] + " write value" };
            values[i].TextChanged += (_, _) => UpdateControls();
        }

        var generalTab = new TabPage("General")
        {
            BackColor = Canvas, Padding = new Padding(12)
        };
        var generalLayout = new TableLayoutPanel
        {
            Dock = DockStyle.Top, AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink,
            ColumnCount = 1, RowCount = 5, BackColor = Color.White, Padding = new Padding(12)
        };
        generalLayout.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        generalLayout.Controls.Add(new Label
        {
            Text = "Make the app work your way.\r\nStartup and confirmation changes are saved immediately.\r\n" +
                "Choose the monitor above, then save it as your default.",
            AutoSize = true, Dock = DockStyle.Fill, Margin = new Padding(3, 0, 3, 12)
        }, 0, 0);
        generalLayout.Controls.Add(runAtStartup, 0, 1);
        generalLayout.Controls.Add(confirmSwitch, 0, 2);
        settingsMonitor.Margin = new Padding(3, 16, 3, 12);
        generalLayout.Controls.Add(settingsMonitor, 0, 3);
        var monitorActions = MakeSettingsActions();
        AddSettingsAction(monitorActions, saveDefault, "Remember the selected monitor for automatic selection on startup.");
        AddSettingsAction(monitorActions, clearDefault, "Forget the saved monitor. A sole connected monitor is still selected automatically.");
        AddSettingsAction(monitorActions, exportSettings, "Save your monitor profiles and app preferences as a ZIP backup.");
        exportSettings.Click += (_, _) => ExportSettingsBackup();
        generalLayout.Controls.Add(monitorActions, 0, 4);
        generalTab.Controls.Add(generalLayout);
        settingsTabs.TabPages.Add(generalTab);

        var namesLayout = new TableLayoutPanel
        {
            Dock = DockStyle.Top, AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink,
            ColumnCount = 3, RowCount = 5, BackColor = Color.White, Padding = new Padding(12)
        };
        namesLayout.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        namesLayout.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        namesLayout.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        var namesExplanation = new Label
        {
            Text = $"Name each input after its connected device (1-{InputDisplayNames.MaximumLength} characters).\r\n" +
                "Use Show to choose which inputs appear in the main window and tray.\r\n" +
                "Names and visibility are saved separately; neither switches inputs.",
            AutoSize = true, Dock = DockStyle.Fill, Margin = new Padding(3, 0, 3, 12)
        };
        namesLayout.Controls.Add(namesExplanation, 0, 0);
        namesLayout.SetColumnSpan(namesExplanation, 3);
        for (int i = 0; i < inputNames.Length; i++)
        {
            namesLayout.Controls.Add(new Label
            {
                Text = inputNames[i], AutoSize = true, Margin = new Padding(3, 6, 18, 10)
            }, 0, i + 1);
            nameFields[i] = new TextBox
            {
                Dock = DockStyle.Fill, MaxLength = InputDisplayNames.MaximumLength,
                AccessibleName = inputNames[i] + " display name"
            };
            namesLayout.Controls.Add(nameFields[i], 1, i + 1);
            visibilityFields[i] = new CheckBox
            {
                Text = "Show", AutoSize = true, Checked = true,
                AccessibleName = "Show " + inputNames[i] + " input",
                Margin = new Padding(12, 6, 3, 10)
            };
            namesLayout.Controls.Add(visibilityFields[i], 2, i + 1);
        }
        var nameActions = MakeSettingsActions();
        var restoreNames = MakeButton("Restore default names");
        restoreNames.Click += (_, _) =>
        {
            for (int i = 0; i < inputNames.Length; i++)
                nameFields[i].Text = inputNames[i];
        };
        var saveNames = MakeButton("Save input names");
        saveNames.Click += (_, _) => SaveInputNames(InputNamesPath);
        AddSettingsAction(nameActions, restoreNames,
            "Fill in the original port names. Choose Save input names to keep them.");
        AddSettingsAction(nameActions, saveNames,
            "Apply and remember these names in the main window, tray, and confirmations.");
        var saveVisibility = MakeButton("Save visible inputs");
        saveVisibility.Click += (_, _) => SaveInputVisibility(InputVisibilityPath);
        AddSettingsAction(nameActions, saveVisibility,
            "Apply and remember the Show checkboxes. Hidden inputs disappear from the main window and tray.");
        namesLayout.Controls.Add(nameActions, 0, 4);
        namesLayout.SetColumnSpan(nameActions, 3);
        manualInputsTab.Controls.Add(namesLayout);
        var advancedTab = new TabPage("Advanced") { BackColor = Canvas };
        var modelLayout = new TableLayoutPanel
        {
            Dock = DockStyle.Top, AutoSize = true, ColumnCount = 1, BackColor = Color.White, Padding = new Padding(12)
        };
        modelLayout.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        modelLayout.Controls.Add(modelProfileStatus);
        modelLayout.Controls.Add(modelProfileChoice);
        var modelActions = MakeSettingsActions();
        AddSettingsAction(modelActions, applyModelProfile,
            "Save the selected model mapping. This won't switch inputs.");
        AddSettingsAction(modelActions, configureManually,
            "Add your own input names and values for this monitor and save them locally.");
        configureManually.Click += (_, _) => ShowSettings(manualInputsTab);
        AddSettingsAction(modelActions, browseModels,
            "If the monitor was not matched, choose a custom or catalog mapping by manufacturer and model.");
        browseModels.Click += async (_, _) => await BrowseMonitorModelsAsync();
        AddSettingsAction(modelActions, retryDatabase, "Download the database from its official GitHub release.");
        modelLayout.Controls.Add(modelActions);
        modelProfilesTab.Controls.Add(modelLayout);
        modelProfileChoice.SelectedIndexChanged += (_, _) => UpdateModelProfileActions();
        applyModelProfile.Click += (_, _) => ApplyChosenModelProfile();
        retryDatabase.Click += async (_, _) => await RetryModelDatabaseAsync();
        advancedTabs.TabPages.Add(modelProfilesTab);
        advancedTabs.TabPages.Add(manualInputsTab);
        advancedTabs.TabPages.Add(diagnosticTab);
        advancedTab.Controls.Add(advancedTabs);
        settingsTabs.TabPages.Add(advancedTab);
        settingsVersion.Text = $"Build version: {ReleaseUpdater.FormatVersion(ReleaseUpdater.CurrentVersion)}";
        advanced.Controls.Add(settingsTabs);
        advanced.Controls.Add(settingsVersion);
        advanced.Controls.Add(settingsMonitorChoice);
        settingsMonitorChoice.SelectedIndexChanged += (_, _) =>
        {
            if (!syncingSettingsMonitor)
                monitors.SelectedIndex = settingsMonitorChoice.SelectedIndex;
        };
        settingsReady = true;
        advanced.Layout += (_, _) => SizeSettingsWindow();
        advanced.VisibleChanged += (_, _) => SizeSettingsWindow();
        settingsTabs.SelectedIndexChanged += (_, _) => SizeSettingsWindow();
        advancedTabs.SelectedIndexChanged += (_, _) => SizeSettingsWindow();
        advanced.FontChanged += (_, _) => SizeSettingsWindow();
        advanced.DpiChanged += (_, _) => SizeSettingsWindow();
        settingsMonitor.TextChanged += (_, _) => SizeSettingsWindow();
        diagnosticSummary.TextChanged += (_, _) => SizeSettingsWindow();
        loggingStatus.TextChanged += (_, _) => SizeSettingsWindow();
        modelProfileStatus.TextChanged += (_, _) => SizeSettingsWindow();
        advanced.PerformAutoScale();
        SizeSettingsWindow();
        PopulateSettingsMenu(settingsMenu.DropDownItems, settingsUpdate);
        settingsMenu.DropDownOpening += (_, _) => { RefreshStartupSetting(); UpdateControls(); };
    }

    private void SizeSettingsWindow()
    {
        if (!settingsReady || sizingSettings || advanced.IsDisposed)
            return;
        sizingSettings = true;
        try
        {
            var workingArea = Screen.FromControl(advanced).WorkingArea;
            int frameWidth = advanced.Width - advanced.ClientSize.Width;
            int frameHeight = advanced.Height - advanced.ClientSize.Height;
            double scale = advanced.DeviceDpi / 96d;
            int width = Math.Min((int)Math.Ceiling(650 * scale * advanced.Font.Size / 9),
                workingArea.Width - frameWidth);
            if (advanced.ClientSize.Width != width)
                advanced.ClientSize = new Size(width, advanced.ClientSize.Height);
            float footerFontSize = advanced.Font.Size * 8 / 9;
            if (settingsVersion.Font.Size != footerFontSize ||
                settingsVersion.Font.FontFamily.Name != advanced.Font.FontFamily.Name)
                settingsVersion.Font = new Font(advanced.Font.FontFamily, footerFontSize);
            advanced.PerformLayout();
            int selectorHeight = settingsMonitorChoice.Height + settingsVersion.Height;
            int height = SettingsContentHeight(settingsTabs) + selectorHeight;
            int availableHeight = workingArea.Height - frameHeight;
            if (height > availableHeight)
                height = SettingsContentHeight(settingsTabs, selectedOnly: true) + selectorHeight;
            var page = settingsTabs.SelectedTab!;
            if (page.Controls.OfType<TabControl>().FirstOrDefault() is { } nested)
                page = nested.SelectedTab!;
            height = Math.Min(height, availableHeight);
            if (advanced.ClientSize.Height != height)
                advanced.ClientSize = new Size(advanced.ClientSize.Width, height);
            advanced.PerformLayout();
            settingsTabs.PerformLayout();
            page.PerformLayout();
            var selectedContent = page.Controls.OfType<TableLayoutPanel>().Single();
            selectedContent.PerformLayout();
            int contentHeight = Math.Max(selectedContent.Height,
                selectedContent.GetPreferredSize(new Size(selectedContent.Width, 0)).Height) +
                page.Padding.Vertical;
            page.AutoScroll = contentHeight > page.ClientSize.Height;
            page.AutoScrollMinSize = page.AutoScroll ? new Size(0, contentHeight) : Size.Empty;
            if (!page.AutoScroll)
                page.AutoScrollPosition = Point.Empty;
            if (advanced.Visible)
                advanced.Location = new Point(
                    Math.Clamp(advanced.Left, workingArea.Left, Math.Max(workingArea.Left, workingArea.Right - advanced.Width)),
                    Math.Clamp(advanced.Top, workingArea.Top, Math.Max(workingArea.Top, workingArea.Bottom - advanced.Height)));
        }
        finally { sizingSettings = false; }
    }

    private static int SettingsContentHeight(TabControl tabs, bool selectedOnly = false)
    {
        tabs.PerformLayout();
        int height = 0;
        foreach (TabPage page in tabs.TabPages)
        {
            if (selectedOnly && page != tabs.SelectedTab)
                continue;
            page.PerformLayout();
            int contentHeight;
            if (page.Controls.OfType<TabControl>().FirstOrDefault() is { } nested)
                contentHeight = SettingsContentHeight(nested, selectedOnly);
            else
            {
                var panel = page.Controls.OfType<TableLayoutPanel>().Single();
                int width = Math.Max(1, tabs.DisplayRectangle.Width - page.Padding.Horizontal);
                panel.Width = width;
                panel.PerformLayout();
                contentHeight = Math.Max(panel.Height, panel.GetPreferredSize(new Size(width, 0)).Height);
            }
            height = Math.Max(height, contentHeight + page.Padding.Vertical);
        }
        return height + tabs.Height - (tabs.SelectedTab?.ClientSize.Height ?? tabs.DisplayRectangle.Height);
    }

    private void BuildTray()
    {
        trayMenu.Items.Add(trayMonitor);
        trayMenu.Items.Add(new ToolStripSeparator());
        for (int i = 0; i < inputNames.Length; i++)
        {
            int index = i;
            trayInputs[i] = new ToolStripMenuItem(inputNames[i]);
            trayInputs[i].Click += async (_, _) => await SwitchAsync(index);
            trayMenu.Items.Add(trayInputs[i]);
        }
        trayMenu.Items.Add(trayAllInputsHidden);
        trayMenu.Items.Add(new ToolStripSeparator());
        trayMenu.Items.Add("&Quit", null, (_, _) => ExitApplication());
        trayMenu.Opening += (_, _) => UpdateControls();
        trayMenu.Font = Font;
        trayMenu.RenderMode = ToolStripRenderMode.System;
        tray.Icon = Icon;
        tray.Text = AppName;
        tray.ContextMenuStrip = trayMenu;
        tray.DoubleClick += (_, _) => ShowMainWindow();
        tray.Visible = true;
    }

    private void ShowMainWindow()
    {
        startInTray = false;
        WindowState = FormWindowState.Normal;
        RestoreWindowPosition();
        Show();
        Activate();
        PresentMonitorSetup();
    }

    private void ShowSettings(TabPage? advancedPage = null)
    {
        ShowMainWindow();
        RefreshStartupSetting();
        UpdateControls();
        if (useWebUi && !webInitializationFailed)
        {
            webSettingsTab = advancedPage is null ? "general" : advancedPage == manualInputsTab ? "inputs"
                : advancedPage == diagnosticTab ? "diagnostics" : "advanced";
            webNavigationRevision++;
            webPendingSettingsTab = webUiReady ? null : advancedPage is null ? 0 : advancedTabs.TabPages.IndexOf(advancedPage) + 1;
            PublishWebState();
            return;
        }
        settingsTabs.SelectedIndex = advancedPage is null ? 0 : 1;
        if (advancedPage is not null)
            advancedTabs.SelectedTab = advancedPage;
        if (!advanced.Visible)
            advanced.Show(this);
        SizeSettingsWindow();
        var area = Screen.FromControl(this).WorkingArea;
        advanced.Location = new Point(
            Math.Clamp(Left + (Width - advanced.Width) / 2, area.Left, Math.Max(area.Left, area.Right - advanced.Width)),
            Math.Clamp(Top + (Height - advanced.Height) / 2, area.Top, Math.Max(area.Top, area.Bottom - advanced.Height)));
        advanced.Activate();
    }

    private void PopulateSettingsMenu(ToolStripItemCollection items, ToolStripMenuItem update)
    {
        items.Add("&General...", null, (_, _) => ShowSettings());
        items.Add("&Advanced...", null, (_, _) => ShowSettings(modelProfilesTab));
        items.Add(new ToolStripSeparator());
        update.Click += async (_, _) => await CheckForUpdatesAsync(manual: true);
        items.Add(update);
        items.Add("About " + AppName + "...", null, (_, _) => ShowAbout());
        items.Add(new ToolStripSeparator());
        items.Add("E&xit", null, (_, _) => ExitApplication());
    }

    private void ShowAbout()
    {
        if (useWebUi && !webInitializationFailed)
        {
            ShowSettings(diagnosticTab);
            return;
        }
        ShowMainWindow();
        MessageBox.Show(this,
            AppName + "\r\n" +
            $"Version: {ReleaseUpdater.FormatVersion(ReleaseUpdater.CurrentVersion)}\r\n" +
            "Creator: Jeffrey Strasser (jeffstrasser)\r\n" +
            $"Architecture: {RuntimeInformation.ProcessArchitecture}\r\n\r\n" +
            "Switch monitor inputs using Windows DDC/CI.\r\n\r\n" +
            ReleaseUpdater.RepositoryUrl,
            "About " + AppName, MessageBoxButtons.OK, MessageBoxIcon.Information);
    }

    private void RefreshStartupSetting()
    {
        try
        {
            runAtStartup.Checked = StartupRegistration.IsEnabled();
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or
            System.Security.SecurityException or InvalidOperationException)
        {
            ReportSettingsFailure(error);
        }
    }

    private void ReportSettingsFailure(Exception error)
    {
        ReportError(error, ErrorContext.Settings, "Settings failed");
    }

    private void ExitApplication()
    {
        exiting = true;
        CancelWebConfirmation();
        CancelWebUpdateConfirmation();
        StopWebInputTests();
        updateCancellation.Cancel();
        updateTimer.Stop();
        refreshTimer.Stop();
        refreshPending = false;
        Close();
    }

    private void UpdateControls()
    {
        if (resourcesDisposed)
            return;
        detailedLogging.Enabled = !exiting && preferencesStoreAvailable;
        openLogFolder.Enabled = Directory.Exists(Path.GetDirectoryName(communicationLog.FilePath));
        loggingStatus.Text = (communicationLog.Failure is not null ? "Detailed logging stopped (log unavailable)."
            : communicationLog.Enabled ? "Detailed monitor logging is ON." : "Detailed monitor logging is off.") +
            "\r\nLog: " + communicationLog.FilePath;
        if (communicationLog.Failure is { } logFailure && !ReferenceEquals(reportedLogFailure, logFailure))
        {
            reportedLogFailure = logFailure;
            ReportError(logFailure, ErrorContext.Logging, "Detailed logging stopped", showDialog: false);
        }
        NativeMonitor? monitor = SelectedMonitor;
        bool selected = !busy && !confirming && !exiting && monitor is not null;
        monitors.Enabled = !busy && !confirming && !stale && !exiting;
        refresh.Enabled = !busy && !exiting;
        settingsUpdate.Enabled = !busy && !confirming && !exiting && !checkingForUpdates;
        runAtStartup.Enabled = !busy && !exiting;
        diagnostics.Enabled = selected;
        settingsMonitorChoice.Enabled = !busy && !confirming && !stale && !exiting;
        syncingSettingsMonitor = true;
        try
        {
            if (!settingsMonitorChoice.Items.Cast<object>().SequenceEqual(monitors.Items.Cast<object>()))
            {
                settingsMonitorChoice.Items.Clear();
                settingsMonitorChoice.Items.AddRange(monitors.Items.Cast<object>().ToArray());
            }
            settingsMonitorChoice.SelectedIndex = monitors.SelectedIndex;
        }
        finally { syncingSettingsMonitor = false; }
        profileGrid.Enabled = !busy && !confirming && !exiting && monitor is not null;
        if (profileEditorReady)
            foreach (var button in manualInputsTab.Controls.OfType<TableLayoutPanel>()
                .SelectMany(panel => panel.Controls.OfType<TableLayoutPanel>())
                .SelectMany(panel => panel.Controls.OfType<Button>()))
                button.Enabled = !busy && !confirming && !exiting && monitor is not null;
        confirmSwitch.Enabled = !busy && !exiting;
        clearDefault.Enabled = !busy && preferences.DefaultMonitorId is not null;
        exportSettings.Enabled = !busy && !confirming && !exiting;
        saveDefault.Enabled = selected && monitor?.StableId is not null &&
            MonitorSelection.FindUnique(CurrentIdentities(), monitor.StableId) == monitors.SelectedIndex;
        defaultLabel.Text = monitor is null ? "" : monitors.Items.Count == 1 ? "Selected automatically"
            : monitor.StableId is null ? "Select manually after display changes."
            : MonitorSelection.FindUnique(CurrentIdentities(), preferences.DefaultMonitorId) == monitors.SelectedIndex
                ? "Your default monitor" : "No default saved for this monitor.";
        settingsMonitor.Text = $"Selected: {monitor?.DisplayName ?? "none"}\r\n" +
            $"Saved default: {preferences.DefaultMonitorId ?? "none"}";
        trayMonitor.Text = monitor is null ? "No monitor selected" : monitor.DisplayName;
        string trayText = AppName + " - " + (monitor?.DisplayName ?? "no monitor selected");
        tray.Text = trayText[..Math.Min(63, trayText.Length)];
        for (int i = 0; i < switches.Length; i++)
        {
            if (activeProfile is null && values[i] is null)
                continue;
            if (activeProfile is null)
                values[i].Enabled = !busy;
            bool enabled = selected && visibleInputs[i] && InputValue.TryParse(ConfiguredValue(i), out _) &&
                activeProfile is { CanSwitch: true } && profileMonitor == monitor;
            switches[i].Enabled = enabled;
            if (trayInputs[i] is not null)
                trayInputs[i].Enabled = enabled;
        }
        diagnosticSummary.Text = $"Process: {RuntimeInformation.ProcessArchitecture} / Windows {Environment.OSVersion.Version}\r\n" +
            $"Selected: {monitor?.Description ?? "none"}\r\n" +
            $"{monitor?.IdentityDiagnostics ?? ""}\r\n" +
            $"Monitor interface: {monitor?.StableId ?? "unavailable"}\r\n" +
            $"Input source: {(activeProfile is null ? "none" : MonitorProfiles.Summary(activeProfile))}\r\n" +
            $"Saved default: {preferences.DefaultMonitorId ?? "none"}";
        UpdateModelProfileActions();
        PublishWebState();
    }

    private string?[] CurrentIdentities() =>
        inventory?.Monitors.Select(monitor => monitor.StableId).ToArray() ?? [];

    internal async Task CheckForUpdatesIfDueAsync()
    {
        if (busy || confirming || exiting || checkingForUpdates || !updateSchedule.IsDue)
            return;
        checkingForUpdates = true;
        updateSchedule.CheckStarted();
        UpdateControls();
        try
        {
            using var updater = createUpdater();
            var update = await updater.CheckAsync(updateCancellation.Token);
            if (!exiting)
            {
                if (update is not null)
                    NotifyUpdateAvailable(update);
                else
                    Append($"No newer stable release. Installed version: {ReleaseUpdater.FormatVersion(ReleaseUpdater.CurrentVersion)}.");
            }
        }
        catch (OperationCanceledException) when (updateCancellation.IsCancellationRequested)
        {
            if (!resourcesDisposed)
                Append("Update canceled because the app is exiting.");
        }
        catch (Exception error)
        {
            if (!resourcesDisposed)
            {
                if (!exiting)
                    ReportError(error, ErrorContext.Update, "Automatic update check failed", showDialog: false);
            }
        }
        finally
        {
            checkingForUpdates = false;
            UpdateControls();
        }
    }

    private void NotifyUpdateAvailable(ReleaseUpdate update)
    {
        Append($"Version {ReleaseUpdater.FormatVersion(update.Version)} is available. Open Settings > Advanced > Check for updates to upgrade.");
        tray.ShowBalloonTip(5000, AppName + " update available",
            $"Version {ReleaseUpdater.FormatVersion(update.Version)} is available. Open Settings > Advanced > Check for updates.", ToolTipIcon.Info);
    }

    internal async Task CheckForUpdatesAsync(bool manual)
    {
        if (busy || confirming || exiting || checkingForUpdates)
            return;
        checkingForUpdates = true;
        updateSchedule.CheckStarted();
        try
        {
            await PerformUpdateCheckAsync(manual);
        }
        finally
        {
            checkingForUpdates = false;
            UpdateControls();
        }
    }

    private Task PerformUpdateCheckAsync(bool manual) =>
        RunAsync(async () =>
        {
            string? stagedDirectory = null;
            bool installerStarted = false;
            bool approved = false;
            try
            {
                SetStatus("Checking for updates...");
                using var updater = createUpdater();
                var update = await updater.CheckAsync(updateCancellation.Token);
                if (exiting)
                    return;
                if (update is null)
                {
                    Append($"No newer stable release. Installed version: {ReleaseUpdater.FormatVersion(ReleaseUpdater.CurrentVersion)}.");
                    SetStatus("No newer stable release is available.");
                    if (manual && !webUiReady)
                        MessageBox.Show(this, "No newer stable release is available.",
                            AppName + " updates", MessageBoxButtons.OK, MessageBoxIcon.Information);
                    return;
                }
                if (startInTray && !manual)
                {
                    NotifyUpdateAvailable(update);
                    return;
                }
                ShowMainWindow();
                if (!await ConfirmUpdateAsync(update) || exiting)
                {
                    SetStatus("Update declined. Use Settings > Advanced > Check for updates to check again.");
                    return;
                }
                approved = true;
                if (!ReleaseUpdater.IsSingleFileBuild())
                    throw new InvalidOperationException("In-place upgrades require a published single-file release. " +
                        "Download one from " + ReleaseUpdater.RepositoryUrl + "/releases/latest.");
                SetStatus("Downloading and verifying the update...");
                stagedDirectory = await updater.StageAsync(update, updateCancellation.Token);
                if (exiting)
                    return;
                ReleaseUpdater.StartInstaller(stagedDirectory);
                installerStarted = true;
                Append($"Installing version {ReleaseUpdater.FormatVersion(update.Version)}; restarting {AppName}.");
                ExitApplication();
            }
            catch (OperationCanceledException) when (updateCancellation.IsCancellationRequested)
            {
                Append("Update canceled because the app is exiting.");
            }
            catch (Exception error)
            {
                SetStatus("Update failed. Your installed version has not been changed.");
                if (!exiting)
                    ReportError(error, ErrorContext.Update, "Update failed", manual || approved);
            }
            finally
            {
                if (stagedDirectory is not null && !installerStarted)
                {
                    try { Directory.Delete(stagedDirectory, recursive: true); }
                    catch (Exception error) when (error is IOException or UnauthorizedAccessException)
                    {
                        if (!exiting)
                            ReportError(error, ErrorContext.Cleanup, "Update staging cleanup failed");
                    }
                }
            }
        });

    private async Task<bool> ConfirmUpdateAsync(ReleaseUpdate update)
    {
        bool ready = await EnsureWebUiReadyAsync();
        if (exiting || (useWebUi && !Visible))
            return false;
        if (!ready)
            return !exiting && MessageBox.Show(this,
                $"Version {ReleaseUpdater.FormatVersion(update.Version)} is available (installed: {ReleaseUpdater.FormatVersion(ReleaseUpdater.CurrentVersion)}).\r\n\r\n" +
                "Download and install it now? The app will close and restart. Your settings will be kept.",
                AppName + " update available", MessageBoxButtons.YesNo, MessageBoxIcon.Question,
                MessageBoxDefaultButton.Button2) == DialogResult.Yes;
        webUpdateConfirmation = new(++webUpdateConfirmationId, ReleaseUpdater.FormatVersion(update.Version),
            ReleaseUpdater.FormatVersion(ReleaseUpdater.CurrentVersion));
        webUpdateConfirmationResult = new(TaskCreationOptions.RunContinuationsAsynchronously);
        PublishWebState();
        try { return await webUpdateConfirmationResult.Task; }
        finally
        {
            webUpdateConfirmation = null;
            webUpdateConfirmationResult = null;
            PublishWebState();
        }
    }

    private void Append(string message) => log.AppendText($"[{DateTime.Now:HH:mm:ss}] {message}\r\n");
    private void SetStatus(string message)
    {
        status.Text = message;
        status.Visible = message.Length != 0;
    }

    private void ReportFailure(Exception error, bool showDialog = true)
    {
        ReportError(error, ErrorContext.Monitor, "Monitor operation failed", showDialog);
    }

    internal void ReportError(Exception error, ErrorContext context, string diagnosticContext,
        bool showDialog = true, string? guidance = null)
    {
        Append(diagnosticContext + ": " + error);
        errorStatus.Text = (guidance ?? AppErrors.Describe(error, context)) +
            "\r\nDetails are available in Settings > Advanced > Diagnostics.";
        webError = errorStatus.Text;
        errorPanel.Visible = true;
        PublishWebState();
        if (showDialog && (!useWebUi || webInitializationFailed) && !startInTray && (Visible || advanced.Visible))
            MessageBox.Show(advanced.Visible ? advanced : this, errorStatus.Text,
                AppName, MessageBoxButtons.OK, MessageBoxIcon.Warning);
    }

    private async Task RunAsync(Func<Task> operation, bool showErrors = true)
    {
        if (busy || exiting)
            return;
        busy = true;
        UpdateControls();
        try
        {
            await operation();
        }
        catch (Exception error)
        {
            ReportFailure(error, showErrors);
        }
        finally
        {
            busy = false;
            UpdateControls();
            if (closeWhenIdle)
                Close();
            else if (refreshPending)
                refreshTimer.Start();
        }
    }

    private void QueueRefresh(string reason)
    {
        if (exiting || resourcesDisposed)
            return;
        CancelWebConfirmation();
        stale = true;
        refreshPending = true;
        monitors.SelectedIndex = -1;
        Append($"Refresh queued: {reason}. No input commands sent.");
        SetStatus("Discovering connected monitors...");
        UpdateControls();
        refreshTimer.Stop();
        refreshTimer.Start();
    }

    private void ReleaseInventory(bool logMessages = true)
    {
        connectionProfiles.Clear();
        profileMonitor = null;
        monitors.Items.Clear();
        if (inventory is null)
            return;
        inventory.Dispose();
        if (logMessages)
            foreach (string message in inventory.Messages)
                Append(message);
        inventory = null;
    }

    private async Task RefreshAsync()
    {
        await RunAsync(async () =>
        {
        SetStatus("Discovering connected monitors...");
        ReleaseInventory();
        RenderMonitorProfile(new MonitorProfile(), null, null);
        allInputsHidden.Text = "Finding monitor model profiles...";
        int generation = displayGeneration;
        inventory = await Task.Run(() => MonitorInventory.Enumerate(communicationLog));
        foreach (string message in inventory.Messages)
            Append(message);
        inventory.Messages.Clear();
        stale = generation != displayGeneration;
        if (stale)
        {
            QueueRefresh("Displays changed during enumeration");
            return;
        }
        foreach (var monitor in inventory.Monitors)
        {
            monitors.Items.Add(monitor);
            Append($"{monitor.Description}\r\nMonitor interface: {monitor.StableId ?? "unavailable"}");
            Append(monitor.IdentityDiagnostics);
        }
        var connected = inventory.Monitors.ToArray();
        var identities = CurrentIdentities();
        if (!databaseAttempted && connected.Any(monitor =>
                MonitorModelLibrary.TypeKey(monitor.StableId, monitor.DisplayName, monitor.Identified) is not null))
            await LoadModelDatabaseAsync();
        if (exiting || generation != displayGeneration)
        {
            QueueRefresh("Displays changed while loading model profiles");
            return;
        }
        defaultSetupPending = connected.Length != 0 && preferences.DefaultMonitorId is null &&
            (defaultSetupPending || !preferences.MonitorSetupCompleted);
        monitors.SelectedIndex = MonitorSelection.Choose(identities, preferences.DefaultMonitorId);
        SetSelectionStatus();
        Append($"Enumerated {inventory.Monitors.Count} physical monitor(s). No input commands sent.");
        }, showErrors: false);
        if (!exiting && !stale)
        {
            PrepareMonitorProfile();
            PresentMonitorSetup();
        }
    }

    private async Task LoadModelDatabaseAsync()
    {
        databaseAttempted = true;
        SetStatus("Loading the monitor model database...");
        try
        {
            var cancellation = updateCancellation.Token;
            modelDatabase = await Task.Run(() => DdcControlDatabase.LoadAsync(SettingsDirectory, cancellation));
            databaseStatus = "ddccontrol-db is available.";
        }
        catch (OperationCanceledException) when (exiting)
        {
            // Closing the app cancels an outstanding download.
        }
        catch (Exception error) when (error is IOException or InvalidDataException or HttpRequestException or
            UnauthorizedAccessException or System.Xml.XmlException or OperationCanceledException)
        {
            databaseStatus = "ddccontrol-db is unavailable. Saved inputs still work.\r\n" +
                "Retry online, or use Advanced > Manual inputs.";
            Append($"Could not load ddccontrol-db: {error.Message}");
        }
    }

    private async Task RetryModelDatabaseAsync()
    {
        await RunAsync(LoadModelDatabaseAsync, showErrors: false);
        if (!stale && !exiting)
        {
            PrepareMonitorProfile(reload: true);
            SetSelectionStatus();
            QueueModelRecommendations();
        }
    }

    private void SetSelectionStatus()
    {
        if (SelectedMonitor is null && switches.Length == 0)
            allInputsHidden.Text = monitors.Items.Count == 0
                ? "Connect a monitor and choose Refresh to find its input settings."
                : "Choose a monitor above to see its input settings.";
        SetStatus(monitors.Items.Count == 0 ? "No connected physical monitor found."
            : SelectedMonitor is null ? "Choose a monitor. No unique saved default is connected."
            : "");
    }

    private string ConfiguredValue(int index) =>
        activeProfile is null ? values[index].Text : activeProfile.Inputs[index].Value;

    private static string? UniqueIdentity(NativeMonitor monitor, int index, IReadOnlyList<string?> identities) =>
        monitor.StableId is not null && MonitorSelection.FindUnique(identities, monitor.StableId) == index
            ? monitor.StableId : null;

    private void PrepareMonitorProfile(bool reload = false)
    {
        NativeMonitor? selected = SelectedMonitor;
        if ((!reload && selected == profileMonitor) || busy || confirming || exiting)
            return;
        if (selected is null)
        {
            RenderMonitorProfile(new MonitorProfile(), null, null);
            SetSelectionStatus();
            return;
        }
        string? identity = UniqueIdentity(selected, monitors.SelectedIndex, CurrentIdentities());
        var matches = DdcControlDatabase.AvailableProfiles(modelDatabase, selected.StableId);
        string? type = MonitorModelLibrary.TypeKey(selected.StableId, selected.DisplayName, selected.Identified);
        var accepted = type is not null ? modelChoices.GetValueOrDefault(type) : null;
        profiles.TryGetValue(identity ?? "", out var saved);
        var profile = type == "SAM773D"
            ? matches[0].Profile
            : connectionProfiles.GetValueOrDefault(selected) ?? (saved is { CanSwitch: true } ? saved
            : accepted ?? (type is not null && IsKnownModelType(type) && !modelChoices.ContainsKey(type)
                ? matches.FirstOrDefault()?.Profile : null) ?? saved ?? new MonitorProfile());
        RenderMonitorProfile(profile, identity, selected, matches: matches);
        Append(selected.DisplayName + ": " + MonitorProfiles.Summary(profile));
    }

    private void UpdateModelProfileActions()
    {
        bool ready = !busy && !confirming && !exiting && SelectedMonitor is { } monitor && monitor == profileMonitor;
        configureManually.Enabled = ready;
        browseModels.Enabled = ready;
        modelProfileChoice.Enabled = ready && modelProfileChoice.Items.Count > 0;
        applyModelProfile.Enabled = modelProfileChoice.Enabled && profileStoreAvailable &&
            modelProfileChoice.SelectedItem is DdcControlProfile chosen && chosen.Id != activeProfile?.DatabaseProfileId;
        retryDatabase.Enabled = !busy && !confirming && !exiting && modelDatabase is null && databaseAttempted;
    }

    private void ApplyChosenModelProfile()
    {
        if (!applyModelProfile.Enabled ||
            SelectedMonitor is not { } monitor || modelProfileChoice.SelectedItem is not DdcControlProfile chosen)
            return;
        ApplyModelMapping(monitor, chosen.Profile);
    }

    private async Task BrowseMonitorModelsAsync()
    {
        if (!browseModels.Enabled || SelectedMonitor is not { } monitor)
            return;
        if (!databaseAttempted)
        {
            await RunAsync(LoadModelDatabaseAsync, showErrors: false);
            if (exiting || SelectedMonitor != monitor)
                return;
            SetSelectionStatus();
        }
        try
        {
            var entries = MonitorModelLibrary.Browse(modelDatabase, MonitorModelLibrary.Load(CustomModelsPath));
            var chosen = useWebUi && !webInitializationFailed
                ? await ShowWebModelDialogAsync(entries, null) : MonitorModelDialogs.Choose(SettingsOwner, entries);
            if (chosen is not null)
                ApplyModelMapping(monitor, chosen.Custom ? MonitorModelLibrary.CopyManualMapping(chosen.Profile) : chosen.Profile,
                    overwriteApproved: useWebUi && !webInitializationFailed);
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or JsonException or InvalidOperationException)
        {
            ReportError(error, ErrorContext.Settings, "Could not browse monitor models", guidance: error.Message);
        }
    }

    private void ApplyModelMapping(NativeMonitor monitor, MonitorProfile profile, bool overwriteApproved = false)
    {
        if (exiting || SelectedMonitor != monitor || profileMonitor != monitor)
            return;
        string? identity = profileIdentity;
        if (!overwriteApproved && activeProfile?.Configured == true && MessageBox.Show(SettingsOwner,
            "Replace your saved inputs with this model profile? You can load the previous inputs under Manual inputs.",
            AppName, MessageBoxButtons.YesNo, MessageBoxIcon.Question, MessageBoxDefaultButton.Button2) != DialogResult.Yes)
            return;
        if (exiting || SelectedMonitor != monitor || profileIdentity != identity)
            return;
        try
        {
            if (identity is not null)
                PersistMonitorProfile(identity, profile);
            else
                connectionProfiles[monitor] = profile;
            RenderMonitorProfile(profile, identity, monitor);
            SetStatus(identity is null
                ? "Model mapping applied for this connection only. No input commands sent."
                : "Model mapping saved for this monitor. No input commands sent.");
            Append($"{MonitorProfiles.Summary(profile)} applied for {monitor.DisplayName}.");
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or InvalidOperationException)
        {
            ReportSettingsFailure(error);
        }
    }

    private void PresentMonitorSetup()
    {
        if (presentingSetup || busy || confirming || exiting || stale || inventory is null ||
            (useWebUi && !webUiReady && !webInitializationFailed) ||
            !Visible || startInTray)
            return;
        var connected = inventory.Monitors.ToArray();
        if (connected.Length == 0)
            return;
        if (!defaultSetupPending)
        {
            QueueModelRecommendations();
            return;
        }
        presentingSetup = true;
        try
        {
            defaultSetupPending = false;
            if (monitors.SelectedIndex < 0)
                monitors.SelectedIndex = 0; // Select for editing only; never silently save a default.
            ShowSettings(preferences.MonitorSetupCompleted ? null : modelProfilesTab);
            if (!preferences.MonitorSetupCompleted)
            {
                var updated = new Preferences
                {
                    DefaultMonitorId = preferences.DefaultMonitorId,
                    SuppressSwitchConfirmation = preferences.SuppressSwitchConfirmation,
                    MonitorSetupCompleted = true,
                    ConfirmedInputs = preferences.ConfirmedInputs,
                    DetailedMonitorLogging = preferences.DetailedMonitorLogging
                };
                WritePreferences(updated);
                preferences = updated;
            }
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or InvalidOperationException)
        {
            ReportSettingsFailure(error);
        }
        finally { presentingSetup = false; }
        QueueModelRecommendations();
    }

    private bool IsKnownModelType(string type) => type == "SAM773D" || modelChoices.ContainsKey(type) ||
        profiles.Any(item => item.Value.CanSwitch &&
            MonitorModelLibrary.TypeKey(item.Key, "", false) == type);

    private async void QueueModelRecommendations() => await PresentModelRecommendationsAsync();

    private async Task PresentModelRecommendationsAsync()
    {
        if (presentingModelRecommendation || presentingSetup || busy || confirming || exiting || stale ||
            !Visible || startInTray || inventory is null || !modelChoicesStoreAvailable || !profileStoreAvailable ||
            (useWebUi && !webUiReady && !webInitializationFailed))
            return;
        presentingModelRecommendation = true;
        int generation = displayGeneration;
        try
        {
            var custom = MonitorModelLibrary.Load(CustomModelsPath);
            foreach (var monitor in inventory.Monitors.ToArray())
            {
                if (exiting || stale || generation != displayGeneration || !Visible)
                    break;
                var recommendation = MonitorModelLibrary.Recommend(modelDatabase, monitor.StableId,
                    monitor.DisplayName, custom, monitor.Identified);
                if (recommendation is null || IsKnownModelType(recommendation.TypeKey))
                    continue;
                bool? accepted;
                string explanation = $"Windows detected {monitor.DisplayName}.\r\n\r\n" +
                    $"Recommended profile: {recommendation.Model.Manufacturer} {recommendation.Model.Model}\r\n" +
                    recommendation.Reason + "\r\n\r\nUse this profile for this display type? " +
                    "This saves input settings without switching the monitor. Mappings are not hardware-verified.";
                if (showModelRecommendation is null && useWebUi && !webInitializationFailed)
                {
                    bool declined = false;
                    var chosen = await ShowWebModelDialogAsync([recommendation.Model], null, explanation,
                        () => declined = true);
                    accepted = chosen is not null ? true : declined ? false : null;
                }
                else
                {
                    confirming = true;
                    UpdateControls();
                    try
                    {
                        accepted = showModelRecommendation is not null
                            ? await showModelRecommendation(monitor, recommendation)
                            : MessageBox.Show(this, explanation, "New display type", MessageBoxButtons.YesNo,
                                MessageBoxIcon.Question, MessageBoxDefaultButton.Button2) == DialogResult.Yes;
                    }
                    finally
                    {
                        confirming = false;
                        UpdateControls();
                        if (exiting && closeWhenIdle)
                            Close();
                    }
                }
                if (accepted is null || exiting || stale || generation != displayGeneration || !Visible ||
                    inventory?.Monitors.Contains(monitor) != true)
                    break;
                var updated = new Dictionary<string, MonitorProfile?>(modelChoices, StringComparer.OrdinalIgnoreCase)
                {
                    [recommendation.TypeKey] = accepted.Value
                        ? recommendation.Model.Custom ? MonitorModelLibrary.CopyManualMapping(recommendation.Model.Profile)
                            : InputTesting.Clone(recommendation.Model.Profile)
                        : null
                };
                WriteSettings(ModelChoicesPath, updated);
                modelChoices = updated;
                if (SelectedMonitor is { } selected &&
                    MonitorModelLibrary.TypeKey(selected.StableId, selected.DisplayName, selected.Identified) == recommendation.TypeKey)
                    PrepareMonitorProfile(reload: true);
                Append(accepted.Value
                    ? $"Accepted recommended model for {recommendation.TypeKey}: {recommendation.Model}."
                    : $"Declined recommended model for {recommendation.TypeKey}. Choose a model or custom inputs in Settings.");
            }
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or JsonException or InvalidOperationException)
        {
            modelChoicesStoreAvailable = false;
            ReportError(error, ErrorContext.Settings, "Could not recommend or save a monitor model",
                showDialog: false, guidance: error.Message);
        }
        finally
        {
            presentingModelRecommendation = false;
        }
    }

    internal void CompleteMonitorSetup(DialogResult answer, int selectedIndex)
    {
        defaultSetupPending = false;
        try
        {
            var updated = new Preferences
            {
                DefaultMonitorId = preferences.DefaultMonitorId,
                SuppressSwitchConfirmation = preferences.SuppressSwitchConfirmation,
                MonitorSetupCompleted = true,
                ConfirmedInputs = preferences.ConfirmedInputs,
                DetailedMonitorLogging = preferences.DetailedMonitorLogging
            };
            WritePreferences(updated);
            preferences = updated;
            if (selectedIndex >= 0 && answer is DialogResult.OK or DialogResult.Retry)
            {
                monitors.SelectedIndex = selectedIndex;
                if (answer == DialogResult.OK)
                    SaveDefault();
                else
                    ShowSettings(manualInputsTab);
            }
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            ReportSettingsFailure(error);
        }
    }

    internal void RenderMonitorProfile(MonitorProfile profile, string? identity, NativeMonitor? monitor,
        MonitorProfile? editor = null, IReadOnlyList<DdcControlProfile>? matches = null)
    {
        MonitorProfiles.Validate(profile);
        if (profile.Source == InputConfigurationSource.Advertised)
        {
            profile = InputTesting.Clone(profile);
            foreach (var input in profile.Inputs)
                if (InputValue.TryParse(input.Value, out uint value) &&
                    input.Name.Equals($"Input 0x{value:X4}", StringComparison.OrdinalIgnoreCase))
                    input.Name = MonitorProfiles.NextInputName(profile.Inputs.Select(item => item.Name));
        }
        var editorProfile = editor ?? profile;
        MonitorProfiles.Validate(editorProfile);
        if (matches is not null || monitor != profileMonitor || monitor is null)
        {
            modelProfileChoice.Items.Clear();
            modelProfileChoice.Items.AddRange(matches?.Cast<object>().ToArray() ?? []);
        }
        if (profileMonitor != monitor || !string.Equals(profileIdentity, identity, StringComparison.Ordinal))
            webProfileMonitorRevision++;
        webProfileRevision++;
        activeProfile = profile;
        profileMonitor = monitor;
        profileIdentity = identity;
        BuildProfileEditor();
        mainInputs.SuspendLayout();
        try
        {
            foreach (var button in switches)
            {
                mainInputs.Controls.Remove(button);
                button.Dispose();
            }
            foreach (var item in trayInputs)
            {
                trayMenu.Items.Remove(item);
                item.Dispose();
            }
            var configured = profile.CanSwitch ? profile.Inputs : [];
            inputNames = configured.Select(input => input.Id).ToArray();
            displayNames = configured.Select(input => input.Name).ToArray();
            visibleInputs = configured.Select(input => input.Visible).ToArray();
            switches = new Button[configured.Count];
            trayInputs = new ToolStripMenuItem[configured.Count];
            int visibleCount = visibleInputs.Count(value => value);
            for (int i = 0; i < switches.Length; i++)
            {
                int index = i;
                var button = MakeInputButton(displayNames[i]);
                DescribeButton(button, "Switch the selected monitor to " + displayNames[i] + ".");
                button.Click += async (_, _) => await SwitchAsync(index);
                button.FontChanged += (_, _) => SizeInputButtons(mainInputs);
                switches[i] = button;
                trayInputs[i] = new ToolStripMenuItem(displayNames[i].Replace("&", "&&"))
                {
                    AccessibleName = "Switch to " + displayNames[i], Visible = visibleInputs[i]
                };
                trayInputs[i].Click += async (_, _) => await SwitchAsync(index);
                trayMenu.Items.Insert(2 + i, trayInputs[i]);
            }
            allInputsHidden.Text = !profile.CanSwitch
                ? profile.Inputs.Count == 0 && modelProfileChoice.Items.Count > 0
                    ? "A model profile is available. Accept the recommendation or choose a profile under Advanced > Model profiles."
                    : (monitor is { Identified: false } ? "Windows couldn't identify this monitor's model.\r\n" : "") +
                    MonitorProfiles.ReviewExplanation(profile)
                : switches.Length == 0
                ? "No inputs configured. Open Settings > Advanced > Manual inputs to add them."
                : "All inputs are hidden. Open Settings > Advanced > Manual inputs to show them again.";
            trayAllInputsHidden.Text = !profile.CanSwitch
                ? "Review input settings in the main window"
                : switches.Length == 0
                ? "No inputs configured - Advanced > Manual inputs" : "All inputs hidden - Advanced > Manual inputs";
            trayAllInputsHidden.Visible = visibleCount == 0;
            ReflowInputButtons();
        }
        finally { mainInputs.ResumeLayout(performLayout: true); }
        profileGrid.Rows.Clear();
        foreach (var input in editorProfile.Inputs)
        {
            int row = profileGrid.Rows.Add(input.Name, input.Value, input.Visible, TestSummary(input));
            profileGrid.Rows[row].Tag = input.Id;
        }
        profileExplanation.Text = "Query and validate all inputs in one guided setup. Tests intentionally switch the display " +
            "and ask whether the input changed. Confirmed inputs save automatically; confirmed failures are removed.\r\n" +
            "To add inputs yourself, enter names and VCP values in the blank row, check the review box, and save.\r\n" +
            "Saving doesn't switch inputs. Blank values disable an input.\r\n" +
            MonitorProfiles.Summary(editorProfile) +
            (identity is null ? "\r\nNo unique monitor identity: these settings last only for this connection." : "");
        inquiryResult.Visible = false;
        reviewInputs.Checked = editorProfile.Configured;
        var choices = modelProfileChoice.Items.Cast<DdcControlProfile>().ToList();
        int activeChoice = choices.FindIndex(choice => choice.Id == profile.DatabaseProfileId);
        modelProfileChoice.SelectedIndex = activeChoice >= 0 ? activeChoice : choices.Count > 0 ? 0 : -1;
        string modelStatus = monitor is null ? $"Choose a connected monitor.\r\n{databaseStatus}"
            : identity is null ? "Windows couldn't uniquely identify this monitor."
            : choices.Count > 0 ? $"Recommended default: {choices[0]}" +
                (choices.Count > 1 ? "\r\nSelect another profile if the default doesn't work." : "")
            : modelDatabase is null ? databaseStatus
            : profile.CanSwitch ? "Using saved model settings. Browse models to choose another profile."
            : "No input mapping for this monitor. Set up its inputs manually.";
        modelProfileStatus.Text = profile.CanSwitch
            ? $"{MonitorProfiles.Summary(profile)}\r\n{modelStatus}" : modelStatus;
        UpdateControls();
        SizeSettingsWindow();
    }

    private void BuildProfileEditor()
    {
        if (profileEditorReady)
            return;
        profileEditorReady = true;
        var namesPage = manualInputsTab;
        foreach (Control control in namesPage.Controls.Cast<Control>().ToArray())
            control.Dispose();
        var panel = new TableLayoutPanel
        {
            Dock = DockStyle.Top, AutoSize = true, ColumnCount = 1, RowCount = 5,
            BackColor = Color.White, Padding = new Padding(12)
        };
        panel.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        panel.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        panel.RowStyles.Add(new RowStyle(SizeType.Absolute, 180));
        panel.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        panel.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        panel.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        panel.Controls.Add(profileExplanation, 0, 0);
        profileGrid.Columns.Add(new DataGridViewTextBoxColumn
        {
            Name = "InputName", HeaderText = "Input name", MaxInputLength = InputDisplayNames.MaximumLength
        });
        profileGrid.Columns.Add(new DataGridViewTextBoxColumn { Name = "Value", HeaderText = "VCP 0x60 value" });
        profileGrid.Columns.Add(new DataGridViewCheckBoxColumn { Name = "ShowInput", HeaderText = "Show" });
        profileGrid.Columns.Add(new DataGridViewTextBoxColumn { Name = "TestResult", HeaderText = "Test evidence", ReadOnly = true });
        profileGrid.DefaultValuesNeeded += (_, e) =>
        {
            e.Row.Cells[0].Value = MonitorProfiles.NextInputName(profileGrid.Rows.Cast<DataGridViewRow>()
                .Where(row => !row.IsNewRow).Select(row => Convert.ToString(row.Cells[0].Value) ?? ""));
            e.Row.Cells[2].Value = true;
        };
        profileGrid.DefaultCellStyle.ForeColor = Ink;
        profileGrid.DefaultCellStyle.BackColor = Color.White;
        profileGrid.DefaultCellStyle.SelectionBackColor = Accent;
        profileGrid.DefaultCellStyle.SelectionForeColor = Color.White;
        profileGrid.DefaultCellStyle.Padding = new Padding(4, 2, 4, 2);
        profileGrid.AlternatingRowsDefaultCellStyle.BackColor = Canvas;
        profileGrid.ColumnHeadersDefaultCellStyle.BackColor = Canvas;
        profileGrid.ColumnHeadersDefaultCellStyle.ForeColor = Ink;
        profileGrid.ColumnHeadersDefaultCellStyle.Font = new Font(Font, FontStyle.Bold);
        profileGrid.ColumnHeadersDefaultCellStyle.SelectionBackColor = Canvas;
        profileGrid.ColumnHeadersDefaultCellStyle.SelectionForeColor = Ink;
        profileGrid.ColumnHeadersHeightSizeMode = DataGridViewColumnHeadersHeightSizeMode.AutoSize;
        profileGrid.RowHeadersDefaultCellStyle.BackColor = Canvas;
        profileGrid.RowHeadersDefaultCellStyle.ForeColor = Ink;
        profileGrid.RowTemplate.Height = (int)Math.Ceiling(30 * DeviceDpi / 96d);
        profileGrid.Columns[0].FillWeight = 35;
        profileGrid.Columns[1].FillWeight = 25;
        profileGrid.Columns[2].FillWeight = 10;
        profileGrid.Columns[3].FillWeight = 30;
        panel.Controls.Add(profileGrid, 0, 1);
        var actions = MakeSettingsActions();
        var saveProfile = MakeButton("Save monitor inputs");
        saveProfile.Click += (_, _) => SaveMonitorProfile();
        AddSettingsAction(actions, saveProfile, "Save names, visibility and values for this monitor. Does not switch inputs.");
        var saveCustom = MakeButton("Save as custom model...");
        saveCustom.Click += async (_, _) => await SaveCustomModelAsync();
        AddSettingsAction(actions, saveCustom,
            "Save reviewed input names and values in the local library for reuse on other monitors.");
        var query = MakeButton("Query and validate inputs...");
        query.Click += async (_, _) => await QueryAndValidateInputsAsync();
        AddSettingsAction(actions, query,
            "Query candidate values, then test all inputs and confirm each result. Validated inputs save automatically.");
        var resume = MakeButton("Resume input validation...");
        resume.Click += async (_, _) => await QueryAndValidateInputsAsync(resume: true);
        AddSettingsAction(actions, resume, "Continue this monitor's saved validation after reconnecting or restarting.");
        var restore = MakeButton("Restore previous inputs");
        restore.Click += (_, _) => RestorePreviousProfile();
        AddSettingsAction(actions, restore, "Load the previous saved profile for review. Save again to apply it.");
        var inputDefault = MakeButton("Use as default");
        inputDefault.Click += (_, _) => SaveDefault();
        AddSettingsAction(actions, inputDefault, "Remember this monitor as the default. Does not switch inputs.");
        if (legacyProfile is not null)
        {
            var import = MakeButton("Use previous settings");
            import.Click += (_, _) => UseLegacyProfile(usePreset: false);
            AddSettingsAction(actions, import,
                "Import your previous configuration for this selected monitor only. Choose Save monitor inputs to keep it.");
        }
        panel.Controls.Add(inquiryResult, 0, 2);
        panel.Controls.Add(reviewInputs, 0, 3);
        panel.Controls.Add(actions, 0, 4);
        namesPage.Controls.Add(panel);
    }

    private void UseLegacyProfile(bool usePreset)
    {
        if (SelectedMonitor is null || SelectedMonitor != profileMonitor || busy || exiting)
            return;
        var profile = usePreset
            ? MonitorProfiles.FromLegacy(InputSettings.Resolve(null), InputDisplayNames.Resolve(null),
                InputVisibility.Resolve(null))
            : legacyProfile ?? throw new InvalidOperationException("No previous input configuration is available.");
        RenderMonitorProfile(new MonitorProfile { Inputs = profile.Inputs }, profileIdentity, profileMonitor);
        SetStatus("Configuration imported for this monitor. Choose Save monitor inputs to keep it.");
    }

    private static string MonitorFileKeyFor(string identity) => Convert.ToHexString(
        System.Security.Cryptography.SHA256.HashData(System.Text.Encoding.UTF8.GetBytes(identity.ToUpperInvariant())));
    private string MonitorFileKey => MonitorFileKeyFor(profileIdentity
        ?? throw new InvalidOperationException("This monitor has no unique identity."));
    private string TestSessionPath => Path.Combine(SettingsDirectory, "input-tests", MonitorFileKey + ".json");
    private string ProfileRecoveryPath => Path.Combine(SettingsDirectory, "profile-recovery", MonitorFileKey + ".json");

    private static string TestSummary(MonitorInput input)
    {
        var attempt = input.TestEvidence.LastOrDefault();
        return attempt is null ? "Not tested" : attempt.Outcome + $" ({input.TestEvidence.Count} attempt(s))";
    }

    private MonitorProfile ReadProfileEditor()
    {
        if (!profileGrid.EndEdit())
            throw new InvalidOperationException("Finish editing inputs before continuing.");
        var edited = new MonitorProfile { Source = InputConfigurationSource.Unknown };
        foreach (DataGridViewRow row in profileGrid.Rows)
        {
            if (row.IsNewRow)
                continue;
            string id = row.Tag as string ?? Guid.NewGuid().ToString("N");
            row.Tag = id;
            var input = new MonitorInput
            {
                Id = id,
                Name = Convert.ToString(row.Cells[0].Value)?.Trim() ?? "",
                Value = Convert.ToString(row.Cells[1].Value)?.Trim() ?? "",
                Visible = row.Cells[2].Value is not bool show || show
            };
            edited.Inputs.Add(input);
        }
        return MonitorProfiles.PrepareEditedProfile(edited, activeProfile);
    }

    private async Task QueryAndValidateInputsAsync(bool resume = false)
    {
        NativeMonitor? selected = SelectedMonitor;
        if (selected is null || selected != profileMonitor || busy || confirming || exiting)
            return;
        if (useWebUi && !webInitializationFailed)
        {
            await BeginWebInputValidationAsync(selected, resume);
            return;
        }
        try
        {
            EnsureProfileStoreAvailable();
            var baseline = InputTesting.Clone(activeProfile ?? new MonitorProfile());
            var existing = ReadProfileEditor();
            int generation = displayGeneration;
            bool Current() => !exiting && !stale && displayGeneration == generation && profileMonitor == selected;
            if (!resume)
            {
                bool queried = false;
                await RunAsync(async () =>
                {
                    SetStatus("Querying this monitor before input validation...");
                    var result = await queryInputs(selected, Current, updateCancellation.Token);
                    foreach (string line in result.Diagnostics)
                        Append(line);
                    if (!Current())
                        throw new InvalidOperationException("The connection changed. No discovered values were applied.");
                    ApplyInquiryResult(existing, result, selected);
                    queried = true;
                });
                if (!queried || !Current())
                    return;
                existing = ReadProfileEditor();
            }
            if (profileIdentity is null)
                throw new InvalidOperationException(
                    "Input validation needs a unique monitor identity to save results safely. Review the queried values manually.");
            string identity = profileIdentity;
            string path = TestSessionPath;
            InputTestSession session;
            if (resume)
            {
                session = InputTesting.Load(path, identity);
                if (baseline.CanSwitch)
                {
                    foreach (var input in existing.Inputs)
                        if (!session.Original.Inputs.Any(original => original.Id == input.Id &&
                            ((InputValue.TryParse(original.Value, out uint before) &&
                                InputValue.TryParse(input.Value, out uint after) && before == after) ||
                                original.Value.Trim().Length == 0 && input.Value.Trim().Length == 0) &&
                            (original.Name == input.Name || session.Candidates.Any(candidate =>
                                candidate.Input.Id == input.Id && candidate.Input.Name == input.Name))))
                            throw new InvalidOperationException(
                                "The input configuration changed since these tests. Start a new query and validation instead.");
                }
                else
                    InputTesting.Propose(session, false, existing);
            }
            else
            {
                var ids = existing.Inputs.Where(input => InputValue.TryParse(input.Value, out _))
                    .GroupBy(input => { InputValue.TryParse(input.Value, out uint value); return value; })
                    .Select(group => group.First().Id).ToArray();
                if (ids.Length == 0)
                {
                    string guidance = "No input values are available to test. The selected display may not support " +
                        "DDC/CI input reporting, or communication may have failed. Check its DDC/CI setting and connection, " +
                        "or add input values from its documentation and try again.";
                    inquiryResult.Text += "\r\n" + guidance;
                    SizeSettingsWindow();
                    SetStatus(guidance);
                    return;
                }
                session = InputTesting.Create(identity, existing, ids);
                if (File.Exists(path))
                    File.Copy(path, path + "." + DateTime.UtcNow.ToString("yyyyMMddHHmmss") +
                        "." + Guid.NewGuid().ToString("N") + ".previous.json");
            }
            InputTesting.Save(path, session);
            confirming = true;
            bool validatedSaved = false;
            UpdateControls();
            try
            {
                using var dialog = new InputTestDialog(session, selected, Current,
                    () => InputTesting.Save(path, session), validated =>
                    {
                        PersistMonitorProfile(identity, validated, saveRecovery: !resume && !validatedSaved);
                        validatedSaved = true;
                        if (Current())
                            RenderMonitorProfile(validated, identity, selected);
                    }, Font, Icon, baseline);
                showInputTests(dialog, SettingsOwner);
                if (!validatedSaved && baseline.CanSwitch && Current())
                {
                    RenderMonitorProfile(baseline, identity, selected, existing);
                    inquiryResult.Visible = !resume;
                    SizeSettingsWindow();
                }
                SetStatus(validatedSaved
                    ? "Validated inputs are saved. Unconfirmed candidates remain in Resume input validation."
                    : "No new validated inputs saved. Existing settings and the validation journal are retained.");
                Append("Input validation journal: " + path);
            }
            finally
            {
                confirming = false;
                UpdateControls();
                if (refreshPending)
                    refreshTimer.Start();
                if (closeWhenIdle)
                    Close();
            }
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or JsonException or InvalidOperationException)
        {
            ReportError(error, ErrorContext.Settings, "Input validation failed",
                guidance: error is InvalidOperationException ? error.Message : null);
        }
    }

    private async Task BeginWebInputValidationAsync(NativeMonitor selected, bool resume)
    {
        try
        {
            EnsureProfileStoreAvailable();
            var baseline = InputTesting.Clone(activeProfile ?? new MonitorProfile());
            var existing = ReadProfileEditor();
            int generation = displayGeneration;
            bool Current() => !exiting && !stale && displayGeneration == generation &&
                profileMonitor == selected && SelectedMonitor == selected;
            if (!resume)
            {
                bool queried = false;
                await RunAsync(async () =>
                {
                    SetStatus("Querying this monitor before input validation...");
                    var result = await queryInputs(selected, Current, updateCancellation.Token);
                    foreach (string line in result.Diagnostics)
                        Append(line);
                    if (!Current())
                        throw new InvalidOperationException("The connection changed. No discovered values were applied.");
                    ApplyInquiryResult(existing, result, selected);
                    queried = true;
                });
                if (!queried || !Current())
                    return;
                existing = ReadProfileEditor();
            }
            if (profileIdentity is not { } identity)
                throw new InvalidOperationException("Validation requires a unique monitor identity. Review and save the input values manually.");
            string path = TestSessionPath;
            InputTestSession session;
            if (resume)
            {
                session = InputTesting.Load(path, identity);
                if (!baseline.CanSwitch)
                    InputTesting.Propose(session, false, existing);
                else if (existing.Inputs.Any(input => !session.Original.Inputs.Any(original =>
                    original.Id == input.Id && InputValue.TryParse(original.Value, out uint before) &&
                    InputValue.TryParse(input.Value, out uint after) && before == after)))
                    throw new InvalidOperationException("The input configuration changed. Start a new query and validation.");
            }
            else
            {
                var ids = existing.Inputs.Where(input => InputValue.TryParse(input.Value, out _))
                    .GroupBy(input => { InputValue.TryParse(input.Value, out uint value); return value; })
                    .Select(group => group.First().Id).ToArray();
                if (ids.Length == 0)
                {
                    SetStatus("No input values are available to test. Check the monitor's DDC/CI setting or enter documented values.");
                    return;
                }
                session = InputTesting.Create(identity, existing, ids);
                if (File.Exists(path))
                    File.Copy(path, path + "." + Guid.NewGuid().ToString("N") + ".previous.json");
            }
            InputTesting.Save(path, session);
            bool validatedSaved = false;
            webInputTestId++;
            webInputTestsStopping = false;
            webInputTests = new WebInputTestController(session, selected, Current,
                () => InputTesting.Save(path, session), baseline, PublishWebState, saveValidated: validated =>
                {
                    PersistMonitorProfile(identity, validated, saveRecovery: !resume && !validatedSaved);
                    validatedSaved = true;
                    if (Current())
                        RenderMonitorProfile(validated, identity, selected);
                });
            confirming = true;
            UpdateControls();
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or InvalidOperationException or JsonException)
        {
            ReportError(error, ErrorContext.Settings, "Input validation failed", guidance: error.Message);
        }
    }

    internal void ApplyInquiryResult(MonitorProfile existing, MonitorInputInquiry result, NativeMonitor selected)
    {
        var merged = existing;
        if (result.Advertised is not null)
            merged = InputTesting.MergeInquiry(merged, result.Advertised);
        if (result.Current is uint current && current <= ushort.MaxValue)
            merged = InputTesting.MergeInquiry(merged, new MonitorProfile
            {
                Inputs = [new MonitorInput { Id = $"0x{current:X4}", Name = "Current input", Value = $"0x{current:X4}" }]
            });
        if (result.Advertised is not null || result.Current is not null)
            RenderMonitorProfile(activeProfile ?? existing, profileIdentity, selected, merged);
        inquiryResult.Text = result.Summary();
        inquiryResult.Visible = true;
        SizeSettingsWindow();
        SetStatus(result.Advertised is null || result.Current is null
            ? "Monitor inquiry incomplete. See Manual inputs and Diagnostics for details. Nothing has been saved or switched."
            : "Inquiry complete. Candidates require review and testing. Nothing has been saved or switched.");
    }

    private void RestorePreviousProfile()
    {
        if (busy || confirming || exiting || SelectedMonitor is null || SelectedMonitor != profileMonitor)
            return;
        try
        {
            var restored = JsonSerializer.Deserialize<MonitorProfile>(File.ReadAllText(ProfileRecoveryPath))
                ?? throw new InvalidOperationException("The previous profile is empty.");
            MonitorProfiles.Validate(restored);
            restored.Source = InputConfigurationSource.Unknown;
            restored.DatabaseProfileId = null;
            RenderMonitorProfile(activeProfile ?? new MonitorProfile(), profileIdentity, profileMonitor, restored);
            SetStatus("Previous inputs loaded for review. Save monitor inputs to apply them.");
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or JsonException or InvalidOperationException)
        {
            ReportSettingsFailure(error);
        }
    }

    private void EnsureProfileStoreAvailable()
    {
        if (!profileStoreAvailable)
            throw new InvalidOperationException(
                "Saved monitor profiles could not be loaded. Repair or back up monitor-profiles.json before saving.");
    }

    private async Task SaveCustomModelAsync()
    {
        if (busy || confirming || exiting || SelectedMonitor is null || SelectedMonitor != profileMonitor)
            return;
        try
        {
            if (!reviewInputs.Checked)
                throw new InvalidOperationException("Review the input names and values, then check the input-review box.");
            var mapping = MonitorModelLibrary.CopyManualMapping(ReadProfileEditor());
            var model = useWebUi && !webInitializationFailed
                ? await ShowWebModelDialogAsync([], mapping) : MonitorModelDialogs.NameCustom(SettingsOwner, mapping);
            if (model is null || exiting)
                return;
            MonitorModelLibrary.Validate(model);
            var models = MonitorModelLibrary.Load(CustomModelsPath);
            int existing = models.FindIndex(item => item.Manufacturer.Equals(model.Manufacturer, StringComparison.OrdinalIgnoreCase) &&
                item.Model.Equals(model.Model, StringComparison.OrdinalIgnoreCase));
            if (existing >= 0)
            {
                if ((!useWebUi || webInitializationFailed) &&
                    MessageBox.Show(SettingsOwner, "Replace this custom model's input mapping?", AppName, MessageBoxButtons.YesNo,
                    MessageBoxIcon.Question, MessageBoxDefaultButton.Button2) != DialogResult.Yes || exiting)
                    return;
                models[existing] = model;
            }

            else
                models.Add(model);
            WriteSettings(CustomModelsPath, models);
            SetStatus($"Saved custom model: {model.Manufacturer} {model.Model}.");
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or JsonException or InvalidOperationException)
        {
            ReportError(error, ErrorContext.Settings, "Could not save custom monitor model", guidance: error.Message);
        }
    }

    private async Task<MonitorModelEntry?> ShowWebModelDialogAsync(MonitorModelEntry[] entries, MonitorProfile? mapping,
        string? recommendation = null, Action? onDeclined = null)
    {
        if (webModelDialog is not null || confirming || busy)
            throw new InvalidOperationException("Another confirmation is already active.");
        webModelEntries = entries;
        webCustomModelMapping = mapping;
        webModelDialogDeclined = onDeclined;
        webModelDialogResult = new(TaskCreationOptions.RunContinuationsAsynchronously);
        webModelDialog = new(++webModelDialogId, mapping is not null,
            entries.Select((entry, index) => new WebModelOption(index, entry.Manufacturer, entry.ToString())).ToArray(), recommendation);
        confirming = true;
        UpdateControls();
        try { return await webModelDialogResult.Task; }
        finally
        {
            webModelDialog = null;
            webModelEntries = [];
            webCustomModelMapping = null;
            webModelDialogDeclined = null;
            webModelDialogResult = null;
            confirming = false;
            UpdateControls();
            if (exiting && closeWhenIdle)
                Close();
        }
    }

    private void PersistMonitorProfile(string identity, MonitorProfile profile, string? path = null, bool saveRecovery = true)
    {
        EnsureProfileStoreAvailable();
        MonitorProfiles.Validate(profile);
        var updated = new Dictionary<string, MonitorProfile>(profiles, StringComparer.OrdinalIgnoreCase)
        {
            [identity] = profile
        };
        string key = MonitorFileKeyFor(identity);
        var previous = profiles.GetValueOrDefault(identity) ??
            (profileIdentity == identity && activeProfile is { CanSwitch: true } ? activeProfile : null);
        if (saveRecovery && previous is not null)
            WriteSettings(Path.Combine(SettingsDirectory, "profile-recovery", key + ".json"), previous);
        WriteSettings(path ?? ProfilesPath, updated);
        profiles = updated;
    }

    internal void SaveMonitorProfile(string? path = null)
    {
        try
        {
            if (activeProfile is null || busy || confirming || exiting || SelectedMonitor is null ||
                SelectedMonitor != profileMonitor)
                throw new InvalidOperationException("Select a connected monitor before saving inputs.");
            if (!profileGrid.EndEdit())
                throw new InvalidOperationException("Finish editing the input configuration before saving.");
            if (!reviewInputs.Checked)
                throw new InvalidOperationException("Review the input names and values, then check the input-review box before saving.");
            var edited = ReadProfileEditor();
            edited.Source = InputConfigurationSource.UserConfigured;
            if (profileIdentity is not null)
                PersistMonitorProfile(profileIdentity, edited, path);
            RenderMonitorProfile(edited, profileIdentity, profileMonitor);
            if (profileIdentity is null && profileMonitor is not null)
                connectionProfiles[profileMonitor] = edited;
            SetStatus(profileIdentity is null
                ? "Input configuration applied for this connection only; no unique monitor identity is available."
                : "Monitor inputs saved.");
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or InvalidOperationException)
        {
            ReportSettingsFailure(error);
        }
    }

    private Task DiagnosticsAsync()
    {
        NativeMonitor? selected = SelectedMonitor;
        if (selected is null)
            return Task.CompletedTask;
        return RunAsync(async () =>
        {
            SetStatus("Reading monitor diagnostics...");
            Append("Read-only diagnostics for " + selected.Description);
            Append(selected.IdentityDiagnostics);
            Append("Input source: " + (activeProfile is null ? "none" : MonitorProfiles.Summary(activeProfile)));
            var result = await Task.Run(() =>
            {
                var lines = new List<string>();
                bool failed = false;
                try
                {
                    uint current = selected.ReadInput();
                    lines.Add($"VCP 0x60 current value: {current} (0x{current:X4}). " +
                        "A read does not establish the write mapping.");
                }
                catch (Win32Exception ex) { failed = true; lines.Add(ex.Message); }
                catch (InvalidOperationException ex) { failed = true; lines.Add(ex.Message); }
                try
                {
                    lines.Add("Raw capabilities (may be misleading):\r\n" + selected.ReadCapabilities());
                }
                catch (Win32Exception ex) { failed = true; lines.Add(ex.Message); }
                catch (InvalidOperationException ex) { failed = true; lines.Add(ex.Message); }
                return (lines, failed);
            });
            foreach (string line in result.lines)
                Append(line);
            SetStatus(stale ? "Monitor connection changed. Refreshing..."
                : result.failed ? "Some reads failed. See Settings > Advanced > Diagnostics for details."
                : "Diagnostics complete. No input commands sent.");
        });
    }

    private async Task SwitchAsync(int index)
    {
        NativeMonitor? selected = SelectedMonitor;
        if (!visibleInputs[index] || busy || confirming || exiting || selected is null ||
            !InputValue.TryParse(ConfiguredValue(index), out uint value) ||
            activeProfile is not { CanSwitch: true } || profileMonitor != selected)
            return;
        int generation = displayGeneration;
        string? identity = UniqueIdentity(selected, monitors.SelectedIndex, CurrentIdentities());
        bool requiresConfirmation = !preferences.IsInputConfirmed(identity, value);
        DialogResult answer;
        confirming = true;
        UpdateControls();
        try
        {
            if (preferences.SuppressSwitchConfirmation || !requiresConfirmation)
            {
                answer = DialogResult.Yes;
            }
            else
            {
                var confirmation = await ConfirmInputSwitchAsync(selected, index, value);
                answer = confirmation.Result;
                if (confirmation.SuppressFuture != preferences.SuppressSwitchConfirmation)
                {
                    var updated = new Preferences
                    {
                        DefaultMonitorId = preferences.DefaultMonitorId,
                        SuppressSwitchConfirmation = confirmation.SuppressFuture,
                        MonitorSetupCompleted = preferences.MonitorSetupCompleted,
                        ConfirmedInputs = preferences.ConfirmedInputs,
                        DetailedMonitorLogging = preferences.DetailedMonitorLogging
                    };
                    WritePreferences(updated);
                    preferences = updated;
                    Append("Saved input confirmation preference.");
                }
            }
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            ReportSettingsFailure(error);
            return;
        }
        finally
        {
            confirming = false;
            UpdateControls();
            if (exiting && closeWhenIdle)
                Close();
        }
        if (answer != DialogResult.Yes || exiting)
            return;
        if (stale || generation != displayGeneration || SelectedMonitor != selected)
        {
            QueueRefresh("Connection changed during confirmation");
            return;
        }
        if (requiresConfirmation)
        {
            if (!Visible || startInTray)
                ShowMainWindow();
            await EnsureWebUiReadyAsync();
            if (exiting || stale || !Visible || generation != displayGeneration || SelectedMonitor != selected)
                return;
        }
        await RunAsync(async () =>
        {
            SetStatus(requiresConfirmation ? "Reading the previous input before switching..." : "Sending input command...");
            Append($"Switch request: VCP 0x60 = 0x{value:X4} to {selected.Description}.");
            bool completed = false;
            bool suppressFuture = false;
            try
            {
                bool kept = await InputSwitch.SendWithRollbackAsync(selected, value, requiresConfirmation,
                    async previous =>
                    {
                        SetStatus("Confirm the new input within 10 seconds, or it will be restored.");
                        var response = await ConfirmSwitchedInputAsync(selected, index, value, previous);
                        suppressFuture = response.SuppressFuture;
                        return response.Result == DialogResult.Yes && !exiting && !stale &&
                            generation == displayGeneration && SelectedMonitor == selected;
                    },
                    () => !exiting && !stale && generation == displayGeneration,
                    readInput, sendInput);
                completed = true;
                Append(kept ? $"Kept input 0x{value:X4}. Windows command acceptance is not physical verification."
                    : "Input was not confirmed. Windows accepted the command to restore the previous input.");
                if (!stale)
                    SetStatus(kept ? "Input command kept." : "Previous input restore command sent.");
                if (kept && suppressFuture && identity is not null)
                {
                    var confirmed = new Dictionary<string, List<uint>>(preferences.ConfirmedInputs, StringComparer.OrdinalIgnoreCase);
                    confirmed[identity] = confirmed.GetValueOrDefault(identity, []).Append(value).Distinct().ToList();
                    var updated = new Preferences
                    {
                        DefaultMonitorId = preferences.DefaultMonitorId,
                        SuppressSwitchConfirmation = preferences.SuppressSwitchConfirmation,
                        MonitorSetupCompleted = preferences.MonitorSetupCompleted,
                        DetailedMonitorLogging = preferences.DetailedMonitorLogging,
                        ConfirmedInputs = confirmed
                    };
                    try
                    {
                        WritePreferences(updated);
                        preferences = updated;
                        Append("Saved confirmation opt-out for this monitor and input.");
                    }
                    catch (Exception error) when (error is IOException or UnauthorizedAccessException or InvalidOperationException)
                    {
                        ReportError(error, ErrorContext.Settings, "Could not save the input confirmation preference", showDialog: false);
                    }
                }
            }
            finally
            {
                if (!completed && !refreshPending)
                {
                    stale = true;
                    SetStatus("The command failed. Refresh displays before trying again.");
                }
            }
        });
    }

    private (DialogResult Result, bool SuppressFuture) ConfirmInputSwitch(
        NativeMonitor monitor, int index, uint value)
    {
        var (dialog, suppress) = CreateInputConfirmation(monitor.DisplayName, index, value);
        using (dialog)
        {
            DialogResult result = dialog.ShowDialog(Visible ? this : null);
            return (result, suppress.Checked);
        }
    }

    internal (Form Dialog, CheckBox Suppress) CreateInputConfirmation(
        string displayName, int index, uint value, uint? previous = null)
    {
        string inputName = displayNames[index];
        var dialog = new Form
        {
            Text = "Confirm input switch",
            Font = Font,
            BackColor = Color.White,
            ForeColor = Ink,
            AutoScaleMode = AutoScaleMode.Dpi,
            AutoSize = true,
            AutoSizeMode = AutoSizeMode.GrowAndShrink,
            FormBorderStyle = FormBorderStyle.FixedDialog,
            MaximizeBox = false,
            MinimizeBox = false,
            ShowInTaskbar = false,
            StartPosition = Visible ? FormStartPosition.CenterParent : FormStartPosition.CenterScreen,
            Icon = Icon
        };
        var content = new TableLayoutPanel
        {
            Dock = DockStyle.Top,
            AutoSize = true,
            AutoSizeMode = AutoSizeMode.GrowAndShrink,
            Padding = new Padding(24),
            ColumnCount = 1,
            RowCount = 4
        };
        content.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        content.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        content.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        content.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        content.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        content.Controls.Add(new Label
        {
            Text = previous is not null ? $"Keep {inputName}?" : $"Switch to {inputName}?",
            UseMnemonic = false,
            Font = new Font(Font.FontFamily, 16, FontStyle.Bold),
            AutoSize = true,
            Dock = DockStyle.Fill,
            MaximumSize = new Size((int)Math.Ceiling(400 * Font.SizeInPoints / 10), 0),
            Margin = new Padding(0, 0, 0, 10)
        }, 0, 0);
        content.Controls.Add(new Label
        {
            Name = "switchWarning",
            Text = $"{displayName}\r\nVCP 0x60 = 0x{value:X4}\r\n\r\n" +
                (previous is not null
                    ? $"Confirm within 10 seconds or input 0x{previous:X4} will be restored. " +
                        "If the DDC/CI connection is lost, use the monitor's Source control to return."
                    : "Switching may disconnect this PC. Use the monitor's Source control to return if needed."),
            AutoSize = true,
            Dock = DockStyle.Fill,
            MaximumSize = new Size((int)Math.Ceiling(400 * Font.SizeInPoints / 10), 0),
            ForeColor = status.ForeColor,
            Margin = new Padding(0, 0, 0, 14)
        }, 0, 1);
        var suppress = new CheckBox
        {
            Text = previous is not null ? "Don't confirm again for this input" : "Do not show me this again",
            Enabled = preferencesStoreAvailable && (previous is null || profileIdentity is not null),
            AutoSize = true,
            AccessibleName = "Do not show input switch confirmation again",
            Margin = new Padding(0, 0, 0, 14)
        };
        suppress.AccessibleName = suppress.Text;
        content.Controls.Add(suppress, 0, 2);
        var actions = new FlowLayoutPanel
        {
            AutoSize = true,
            FlowDirection = FlowDirection.RightToLeft,
            Dock = DockStyle.Fill,
            Margin = Padding.Empty
        };
        var yes = MakeButton(previous is not null ? "Keep input" : "Switch", primary: true);
        yes.DialogResult = DialogResult.Yes;
        var no = MakeButton(previous is not null ? "Switch back" : "Cancel");
        no.DialogResult = DialogResult.No;
        actions.Controls.Add(yes);
        actions.Controls.Add(no);
        content.Controls.Add(actions, 0, 3);
        dialog.Controls.Add(content);
        dialog.Layout += (_, _) =>
        {
            int width = content.GetPreferredSize(Size.Empty).Width + dialog.Width - dialog.ClientSize.Width;
            if (dialog.MinimumSize.Width != width)
                dialog.MinimumSize = new Size(width, 0);
        };
        dialog.AcceptButton = no;
        dialog.CancelButton = no;

        return (dialog, suppress);
    }

    protected override void WndProc(ref Message message)
    {
        const int WmDisplayChange = 0x007E;
        const int WmPowerBroadcast = 0x0218;
        bool resumed = message.Msg == WmPowerBroadcast && message.WParam.ToInt64() is 7 or 18;
        if (message.Msg == WmDisplayChange || resumed)
        {
            displayGeneration++;
            RestoreWindowPosition();
            if (initialized)
                QueueRefresh(resumed ? "Windows resumed" : "Windows display change");
        }
        base.WndProc(ref message);
    }

    private void LoadSettings()
    {
        try
        {
            if (!File.Exists(SettingsPath))
                return;
            var stored = JsonSerializer.Deserialize<Dictionary<string, string?>>(File.ReadAllText(SettingsPath))
                ?? throw new InvalidOperationException("Saved input settings are empty.");
            ApplySettings(InputSettings.Resolve(stored));
            Append("Loaded input values from " + SettingsPath);
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or
            JsonException or InvalidOperationException)
        {
            foreach (var field in values)
                field.Clear();
            ReportSettingsFailure(error);
        }
    }

    internal void LoadInputNames(string path)
    {
        try
        {
            if (!File.Exists(path))
                return;
            var stored = JsonSerializer.Deserialize<Dictionary<string, string?>>(File.ReadAllText(path))
                ?? throw new InvalidOperationException("Saved input names are empty.");
            ApplyInputNames(InputDisplayNames.Resolve(stored));
            Append("Loaded input names from " + path);
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or
            JsonException or InvalidOperationException)
        {
            ReportSettingsFailure(error);
        }
    }

    private void ApplyInputNames(Dictionary<string, string> names)
    {
        for (int i = 0; i < inputNames.Length; i++)
        {
            displayNames[i] = names[inputNames[i]];
            nameFields[i].Text = displayNames[i];
            switches[i].Text = displayNames[i];
            switches[i].AccessibleName = "Switch to " + displayNames[i];
            DescribeButton(switches[i], "Switch the selected monitor to " + displayNames[i] +
                " (" + inputNames[i] + ").");
            trayInputs[i].Text = displayNames[i].Replace("&", "&&");
            trayInputs[i].AccessibleName = "Switch to " + displayNames[i];
        }
        SizeInputButtons(mainInputs);
    }

    internal void SaveInputNames(string path)
    {
        if (activeProfile is not null)
        {
            SaveMonitorProfile();
            return;
        }
        try
        {
            var edited = new Dictionary<string, string?>();
            for (int i = 0; i < inputNames.Length; i++)
                edited[inputNames[i]] = nameFields[i].Text;
            var names = InputDisplayNames.Resolve(edited);
            WriteSettings(path, names);
            ApplyInputNames(names);
            Append("Saved input names to " + path);
            SetStatus("Input names saved.");
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or InvalidOperationException)
        {
            ReportSettingsFailure(error);
        }
    }

    internal void LoadInputVisibility(string path)
    {
        try
        {
            if (!File.Exists(path))
                return;
            var stored = JsonSerializer.Deserialize<Dictionary<string, bool?>>(File.ReadAllText(path))
                ?? throw new InvalidOperationException("Saved input visibility is empty.");
            ApplyInputVisibility(InputVisibility.Resolve(stored));
            Append("Loaded input visibility from " + path);
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or
            JsonException or InvalidOperationException)
        {
            ReportSettingsFailure(error);
        }
    }

    private void ApplyInputVisibility(Dictionary<string, bool> visibility)
    {
        var inputs = mainInputs;
        inputs.SuspendLayout();
        try
        {
            for (int i = 0; i < inputNames.Length; i++)
            {
                bool visible = visibility[inputNames[i]];
                visibleInputs[i] = visibilityFields[i].Checked = visible;
                trayInputs[i].Visible = visible;
            }
            trayAllInputsHidden.Visible = !visibleInputs.Any(visible => visible);
            ReflowInputButtons();
        }
        finally { inputs.ResumeLayout(performLayout: true); }
        UpdateControls();
    }

    internal void SaveInputVisibility(string path)
    {
        if (activeProfile is not null)
        {
            SaveMonitorProfile();
            return;
        }
        try
        {
            var visibility = new Dictionary<string, bool>();
            for (int i = 0; i < inputNames.Length; i++)
                visibility[inputNames[i]] = visibilityFields[i].Checked;
            WriteSettings(path, visibility);
            ApplyInputVisibility(visibility);
            Append("Saved input visibility to " + path);
            SetStatus("Input visibility saved.");
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or InvalidOperationException)
        {
            ReportSettingsFailure(error);
        }
    }

    private void LoadPreferences()
    {
        try
        {
            if (!File.Exists(PreferencesPath))
                return;
            preferences = JsonSerializer.Deserialize<Preferences>(File.ReadAllText(PreferencesPath))
                ?? throw new InvalidOperationException("Saved preferences are empty.");
            if (preferences.ConfirmedInputs is null)
                throw new InvalidOperationException("Saved input confirmation preferences are invalid.");
            var confirmed = new Dictionary<string, List<uint>>(StringComparer.OrdinalIgnoreCase);
            foreach (var (identity, inputs) in preferences.ConfirmedInputs)
            {
                if (string.IsNullOrWhiteSpace(identity) || identity.Length > 1024 || inputs is null ||
                    inputs.Any(value => value > ushort.MaxValue) || !confirmed.TryAdd(identity, inputs))
                    throw new InvalidOperationException("Saved input confirmation preferences are invalid.");
            }
            preferences.ConfirmedInputs = confirmed;
            Append("Loaded monitor preferences from " + PreferencesPath);
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or
            JsonException or InvalidOperationException)
        {
            preferences = new Preferences();
            preferencesStoreAvailable = false;
            ReportSettingsFailure(error);
        }
        finally
        {
            confirmSwitch.Checked = !preferences.SuppressSwitchConfirmation;
            communicationLog.Enabled = preferences.DetailedMonitorLogging;
            detailedLogging.Checked = preferences.DetailedMonitorLogging;
        }
    }

    private void ApplySettings(Dictionary<string, string> stored)
    {
        for (int i = 0; i < values.Length; i++)
            values[i].Text = stored[inputNames[i]];
    }

    private static void WriteSettings(string path, object settings)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        string temporary = path + "." + Guid.NewGuid().ToString("N") + ".tmp";
        try
        {
            File.WriteAllText(temporary, JsonSerializer.Serialize(settings, new JsonSerializerOptions { WriteIndented = true }));
            File.Move(temporary, path, true);
        }
        finally
        {
            if (File.Exists(temporary))
                File.Delete(temporary);
        }
    }

    private void ExportSettingsBackup()
    {
        try
        {
            using var dialog = new SaveFileDialog
            {
                Title = "Export settings backup",
                InitialDirectory = SettingsBackup.DefaultDirectory,
                FileName = $"ConnectedDisplayInputSelector-settings-{DateTime.Today:yyyy-MM-dd}.zip",
                Filter = "Settings backup (*.zip)|*.zip",
                DefaultExt = "zip",
                RestoreDirectory = true
            };
            if (dialog.ShowDialog(SettingsOwner) != DialogResult.OK)
                return;
            SettingsBackup.Export(SettingsDirectory, dialog.FileName);
            MessageBox.Show(SettingsOwner, $"Settings backup saved to:\r\n{dialog.FileName}",
                AppName, MessageBoxButtons.OK, MessageBoxIcon.Information);
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or InvalidOperationException)
        {
            ReportError(error, ErrorContext.Settings, "Settings backup failed", guidance: error.Message);
        }
    }

    private void WritePreferences(Preferences updated)
    {
        if (!preferencesStoreAvailable)
            throw new InvalidOperationException(
                "Saved preferences could not be loaded. Back up and repair preferences.json before saving.");
        WriteSettings(PreferencesPath, updated);
    }

    private void SaveDefault(bool clear = false)
    {
        try
        {
            string? identity = null;
            if (!clear)
            {
                NativeMonitor? monitor = SelectedMonitor;
                if (monitor?.StableId is null ||
                    MonitorSelection.FindUnique(CurrentIdentities(), monitor.StableId) != monitors.SelectedIndex)
                    throw new InvalidOperationException("This monitor has no unique Windows interface identity. Select it manually.");
                identity = monitor.StableId;
            }
            var updated = new Preferences
            {
                DefaultMonitorId = identity,
                SuppressSwitchConfirmation = preferences.SuppressSwitchConfirmation,
                MonitorSetupCompleted = preferences.MonitorSetupCompleted,
                ConfirmedInputs = preferences.ConfirmedInputs,
                DetailedMonitorLogging = preferences.DetailedMonitorLogging
            };
            WritePreferences(updated);
            preferences = updated;
            Append(clear ? "Cleared the default monitor." : "Saved default monitor interface: " + identity);
            SetStatus(clear ? "Default monitor cleared." : "Default monitor saved.");
            UpdateControls();
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or InvalidOperationException)
        {
            ReportSettingsFailure(error);
        }
    }

    private void SaveConfirmationPreference()
    {
        if (!initialized || confirmSwitch.Checked == !preferences.SuppressSwitchConfirmation)
            return;
        try
        {
            var updated = new Preferences
            {
                DefaultMonitorId = preferences.DefaultMonitorId,
                SuppressSwitchConfirmation = !confirmSwitch.Checked,
                MonitorSetupCompleted = preferences.MonitorSetupCompleted,
                ConfirmedInputs = preferences.ConfirmedInputs,
                DetailedMonitorLogging = preferences.DetailedMonitorLogging
            };
            WritePreferences(updated);
            preferences = updated;
            Append(confirmSwitch.Checked
                ? "Enabled input switch confirmations."
                : "Disabled input switch confirmations.");
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            confirmSwitch.Checked = !preferences.SuppressSwitchConfirmation;
            ReportSettingsFailure(error);
        }
    }

    private void SaveLoggingPreference()
    {
        if (!initialized || detailedLogging.Checked == preferences.DetailedMonitorLogging)
            return;
        try
        {
            var updated = new Preferences
            {
                DefaultMonitorId = preferences.DefaultMonitorId,
                SuppressSwitchConfirmation = preferences.SuppressSwitchConfirmation,
                MonitorSetupCompleted = preferences.MonitorSetupCompleted,
                ConfirmedInputs = preferences.ConfirmedInputs,
                DetailedMonitorLogging = detailedLogging.Checked
            };
            WritePreferences(updated);
            preferences = updated;
            communicationLog.Enabled = updated.DetailedMonitorLogging;
            reportedLogFailure = null;
            Append(updated.DetailedMonitorLogging
                ? "Enabled detailed local monitor communication logging."
                : "Disabled detailed monitor communication logging.");
            UpdateControls();
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or InvalidOperationException)
        {
            detailedLogging.Checked = preferences.DetailedMonitorLogging;
            ReportSettingsFailure(error);
        }
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing && !resourcesDisposed)
        {
            resourcesDisposed = true;
            exiting = true;
            CancelWebConfirmation();
            CancelWebUpdateConfirmation();
            StopWebInputTests();
            webReadyResult.TrySetResult(false);
            updateCancellation.Cancel();
            updateCancellation.Dispose();
            refreshTimer.Dispose();
            updateTimer.Dispose();
            ReleaseInventory(logMessages: false);
            tray.Visible = false;
            tray.Dispose();
            trayMenu.Dispose();
            advanced.Dispose();
            foreach (var value in values)
                value.Dispose();
            buttonHelp.Dispose();
            Icon?.Dispose();
        }
        base.Dispose(disposing);
    }
}

internal sealed record WebSwitchConfirmation(int Id, string InputName, string MonitorName, uint Value,
    uint? PreviousInput = null, bool CanSuppress = true);
internal sealed record WebUpdateConfirmation(int Id, string Version, string InstalledVersion);
internal sealed record WebModelOption(int Index, string Manufacturer, string Model);
internal sealed record WebModelDialog(int Id, bool Naming, WebModelOption[] Options, string? Recommendation = null);

internal sealed class InputCardButton : Button
{
    private bool hovered;
    private bool pressed;

    internal InputCardButton()
    {
        FlatStyle = FlatStyle.Flat;
        FlatAppearance.BorderSize = 0;
        BackColor = Color.White;
        ForeColor = Color.FromArgb(18, 39, 68);
        DoubleBuffered = true;
    }

    protected override void OnMouseEnter(EventArgs e) { base.OnMouseEnter(e); hovered = true; Invalidate(); }
    protected override void OnMouseLeave(EventArgs e) { base.OnMouseLeave(e); hovered = false; pressed = false; Invalidate(); }
    protected override void OnMouseDown(MouseEventArgs e) { base.OnMouseDown(e); pressed = true; Invalidate(); }
    protected override void OnMouseUp(MouseEventArgs e) { base.OnMouseUp(e); pressed = false; Invalidate(); }
    protected override void OnGotFocus(EventArgs e) { base.OnGotFocus(e); Invalidate(); }
    protected override void OnLostFocus(EventArgs e) { base.OnLostFocus(e); Invalidate(); }
    protected override void OnEnabledChanged(EventArgs e) { base.OnEnabledChanged(e); Invalidate(); }

    protected override void OnPaint(PaintEventArgs e)
    {
        if (SystemInformation.HighContrast)
        {
            base.OnPaint(e);
            return;
        }

        var g = e.Graphics;
        g.SmoothingMode = SmoothingMode.AntiAlias;
        g.Clear(Parent?.BackColor ?? SystemColors.Control);
        float scale = DeviceDpi / 96f;
        var bounds = new RectangleF(1, 1, Math.Max(0, Width - 3), Math.Max(0, Height - 3));
        if (bounds.Width <= 0 || bounds.Height <= 0)
            return;
        using var card = RoundedRectangle(bounds, 12 * scale);
        using var background = new SolidBrush(!Enabled ? Color.FromArgb(239, 243, 248)
            : pressed ? Color.FromArgb(226, 238, 253)
            : hovered ? Color.FromArgb(242, 248, 255) : Color.White);
        using var border = new Pen(Focused ? Color.FromArgb(47, 111, 202) : Color.FromArgb(225, 235, 248),
            Focused ? 2 * scale : scale);
        g.FillPath(background, card);
        g.DrawPath(border, card);

        float left = Padding.Left;
        float top = Padding.Top;
        float iconSize = 24 * scale;
        using var iconBackground = new SolidBrush(Enabled ? Color.FromArgb(235, 244, 255) : Color.FromArgb(229, 234, 241));
        using var icon = RoundedRectangle(new RectangleF(left, top, iconSize, iconSize), 7 * scale);
        g.FillPath(iconBackground, icon);
        using var iconPen = new Pen(Enabled ? Color.FromArgb(75, 130, 205) : Color.FromArgb(143, 157, 176), 1.4f * scale);
        g.DrawRectangle(iconPen, left + 6 * scale, top + 8 * scale, 12 * scale, 8 * scale);
        g.DrawLine(iconPen, left + 9 * scale, top + 18 * scale, left + 15 * scale, top + 18 * scale);
        int textTop = (int)Math.Ceiling(top + iconSize + 4 * scale);
        var textBounds = new Rectangle(Padding.Left, textTop,
            Math.Max(1, Width - Padding.Horizontal), Math.Max(1, Height - textTop - Padding.Bottom));
        TextRenderer.DrawText(g, Text, Font, textBounds,
            Enabled ? ForeColor : SystemColors.GrayText,
            TextFormatFlags.WordBreak | TextFormatFlags.TextBoxControl | TextFormatFlags.NoPrefix);
        if (Focused && ShowFocusCues)
            ControlPaint.DrawFocusRectangle(g, Rectangle.Inflate(ClientRectangle, -4, -4));
    }

    private static GraphicsPath RoundedRectangle(RectangleF rectangle, float radius)
    {
        float diameter = Math.Min(radius * 2, Math.Min(rectangle.Width, rectangle.Height));
        var path = new GraphicsPath();
        path.AddArc(rectangle.X, rectangle.Y, diameter, diameter, 180, 90);
        path.AddArc(rectangle.Right - diameter, rectangle.Y, diameter, diameter, 270, 90);
        path.AddArc(rectangle.Right - diameter, rectangle.Bottom - diameter, diameter, diameter, 0, 90);
        path.AddArc(rectangle.X, rectangle.Bottom - diameter, diameter, diameter, 90, 90);
        path.CloseFigure();
        return path;
    }
}
