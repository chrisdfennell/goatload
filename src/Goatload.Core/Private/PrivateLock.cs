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

    public bool TryUnlock(string attempt) => Unlock(pin() is { } p && p.Verify(attempt));

    /// <summary>Verifies on a worker (PBKDF2 takes about half a second); the lock itself changes back on the caller's context.</summary>
    public async Task<bool> TryUnlockAsync(string attempt)
    {
        var p = pin();
        return Unlock(p != null && await Task.Run(() => p.Verify(attempt)));
    }

    private bool Unlock(bool verified)
    {
        if (!verified) return false;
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
