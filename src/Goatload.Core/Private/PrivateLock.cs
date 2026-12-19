namespace Goatload.Core.Private;

/// <summary>The private-section lock. UI thread only.</summary>
public sealed class PrivateLock(Func<PinHash?> pin, TimeProvider time)
{
    public static readonly TimeSpan Idle = TimeSpan.FromMinutes(5);
    private bool _unlocked;
    private DateTimeOffset _lastTouch;

    public event Action? Locked;

    public bool IsUnlocked
    {
        get
        {
            if (_unlocked && time.GetUtcNow() - _lastTouch >= Idle) Lock();
            return _unlocked;
        }
    }

    public bool TryUnlock(string attempt)
    {
        if (pin() is not { } p || !p.Verify(attempt)) return false;
        _unlocked = true;
        Touch();
        return true;
    }

    public void Touch() => _lastTouch = time.GetUtcNow();

    public void Lock()
    {
        if (!_unlocked) return;
        _unlocked = false;
        Locked?.Invoke();
    }
}
