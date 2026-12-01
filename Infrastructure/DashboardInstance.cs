namespace MulticlassRace.Infrastructure;

/// <summary>
/// Keeps a second copy of the app from running next to the first one. The dashboard starts when you
/// sign in, so every shortcut a user clicks afterwards starts another copy.
///
/// The claim is an open handle to a named mutex, not ownership of it. Ownership would tie the mutex
/// to the thread that took it and throw AbandonedMutexException when that thread died, whereas a
/// bare handle is released by the kernel when the process exits, which is exactly the lifetime we
/// want to detect. Nothing is left behind by a crash, so a stale claim cannot block a real start.
///
/// A copy that loses the race signals a named event and exits. The running copy answers by bringing
/// its window to the front, so every shortcut means the same thing: show me the dashboard, starting
/// it first if it is not up yet. The event is created by whichever copy gets there first and stays
/// signalled until the owner listens, so a signal sent during startup is not lost.
/// </summary>
internal sealed class DashboardInstance : IDisposable
{
    private const string MutexName = @"Local\EnduranceRace.Dashboard";
    private const string ShowEventName = @"Local\EnduranceRace.Dashboard.Show";
    private const int AsfwAny = -1;

    [System.Runtime.InteropServices.DllImport("user32.dll")]
    private static extern bool AllowSetForegroundWindow(int processId);

    private readonly Mutex _handle;
    private readonly EventWaitHandle _showEvent;
    private RegisteredWaitHandle? _registration;
    private bool _disposed;

    /// <summary>Most copies a developer can start side by side with multiple instances allowed.</summary>
    private const int MaxInstances = 9;

    private DashboardInstance(Mutex handle, EventWaitHandle showEvent, int number = 1)
    {
        _handle = handle;
        _showEvent = showEvent;
        Number = number;
    }

    /// <summary>1 for the normal copy; 2 and up for extra copies started with multiple instances allowed.</summary>
    public int Number { get; }

    /// <summary>
    /// For testing the online lobby on one PC: claims the first free copy number instead of handing over
    /// to a running copy. Copy 1 takes the usual claim, so a shortcut started without the setting still
    /// finds it. Returns null only when every number is taken.
    /// </summary>
    public static DashboardInstance? TryClaimNext()
    {
        for (var number = 1; number <= MaxInstances; number++)
        {
            var suffix = number == 1 ? string.Empty : $".{number}";
            var handle = new Mutex(initiallyOwned: false, MutexName + suffix, out var createdNew);

            if (createdNew)
            {
                var showEvent = new EventWaitHandle(initialState: false, EventResetMode.AutoReset, ShowEventName + suffix);
                return new DashboardInstance(handle, showEvent, number);
            }

            handle.Dispose();
        }

        return null;
    }

    /// <summary>
    /// Claims the app for this process, or asks the copy that already holds it to show its window.
    /// Returns null when another copy is running and this one should stop.
    /// </summary>
    public static DashboardInstance? TryClaimOrHandOver()
    {
        var handle = new Mutex(initiallyOwned: false, MutexName, out var createdNew);
        var showEvent = new EventWaitHandle(initialState: false, EventResetMode.AutoReset, ShowEventName);

        if (createdNew)
        {
            return new DashboardInstance(handle, showEvent);
        }

        try
        {
            // This copy was just started by the user, so it may take the foreground; pass that right
            // on, or the running copy's window would only flash in the taskbar.
            AllowSetForegroundWindow(AsfwAny);
            showEvent.Set();
        }
        catch
        {
        }
        finally
        {
            showEvent.Dispose();
            handle.Dispose();
        }

        return null;
    }

    /// <summary>
    /// Runs <paramref name="onShowRequested"/> each time another copy asks for the window. A request
    /// made before this was called is delivered straight away.
    /// </summary>
    public void ListenForShowRequests(Action onShowRequested)
    {
        _registration = ThreadPool.RegisterWaitForSingleObject(
            _showEvent,
            (_, _) => onShowRequested(),
            state: null,
            Timeout.Infinite,
            executeOnlyOnce: false);
    }

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;

        try
        {
            _registration?.Unregister(null);
            _showEvent.Dispose();
            _handle.Dispose();
        }
        catch
        {
        }
    }
}
