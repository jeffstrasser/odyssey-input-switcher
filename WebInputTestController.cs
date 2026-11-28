namespace ConnectedDisplayInputSelector;

internal sealed class WebInputTestController : IDisposable
{
    private readonly IMonitorConnection monitor;
    private readonly Func<bool> current;
    private readonly Action persist;
    private readonly Action changed;
    private readonly MonitorProfile baseline;
    private readonly Func<TimeSpan, CancellationToken, Task> delay;
    private readonly CancellationTokenSource cancellation = new();

    internal InputTestSession Session { get; }
    internal bool Running { get; private set; }
    internal bool JournalAvailable { get; private set; } = true;
    internal bool Connected => current();
    internal string Status { get; private set; } = "";

    internal WebInputTestController(InputTestSession session, IMonitorConnection monitor, Func<bool> current,
        Action persist, MonitorProfile baseline, Action changed,
        Func<TimeSpan, CancellationToken, Task>? delay = null)
    {
        Session = session;
        this.monitor = monitor;
        this.current = current;
        this.persist = persist;
        this.baseline = InputTesting.Clone(baseline);
        this.changed = changed;
        this.delay = delay ?? Task.Delay;
    }

    internal async Task RunAsync(int index, bool recoveryConfirmed)
    {
        if (Running || !JournalAvailable || !Connected || !recoveryConfirmed ||
            (uint)index >= Session.Candidates.Count)
            throw new InvalidOperationException("Select a connected monitor and confirm that you can return using its physical Source control.");
        Running = true;
        changed();
        try
        {
            for (int seconds = 3; seconds > 0; seconds--)
            {
                Status = $"Testing {Session.Candidates[index].Input.Value} in {seconds}s. Stop cancels.";
                changed();
                await delay(TimeSpan.FromSeconds(1), cancellation.Token);
                if (!Connected)
                    throw new InvalidOperationException("The monitor changed before testing. Reconnect and resume the saved tests.");
            }
            Status = "Sending one test command. Use the monitor's Source control to return if needed.";
            changed();
            await InputTesting.RunAsync(Session, index, monitor, current, persist, cancellation.Token, delay);
            Status = "Inspect the monitor's physical Source indicator and record what you observed.";
        }
        catch (OperationCanceledException) when (cancellation.IsCancellationRequested)
        {
            Status = "Testing stopped. Any partially completed test remains inconclusive.";
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            JournalAvailable = false;
            throw;
        }
        finally
        {
            Running = false;
            changed();
        }
    }

    internal void Observe(int index, bool worked, string observation)
    {
        if (Running || !JournalAvailable || (uint)index >= Session.Candidates.Count || (!worked && !Connected))
            throw new InvalidOperationException("The test result cannot be recorded in the current state.");
        InputTesting.Confirm(Session.Candidates[index], worked, observation);
        try { persist(); }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            JournalAvailable = false;
            changed();
            throw;
        }
        changed();
    }

    internal MonitorProfile Propose(bool hideFailures)
    {
        if (Running || !JournalAvailable || !Connected || !Session.Candidates.Any(candidate => candidate.Attempts.Count > 0))
            throw new InvalidOperationException("Complete a test on the connected monitor before reviewing its proposal.");
        return InputTesting.Propose(Session, hideFailures, baseline);
    }

    internal void Stop() => cancellation.Cancel();
    internal void ReportError(string message)
    {
        Status = message;
        changed();
    }
    public void Dispose() => cancellation.Dispose();
}
