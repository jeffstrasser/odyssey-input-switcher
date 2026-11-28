namespace ConnectedDisplayInputSelector;

internal sealed class InputTestDialog : Form
{
    private readonly InputTestSession session;
    private readonly IMonitorConnection monitor;
    private readonly Func<bool> current;
    private readonly Action persist;
    private readonly MonitorProfile baseline;
    private readonly ListBox candidates = new() { Dock = DockStyle.Top, Height = 140, AccessibleName = "Input test candidates" };
    private readonly Label summary = new() { AutoSize = true, Dock = DockStyle.Top };
    private readonly CheckBox recovery = new()
    {
        Text = "I can return to this PC using the monitor's physical Source control.",
        AutoSize = true, Dock = DockStyle.Top
    };
    private readonly TextBox observed = new()
    {
        Dock = DockStyle.Top, MaxLength = InputDisplayNames.MaximumLength, AccessibleName = "Observed physical input name"
    };
    private readonly Button send = MainForm.MakeButton("Test selected input");
    private readonly Button worked = MainForm.MakeButton("I saw this physical input");
    private readonly Button failed = MainForm.MakeButton("Confirmed no change");
    private readonly Button unknown = MainForm.MakeButton("Keep inconclusive / next");
    private readonly CheckBox exclude = new()
    {
        Text = "Hide confirmed nonworking inputs in the proposed configuration (do not delete).",
        AutoSize = true, Dock = DockStyle.Top
    };
    private readonly Button apply = MainForm.MakeButton("Review proposed configuration", primary: true);
    private readonly CancellationTokenSource cancellation = new();
    private readonly System.Windows.Forms.Timer connectionTimer = new() { Interval = 500 };
    private bool running, closeAfterRun, journalAvailable = true;
    internal MonitorProfile? Proposed { get; private set; }

    internal InputTestDialog(InputTestSession session, IMonitorConnection monitor, Func<bool> current,
        Action persist, Font font, Icon? icon, MonitorProfile? baseline = null)
    {
        this.session = session;
        this.monitor = monitor;
        this.current = current;
        this.persist = persist;
        this.baseline = InputTesting.Clone(baseline ?? session.Original);
        Text = "Test monitor inputs - " + monitor.Description;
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
                "Source indicator, return to this PC manually, and report what actually happened.\r\n" +
                "Each approved step sends one command. There is no automatic retry or guaranteed restore. " +
                "Readbacks alone never confirm a physical input. Results are saved before and after each step.",
            AutoSize = true, Dock = DockStyle.Top
        });
        content.Controls.Add(candidates);
        content.Controls.Add(recovery);
        content.Controls.Add(summary);
        content.Controls.Add(new Label { Text = "Physical input observed (for example HDMI or Micro HDMI):", AutoSize = true });
        content.Controls.Add(observed);
        var tests = new FlowLayoutPanel { AutoSize = true, Dock = DockStyle.Top };
        tests.Controls.AddRange([send, worked, failed, unknown]);
        content.Controls.Add(tests);
        content.Controls.Add(exclude);
        var actions = new FlowLayoutPanel { AutoSize = true, Dock = DockStyle.Top };
        var stop = MainForm.MakeButton("Stop / close");
        stop.Click += (_, _) => Close();
        actions.Controls.AddRange([apply, stop]);
        content.Controls.Add(actions);
        Controls.Add(content);
        CancelButton = stop;
        RebuildCandidates(0);
        candidates.SelectedIndexChanged += (_, _) => UpdateState();
        recovery.CheckedChanged += (_, _) => UpdateState();
        observed.TextChanged += (_, _) => UpdateState();
        send.Click += async (_, _) => await SendAsync();
        worked.Click += (_, _) => Observe(true);
        failed.Click += (_, _) => Observe(false);
        unknown.Click += (_, _) => Next();
        apply.Click += (_, _) =>
        {
            Proposed = InputTesting.Propose(session, exclude.Checked, this.baseline);
            DialogResult = DialogResult.OK;
            Close();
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
        candidates.Enabled = recovery.Enabled = observed.Enabled = !running;
        send.Enabled = !running && connected && recovery.Checked && journalAvailable && index >= 0;
        worked.Enabled = !running && journalAvailable && attempt is
            { WriteAttempted: true, Outcome: InputTestOutcome.Inconclusive } && attempt.Before != attempt.Value &&
            !string.IsNullOrWhiteSpace(observed.Text);
        failed.Enabled = worked.Enabled && connected && attempt is { WriteAccepted: true, After: not null, Before: not null } &&
            attempt.After == attempt.Before;
        unknown.Enabled = !running && index >= 0;
        apply.Enabled = !running && journalAvailable && session.Candidates.Any(candidate => candidate.Attempts.Count > 0);
        if (!running)
            summary.Text = (!connected
                ? "Connection changed. Testing is paused. Report the physical result if observed, then close and " +
                    "reopen Test inputs after reconnecting this monitor.\r\n"
                : "") + (attempt is null ? "Select a candidate and approve a test. You can repeat a candidate to check consistency."
                : string.Join("\r\n", attempt.Diagnostics) + "\r\nResult: " + attempt.Outcome +
                    (attempt.Before == attempt.Value
                        ? "\r\nThis value was already selected. Start from another physical input to validate switching; do not count no change as failure."
                        : "") +
                    (attempt.Observation.Length == 0 ? "" : " / " + attempt.Observation));
    }

    private async Task SendAsync()
    {
        if (!send.Enabled)
            return;
        int index = candidates.SelectedIndex;
        running = true;
        UpdateState();
        try
        {
            for (int seconds = 3; seconds > 0; seconds--)
            {
                summary.Text = $"Testing {session.Candidates[index].Input.Value} in {seconds}s. Stop / close cancels.";
                await Task.Delay(1000, cancellation.Token);
                if (!current())
                    throw new InvalidOperationException("The monitor changed before testing. Reconnect and reopen Test inputs.");
            }
            summary.Text = "Sending one test command; waiting for the monitor. Use its Source control to return if needed.";
            await InputTesting.RunAsync(session, index, monitor, current, persist, cancellation.Token);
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

    private void Observe(bool success)
    {
        try
        {
            InputTesting.Confirm(session.Candidates[candidates.SelectedIndex], success, observed.Text);
            persist();
            RebuildCandidates(candidates.SelectedIndex);
            UpdateState();
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or InvalidOperationException)
        {
            if (error is IOException or UnauthorizedAccessException)
                journalAvailable = false;
            MessageBox.Show(this, error.Message, "Result not saved", MessageBoxButtons.OK, MessageBoxIcon.Warning);
            UpdateState();
        }
    }

    private void Next()
    {
        observed.Clear();
        candidates.SelectedIndex = Math.Min(candidates.SelectedIndex + 1, candidates.Items.Count - 1);
        UpdateState();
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
