using WindowThumbWall.DevelopmentLauncher;

namespace WindowThumbWall.Tests;

public sealed class DevelopmentLauncherPolicyTests
{
    [Fact]
    public void SelectSingleDisplayName_ReturnsTheOnlyDevice()
    {
        const string deviceName = @"\\.\DISPLAY1";

        Assert.Equal(deviceName, NativeLauncher.SelectSingleDisplayName([deviceName]));
    }

    [Fact]
    public void SelectSingleDisplayName_RejectsNoDevices()
    {
        Assert.Throws<InvalidOperationException>(() => NativeLauncher.SelectSingleDisplayName([]));
    }

    [Fact]
    public void SelectSingleDisplayName_RejectsMultipleDevices()
    {
        Assert.Throws<InvalidOperationException>(
            () => NativeLauncher.SelectSingleDisplayName([@"\\.\DISPLAY1", @"\\.\DISPLAY2"]));
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("  ")]
    public void SelectSingleDisplayName_RejectsInvalidDevice(string? deviceName)
    {
        Assert.Throws<InvalidOperationException>(
            () => NativeLauncher.SelectSingleDisplayName([deviceName!]));
    }

    [Fact]
    public void ValidateDisplayAccess_AnotherForegroundMonitorIsOnlyValidInDedicatedMode()
    {
        DisplaySnapshot expected = CreateSnapshot();
        DisplaySnapshot current = CreateSnapshot();

        Assert.False(NativeLauncher.ValidateDisplayAccess(expected, current, 22, false));
        Assert.Throws<InvalidOperationException>(
            () => NativeLauncher.ValidateDisplayAccess(expected, current, 22, true));
    }

    [Fact]
    public void ValidateDisplayAccess_RejectsForegroundOnTargetByDefault()
    {
        DisplaySnapshot expected = CreateSnapshot();

        Assert.Throws<InvalidOperationException>(
            () => NativeLauncher.ValidateDisplayAccess(expected, CreateSnapshot(), expected.MonitorHandle, false));
    }

    [Fact]
    public void ValidateDisplayAccess_AllowsForegroundOnTargetWithOptIn()
    {
        DisplaySnapshot expected = CreateSnapshot();

        Assert.True(NativeLauncher.ValidateDisplayAccess(expected, CreateSnapshot(), expected.MonitorHandle, true));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void ValidateDisplayAccess_RejectsUnknownForegroundMonitor(bool allowForeground)
    {
        Assert.Throws<InvalidOperationException>(
            () => NativeLauncher.ValidateDisplayAccess(CreateSnapshot(), CreateSnapshot(), 0, allowForeground));
    }

    [Theory]
    [InlineData(nameof(DisplaySnapshot.DeviceName))]
    [InlineData(nameof(DisplaySnapshot.MonitorHandle))]
    [InlineData(nameof(DisplaySnapshot.MonitorLeft))]
    [InlineData(nameof(DisplaySnapshot.MonitorTop))]
    [InlineData(nameof(DisplaySnapshot.MonitorRight))]
    [InlineData(nameof(DisplaySnapshot.MonitorBottom))]
    [InlineData(nameof(DisplaySnapshot.WorkLeft))]
    [InlineData(nameof(DisplaySnapshot.WorkTop))]
    [InlineData(nameof(DisplaySnapshot.WorkRight))]
    [InlineData(nameof(DisplaySnapshot.WorkBottom))]
    [InlineData(nameof(DisplaySnapshot.SystemDpi))]
    [InlineData(nameof(DisplaySnapshot.TargetDpi))]
    public void ValidateDisplayAccess_RejectsChangedSnapshotEvenWithOptIn(string changedProperty)
    {
        DisplaySnapshot expected = CreateSnapshot();
        DisplaySnapshot current = CreateSnapshot();

        switch (changedProperty)
        {
            case nameof(DisplaySnapshot.DeviceName): current.DeviceName = @"\\.\DISPLAY2"; break;
            case nameof(DisplaySnapshot.MonitorHandle): current.MonitorHandle = 33; break;
            case nameof(DisplaySnapshot.MonitorLeft): current.MonitorLeft++; break;
            case nameof(DisplaySnapshot.MonitorTop): current.MonitorTop++; break;
            case nameof(DisplaySnapshot.MonitorRight): current.MonitorRight++; break;
            case nameof(DisplaySnapshot.MonitorBottom): current.MonitorBottom++; break;
            case nameof(DisplaySnapshot.WorkLeft): current.WorkLeft++; break;
            case nameof(DisplaySnapshot.WorkTop): current.WorkTop++; break;
            case nameof(DisplaySnapshot.WorkRight): current.WorkRight++; break;
            case nameof(DisplaySnapshot.WorkBottom): current.WorkBottom++; break;
            case nameof(DisplaySnapshot.SystemDpi): current.SystemDpi++; break;
            case nameof(DisplaySnapshot.TargetDpi): current.TargetDpi++; break;
            default: throw new ArgumentOutOfRangeException(nameof(changedProperty));
        }

        Assert.Throws<InvalidOperationException>(
            () => NativeLauncher.ValidateDisplayAccess(expected, current, expected.MonitorHandle, true));
        Assert.Throws<InvalidOperationException>(
            () => NativeLauncher.ValidateDisplayAccess(expected, current, 22, false));
    }

    [Fact]
    public void ValidateDisplayAccess_RejectsUnknownTargetDpiInSingleMonitorMode()
    {
        DisplaySnapshot expected = CreateSnapshot();
        DisplaySnapshot current = CreateSnapshot();
        expected.TargetDpi = current.TargetDpi = 0;

        Assert.Throws<InvalidOperationException>(
            () => NativeLauncher.ValidateDisplayAccess(expected, current, expected.MonitorHandle, true));
        Assert.False(NativeLauncher.ValidateDisplayAccess(expected, current, 22, false));
    }

    private static DisplaySnapshot CreateSnapshot() => new()
    {
        DeviceName = @"\\.\DISPLAY1",
        MonitorHandle = 11,
        MonitorLeft = -1920,
        MonitorTop = 0,
        MonitorRight = 0,
        MonitorBottom = 1080,
        WorkLeft = -1920,
        WorkTop = 20,
        WorkRight = 0,
        WorkBottom = 1080,
        SystemDpi = 96,
        TargetDpi = 144
    };
}
