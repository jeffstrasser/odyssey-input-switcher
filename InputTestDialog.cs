namespace ConnectedDisplayInputSelector;

internal sealed class InputTestDialog : Form
{
    private readonly InputTestSession session;
    private readonly IMonitorConnection monitor;
    private readonly Func<bool> current;
    private readonly Action persist;
    private readonly Action<MonitorProfile> saveValidated;
    private readonly Func<TimeSpan, CancellationToken, Task> delay;
    private readonly MonitorProfile baseline;
    private readonly ListBox candidates = new() { Dock = DockStyle.Top, Height = 140, AccessibleName = "Input test candidates" };
    private readonly Label summary = new() { AutoSize = true, Dock = DockStyle.Top };
    private readonly CheckBox recovery = new()
    {
        Text = "I can return to this PC using the monitor's physical Source control.",
        AutoSize = true, Dock = DockStyle.Top
    };
    private readonly Button send = MainForm.MakeButton("Start testing all inputs");
    private readonly Button worked = MainForm.MakeButton("Yes, input changed - save");
    private readonly Button failed = MainForm.MakeButton("No change - remove");
    private readonly Button unknown = MainForm.MakeButton("Not sure / skip");
    private readonly Button apply = MainForm.MakeButton("Finish", primary: true);
    private readonly CancellationTokenSource cancellation = new();
    private readonly System.Windows.Forms.Timer connectionTimer = new() { Interval = 500 };
    private bool running, closeAfterRun, journalAvailable = true, sequenceStarted, sequenceFinished;
    internal MonitorProfile? Proposed { get; private set; }

