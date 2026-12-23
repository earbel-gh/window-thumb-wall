namespace WindowThumbWall.Tests;

public sealed class ProvisionalBindingTests
{
    [Fact]
    public void Observe_RequiresTwoStableObservationsAndTracksHandleLifetime()
    {
        var provisional = new ProvisionalBinding(new SlotState(), new ThumbnailBinding((IntPtr)1, 1));
        var candidate = new ThumbnailBinding((IntPtr)2, 2);
        Assert.False(provisional.Observe(new(candidate)));
        Assert.True(provisional.Observe(new(candidate)));
        Assert.False(provisional.Observe(new(candidate, ProcessId: 99)));
        Assert.False(provisional.Observe(new(new ThumbnailBinding((IntPtr)2, 3))));
        Assert.False(provisional.Observe(null));
        Assert.Null(provisional.Pending);
    }

    [Fact]
    public void Observe_RequiresFreshObservationsAfterAmbiguityOrFailure()
    {
        var provisional = new ProvisionalBinding(new SlotState(), new ThumbnailBinding((IntPtr)1, 1));
        var candidate = new ThumbnailBinding((IntPtr)2, 2);
        Assert.False(provisional.Observe(new(candidate)));
        provisional.Reset();
        Assert.False(provisional.Observe(new(candidate)));
        Assert.True(provisional.Observe(new(candidate)));
    }
}
