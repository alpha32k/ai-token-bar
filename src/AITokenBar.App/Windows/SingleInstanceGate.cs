using System.Security.Principal;

namespace AITokenBar.App.Windows;

public sealed class SingleInstanceGate : IDisposable
{
    private static readonly NamedWaitHandleOptions Scope = new()
    {
        CurrentUserOnly = true,
        CurrentSessionOnly = true,
    };

    private readonly object _sync = new();
    private readonly Mutex? _primaryLease;
    private readonly EventWaitHandle _revealSignal;
    private RegisteredWaitHandle? _registration;
    private EventHandler? _revealRequested;
    private bool _revealPending;
    private bool _disposed;

    private SingleInstanceGate(Mutex? primaryLease, EventWaitHandle revealSignal)
    {
        _primaryLease = primaryLease;
        _revealSignal = revealSignal;
    }

    public bool IsPrimary => _primaryLease is not null;

    /// <summary>Handlers run on a thread pool thread and should return promptly.</summary>
    public event EventHandler? RevealRequested
    {
        add
        {
            lock (_sync)
            {
                ObjectDisposedException.ThrowIf(_disposed, this);
                if (!IsPrimary || value is null)
                    return;

                _registration ??= ThreadPool.RegisterWaitForSingleObject(
                    _revealSignal, (_, _) => OnRevealSignal(), null, Timeout.Infinite, executeOnlyOnce: false);
                _revealRequested += value;
                if (_revealPending)
                {
                    _revealPending = false;
                    _revealSignal.Set();
                }
            }
        }
        remove
        {
            lock (_sync)
            {
                _revealRequested -= value;
            }
        }
    }

    public static SingleInstanceGate Open(string name)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(name);
        using var identity = WindowsIdentity.GetCurrent();
        var user = identity.User ?? throw new InvalidOperationException("The current Windows user has no SID.");
        var scopedName = $"{name}.{user.Value}";

        // Create the signal first so a secondary can signal before the primary subscribes.
        var revealSignal = new EventWaitHandle(false, EventResetMode.AutoReset, $"{scopedName}.Reveal", Scope);
        try
        {
            var lease = new Mutex(false, $"{scopedName}.Instance", Scope, out var isPrimary);
            if (isPrimary)
                return new SingleInstanceGate(lease, revealSignal);

            // Only the primary keeps the lease alive. A secondary keeps the signal valid while it sends.
            lease.Dispose();
            return new SingleInstanceGate(null, revealSignal);
        }
        catch
        {
            revealSignal.Dispose();
            throw;
        }
    }

    public void RequestReveal()
    {
        lock (_sync)
        {
            ObjectDisposedException.ThrowIf(_disposed, this);
            if (IsPrimary)
                throw new InvalidOperationException("Only a secondary instance can request a reveal.");

            _revealSignal.Set();
        }
    }

    public void Dispose()
    {
        lock (_sync)
        {
            if (_disposed)
                return;

            _disposed = true;
            _revealRequested = null;
            _registration?.Unregister(null);
            _revealSignal.Dispose();
            _primaryLease?.Dispose();
        }
    }

    private void OnRevealSignal()
    {
        lock (_sync)
        {
            if (_disposed)
                return;

            if (_revealRequested is null)
                _revealPending = true;
            else
                _revealRequested(this, EventArgs.Empty);
        }
    }
}