    internal InputTestDialog(InputTestSession session, IMonitorConnection monitor, Func<bool> current,
        Action persist, Action<MonitorProfile> saveValidated, Font font, Icon? icon,
        MonitorProfile? baseline = null, Func<TimeSpan, CancellationToken, Task>? delay = null)
    {
        this.session = session;
        this.monitor = monitor;
        this.current = current;
        this.persist = persist;
        this.saveValidated = saveValidated;
        this.delay = delay ?? Task.Delay;
        this.baseline = InputTesting.Clone(baseline ?? session.Original);
        Text = "Query and validate monitor inputs - " + monitor.Description;
        Font = font;
        Icon = icon;
        AutoScaleMode = AutoScaleMode.Dpi;
        AutoSize = false;
        ClientSize = new Size(640, 620);
        FormBorderStyle = FormBorderStyle.FixedDialog;
        MaximizeBox = MinimizeBox = false;
        StartPosition = FormStartPosition.CenterParent;
        BackColor = Color.White;
        ForeColor = MainForm.Ink;
        var content = new TableLayoutPanel
        {
            Dock = DockStyle.Top, AutoSize = true, ColumnCount = 1, Padding = new Padding(16)
        };
        content.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        content.Controls.Add(new Label
        {
            Text = "Tests switch the display and may hide this app. After each test, inspect the monitor's " +
                "Source indicator, return to this PC manually, and tell us whether the input changed.\r\n" +
                "Start approves testing every listed candidate, one at a time. Each answer saves the result " +
                "and starts the next test. Yes saves the input; confirmed no change removes it. " +
                "Not sure keeps the candidate in the test journal for later. There is no automatic write retry " +
                "or guaranteed restore. You can rename inputs later in Settings.",
            AutoSize = true, Dock = DockStyle.Top
        });
        content.Controls.Add(candidates);
        content.Controls.Add(recovery);
        content.Controls.Add(summary);
        var tests = new FlowLayoutPanel { AutoSize = true, Dock = DockStyle.Top };
        tests.Controls.AddRange([send, worked, failed, unknown]);
        content.Controls.Add(tests);
        var actions = new FlowLayoutPanel { AutoSize = true, Dock = DockStyle.Top };
        var stop = MainForm.MakeButton("Stop / close");
        stop.Click += (_, _) => Close();
        actions.Controls.AddRange([apply, stop]);
        content.Controls.Add(actions);
        Controls.Add(content);
        CancelButton = stop;
        int firstPending = session.Candidates.FindIndex(candidate =>
            candidate.Outcome is InputTestOutcome.NotTested or InputTestOutcome.Inconclusive);
        RebuildCandidates(Math.Max(0, firstPending));
        candidates.SelectedIndexChanged += (_, _) => UpdateState();
        recovery.CheckedChanged += (_, _) => UpdateState();
        send.Click += async (_, _) => await SendAsync();
        worked.Click += async (_, _) => await ObserveAsync(true);
        failed.Click += async (_, _) => await ObserveAsync(false);
        unknown.Click += async (_, _) => await SkipAsync();
        apply.Click += (_, _) =>
        {
            try
            {
                if (session.Candidates.Any(candidate => candidate.Outcome is
                    InputTestOutcome.ConfirmedWorking or InputTestOutcome.ConfirmedNotWorking))
                {
                    Proposed = InputTesting.ValidatedConfiguration(session, this.baseline);
                    this.saveValidated(Proposed);
                }
                DialogResult = DialogResult.OK;
                Close();
            }
            catch (Exception error) when (error is IOException or UnauthorizedAccessException or InvalidOperationException)
            {
                journalAvailable = false;
                MessageBox.Show(this, error.Message, "Validated inputs not saved", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                UpdateState();
            }
        };
        FormClosing += (_, e) =>
        {
            if (running)
            {
                e.Cancel = true;
                closeAfterRun = true;
                cancellation.Cancel();
                summary.Text = "Stopping after the outstanding monitor call finishes. No further writes will be sent.";
            }
        };
        connectionTimer.Tick += (_, _) => UpdateState();
        Shown += (_, _) => connectionTimer.Start();
        bool sizing = false;
        Layout += (_, _) =>
        {
            if (sizing)
                return;
            sizing = true;
            try { DialogLayout.Apply(this, content, 640); }
            finally { sizing = false; }
        };
        UpdateState();
    }

    private void RebuildCandidates(int index)
    {
        candidates.Items.Clear();
        foreach (var candidate in session.Candidates)
            candidates.Items.Add($"{candidate.Input.Name} / {candidate.Input.Value}: {candidate.Outcome} " +
                $"({candidate.Attempts.Count} attempt(s))");
        candidates.SelectedIndex = Math.Clamp(index, 0, candidates.Items.Count - 1);
    }

    private void UpdateState()
    {
        int index = candidates.SelectedIndex;
        var attempt = index >= 0 ? session.Candidates[index].Attempts.LastOrDefault() : null;
        bool connected = current();
        candidates.Enabled = !running && (!sequenceStarted || sequenceFinished);
        recovery.Enabled = !running;
        send.Enabled = !running && connected && recovery.Checked && journalAvailable && index >= 0;
        worked.Enabled = !running && journalAvailable && attempt is
            { WriteAttempted: true, Outcome: InputTestOutcome.Inconclusive } && attempt.Before != attempt.Value;
        failed.Enabled = worked.Enabled && connected && attempt is { WriteAccepted: true, After: not null, Before: not null } &&
            attempt.After == attempt.Before;
        unknown.Enabled = !running && journalAvailable && sequenceStarted && !sequenceFinished && index >= 0;
        apply.Enabled = !running && journalAvailable && (sequenceFinished || session.Candidates.All(candidate =>
            candidate.Outcome is InputTestOutcome.ConfirmedWorking or InputTestOutcome.ConfirmedNotWorking));
        if (!running)
            summary.Text = (!journalAvailable
                ? "Saving failed. Testing is paused. Repair the storage problem, then reopen Resume input validation.\r\n"
                : "") + (!connected
                ? "Connection changed. Testing is paused. Report the physical result if observed, then close and " +
                    "resume input validation after reconnecting this monitor.\r\n"
                : "") + (sequenceFinished
                ? "All candidates have been visited. Confirmed inputs are saved; confirmed failures are removed. " +
                    "Unconfirmed candidates remain in the saved test session. Finish, or select a candidate to retry."
                : attempt is null ? "Start to query-validate all candidates. Testing pauses after each command for your answer."
                : string.Join("\r\n", attempt.Diagnostics) + "\r\nDid the monitor input change? Result: " + attempt.Outcome +
                    (attempt.Before == attempt.Value
                        ? "\r\nThis value was already selected. Start from another physical input to validate switching; do not count no change as failure."
                        : "") +
                    (attempt.Observation.Length == 0 ? "" : " / " + attempt.Observation));
    }

    internal async Task SendAsync()
    {
        if (!send.Enabled)
            return;
        int index = candidates.SelectedIndex;
        sequenceStarted = true;
        sequenceFinished = false;
        send.Text = "Retry this input";
        running = true;
        UpdateState();
        try
        {
            for (int seconds = 3; seconds > 0; seconds--)
            {
                summary.Text = $"Testing {session.Candidates[index].Input.Value} in {seconds}s. Stop / close cancels.";
                await delay(TimeSpan.FromSeconds(1), cancellation.Token);
                if (!current())
                    throw new InvalidOperationException("The monitor changed before testing. Reconnect and resume input validation.");
            }
            summary.Text = "Sending one test command; waiting for the monitor. Use its Source control to return if needed.";
            await InputTesting.RunAsync(session, index, monitor, current, persist, cancellation.Token, delay);
        }
        catch (OperationCanceledException) when (cancellation.IsCancellationRequested)
        {
            summary.Text = "Testing stopped. Any partially completed test remains inconclusive.";
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or InvalidOperationException)
        {
            if (error is IOException or UnauthorizedAccessException)
                journalAvailable = false;
            MessageBox.Show(this, error.Message, "Input test paused", MessageBoxButtons.OK, MessageBoxIcon.Warning);
        }
        finally
        {
            running = false;
            RebuildCandidates(index);
            UpdateState();
            if (closeAfterRun)
                Close();
        }
    }

    internal async Task ObserveAsync(bool success)
    {
        if (!(success ? worked.Enabled : failed.Enabled))
            return;
        try
        {
            var candidate = session.Candidates[candidates.SelectedIndex];
            InputTesting.Confirm(candidate, success, candidate.Input.Name);
            persist();
            Proposed = InputTesting.ValidatedConfiguration(session, baseline);
            saveValidated(Proposed);
            RebuildCandidates(candidates.SelectedIndex);
            UpdateState();
            await NextAsync();
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or InvalidOperationException)
        {
            journalAvailable = false;
            MessageBox.Show(this, error.Message, "Result not saved", MessageBoxButtons.OK, MessageBoxIcon.Warning);
            UpdateState();
        }
    }

    internal async Task SkipAsync()
    {
        if (!unknown.Enabled)
            return;
        await NextAsync();
    }

    private async Task NextAsync()
    {
        int next = session.Candidates.FindIndex(candidates.SelectedIndex + 1, candidate =>
            candidate.Outcome is InputTestOutcome.NotTested or InputTestOutcome.Inconclusive);
        if (next < 0)
        {
            sequenceFinished = true;
            send.Text = "Retest selected input";
            UpdateState();
            return;
        }
        candidates.SelectedIndex = next;
        UpdateState();
        await SendAsync();
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            connectionTimer.Dispose();
            cancellation.Dispose();
        }
        base.Dispose(disposing);
    }
}
