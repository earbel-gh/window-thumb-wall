using System.Runtime.InteropServices;
using System.Text.Json;

namespace WindowThumbWall.Tests;

public sealed class PackageExecutableIdentityTests
{
    private const string OldName = "Contoso.Fixture_1.0.0.0_x64__123456789abcd";
    private const string CurrentName = "Contoso.Fixture_2.0.0.0_x64__123456789abcd";
    private const string OtherPublisher = "Contoso.Fixture_1.0.0.0_x64__23456789abcde";
    private const string Family = "Contoso.Fixture_123456789abcd";
    private const string OldPath = @"C:\Program Files\WindowsApps\" + OldName + @"\app\Fixture.exe";
    private const string CurrentPath = @"C:\Program Files\WindowsApps\" + CurrentName + @"\app\Fixture.exe";

    [Fact]
    public void Matches_AcceptsSameFamilyAndRelativeExecutableAcrossVersions()
    {
        Assert.True(Match(OldPath, CurrentPath.ToUpperInvariant()));
        Assert.True(Match(@"\\server\share\" + OldName + @"\app\Fixture.exe",
            @"\\SERVER\SHARE\" + CurrentName + @"\app\fixture.exe"));
    }

    [Theory]
    [InlineData(@"C:\Other\WindowsApps\" + OldName + @"\app\Fixture.exe")]
    [InlineData(@"D:\Program Files\WindowsApps\" + OldName + @"\app\Fixture.exe")]
    [InlineData(@"C:\Program Files\WindowsApps\" + OldName + @"\other\Fixture.exe")]
    [InlineData(@"C:\Program Files\WindowsApps\" + OldName + @"\app\other.exe")]
    [InlineData(@"C:\Program Files\WindowsApps\" + OtherPublisher + @"\app\Fixture.exe")]
    [InlineData(@"C:\Program Files\WindowsApps\not-a-package\app\Fixture.exe")]
    [InlineData(@"C:\Program Files\WindowsApps\" + OldName + @"\app\..\app\Fixture.exe")]
    [InlineData(@"C:\Program Files\WindowsApps\" + OldName + @"\app\.\Fixture.exe")]
    [InlineData(@"C:\Program Files\WindowsApps\" + OldName + @"\app\\Fixture.exe")]
    [InlineData(@"C:\Program Files\WindowsApps\" + OldName + @"\app \Fixture.exe")]
    [InlineData(@"C:\Program Files\WindowsApps\" + OldName + @"\COM¹.txt\Fixture.exe")]
    [InlineData(@"C:\Program Files\WindowsApps\" + OldName + @"\app\Fixture.exe:stream")]
    [InlineData(@"C:/Program Files/WindowsApps/" + OldName + @"/app/Fixture.exe")]
    [InlineData(@"C:Program Files\WindowsApps\" + OldName + @"\app\Fixture.exe")]
    [InlineData(@"\\?\C:\Program Files\WindowsApps\" + OldName + @"\app\Fixture.exe")]
    public void Matches_RejectsDifferentOrNoncanonicalSavedPaths(string saved)
    {
        Assert.False(Match(saved, CurrentPath));
    }

    [Fact]
    public void Matches_RequiresBothVerifiedCurrentNamesAndExactPackageDirectory()
    {
        Assert.False(PackageExecutableIdentity.Matches(OldPath, CurrentPath, null, Family, Resolve));
        Assert.False(PackageExecutableIdentity.Matches(OldPath, CurrentPath, CurrentName, null, Resolve));
        Assert.False(PackageExecutableIdentity.Matches(OldPath, CurrentPath, CurrentName, "other_family", Resolve));
        Assert.False(PackageExecutableIdentity.Matches(OldPath, CurrentPath, OldName, Family, Resolve));
        Assert.False(PackageExecutableIdentity.Matches(OldPath, CurrentPath, CurrentName, Family, _ => null));
        Assert.False(Match(OldPath, CurrentPath.Replace(CurrentName, "prefix" + CurrentName)));
        Assert.False(Match(OldPath, @"C:\Program Files\WindowsApps\" + CurrentName + @"\" + CurrentName + @"\Fixture.exe"));
        Assert.False(Match(@"C:\Program Files\WindowsApps\" + OldName + @"\" + CurrentName + @"\Fixture.exe",
            @"C:\Program Files\WindowsApps\" + CurrentName + @"\" + CurrentName + @"\Fixture.exe"));
        Assert.False(Match(OldPath, CurrentPath.Replace(@"\app\", @"\app\..\app\")));
    }

    [Fact]
    public void Matches_RejectsNonPackageExecutablesEvenWithFabricatedEvidence()
    {
        Assert.False(Match(@"C:\Apps\example-v1\example.exe", @"C:\Apps\example-v2\example.exe"));
    }

    [Fact]
    public void WindowsPackageApi_ResolvesUninstalledVersionAndRejectsBadName()
    {
        if (!OperatingSystem.IsWindows())
            return;

        Assert.Equal(Family, NativeMethods.GetPackageFamilyNameFromFullName(OldName));
        Assert.Equal(Family, NativeMethods.GetPackageFamilyNameFromFullName(CurrentName));
        Assert.Equal("Contoso.Fixture_23456789abcde",
            NativeMethods.GetPackageFamilyNameFromFullName(OtherPublisher));
        Assert.Null(NativeMethods.GetPackageFamilyNameFromFullName("not-a-package"));
        Assert.True(PackageExecutableIdentity.Matches(OldPath, CurrentPath, CurrentName, Family));
        Assert.False(PackageExecutableIdentity.Matches(
            OldPath.Replace(OldName, OtherPublisher), CurrentPath, CurrentName, Family));
    }

    [Fact]
    public void RuntimePackageEvidence_DoesNotChangeSerializedIdentityOrLegacyRead()
    {
        WindowIdentity identity = new()
        {
            ExecutablePath = OldPath,
            PackageFullName = CurrentName,
            PackageFamilyName = Family
        };
        string json = JsonSerializer.Serialize(identity);
        using JsonDocument document = JsonDocument.Parse(json);
        Assert.False(document.RootElement.TryGetProperty("PackageFullName", out _));
        Assert.False(document.RootElement.TryGetProperty("PackageFamilyName", out _));
        Assert.Equal(6, document.RootElement.EnumerateObject().Count());
        WindowIdentity restored = JsonSerializer.Deserialize<WindowIdentity>(json)!;
        Assert.Equal(OldPath, restored.ExecutablePath);
        Assert.Null(restored.PackageFullName);
        Assert.Null(restored.PackageFamilyName);
        Assert.Null(identity.WithoutHandle().PackageFullName);
        Assert.Null(identity.WithoutHandle().PackageFamilyName);
        WindowIdentity untrusted = JsonSerializer.Deserialize<WindowIdentity>(
            """{"PackageFullName":"fabricated","PackageFamilyName":"fabricated"}""")!;
        Assert.Null(untrusted.PackageFullName);
        Assert.Null(untrusted.PackageFamilyName);
    }

    [Fact]
    public void Capture_QueriesCurrentProcessWhileCaptureLiveOmitsPackageEvidence()
    {
        if (!OperatingSystem.IsWindows())
            return;

        IntPtr window = CreateWindowEx(0, "STATIC", "package identity test", 0, 0, 0, 0, 0,
            IntPtr.Zero, IntPtr.Zero, IntPtr.Zero, IntPtr.Zero);
        Assert.NotEqual(IntPtr.Zero, window);
        try
        {
            Assert.Equal((string.Empty, (string?)null, (string?)null), NativeMethods.GetProcessImageAndPackageIdentity(null));
            Assert.Equal((string.Empty, (string?)null, (string?)null), NativeMethods.GetProcessImageAndPackageIdentity(uint.MaxValue));
            WindowIdentity live = WindowIdentity.CaptureLive(window);
            WindowIdentity captured = WindowIdentity.Capture(window);
            var actual = NativeMethods.GetProcessImageAndPackageIdentity((uint)Environment.ProcessId);
            Assert.Equal((uint)Environment.ProcessId, captured.ProcessId);
            Assert.Equal(actual.Path, captured.ExecutablePath);
            Assert.Equal(actual.FullName, captured.PackageFullName);
            Assert.Equal(actual.FamilyName, captured.PackageFamilyName);
            Assert.Null(live.PackageFullName);
            Assert.Null(live.PackageFamilyName);
        }
        finally
        {
            DestroyWindow(window);
        }
    }

    private static bool Match(string saved, string current) =>
        PackageExecutableIdentity.Matches(saved, current, CurrentName, Family, Resolve);

    private static string? Resolve(string name)
    {
        if (name.Equals(OldName, StringComparison.OrdinalIgnoreCase) ||
            name.Equals(CurrentName, StringComparison.OrdinalIgnoreCase))
            return Family;
        return name.Equals(OtherPublisher, StringComparison.OrdinalIgnoreCase)
            ? "Contoso.Fixture_23456789abcde" : null;
    }

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern IntPtr CreateWindowEx(uint style, string className, string title, uint windowStyle,
        int x, int y, int width, int height, IntPtr parent, IntPtr menu, IntPtr instance, IntPtr parameter);

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool DestroyWindow(IntPtr window);
}
