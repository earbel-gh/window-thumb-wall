namespace WindowThumbWall;

internal readonly record struct WindowObservation(
    ThumbnailBinding Binding, uint? ProcessId = null, long? ProcessStartTimeUtcTicks = null,
    string? WindowClassName = null, string? ExecutablePath = null, string? AppUserModelId = null);

internal sealed class ProvisionalBinding(SlotState anchor, ThumbnailBinding binding)
{
    private WindowObservation? _pendingObservation;

    internal SlotState Anchor { get; } = anchor;
    internal ThumbnailBinding Binding { get; } = binding;
    internal ThumbnailBinding? Pending { get; private set; }

    internal bool Observe(WindowObservation? candidate)
    {
        if (candidate == null)
        {
            Reset();
            return false;
        }

        if (Pending == candidate.Value.Binding && _pendingObservation == candidate)
            return true;

        Pending = candidate.Value.Binding;
        _pendingObservation = candidate;
        return false;
    }

    internal void Reset()
    {
        Pending = null;
        _pendingObservation = null;
    }
}
