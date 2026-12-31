namespace AuraWave.Core;

/// <summary>
/// Follows something that can come and go quickly, such as a plug with a loose contact. It changes only after
/// the new state has lasted a moment, so quick replugging doesn't make the window jump.
/// </summary>
public sealed class Settled(bool start, TimeSpan on, TimeSpan off, TimeProvider? time = null)
{
    private readonly TimeProvider _time = time ?? TimeProvider.System;
    private long? _since;

    public bool Value { get; private set; } = start;

    /// <summary>Takes what is seen now. True if the settled state just changed.</summary>
    public bool Update(bool seen)
    {
        if (seen == Value) { _since = null; return false; }
        _since ??= _time.GetTimestamp();
        if (_time.GetElapsedTime(_since.Value) < (seen ? on : off)) return false;
        (Value, _since) = (seen, null);
        return true;
    }
}
