using System.IO;
using System.Reflection;
using System.Runtime.ExceptionServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;

namespace WindowThumbWall.Tests;

[Collection("Crop UI isolated state")]
public sealed class IndependentCropFlowTests
{
    [Fact]
    public void AddAnotherTileMenuDisablesAtLimitAndReenablesAfterRemoval()
    {
        WithWindow(window =>
        {
            Guid group = Guid.NewGuid();
            var (first, _) = AddTile(window, NewState(group, Crop(0.1)));
            MenuItem add = AddMenu(window, 0);
            Assert.True(add.IsEnabled);

            var (second, _) = AddTile(window, NewState(group, Crop(0.4)));
            Assert.False(AddMenu(window, 0).IsEnabled);
            Assert.False(AddMenu(window, 1).IsEnabled);

            Invoke(window, "RemoveSlot", 1);
            Assert.Same(first, Assert.Single(Field<List<ThumbnailSlot>>(window, "_slots")));
            Assert.DoesNotContain(second, Field<List<ThumbnailSlot>>(window, "_slots"));
            Assert.True(AddMenu(window, 0).IsEnabled);
        });
    }

    [Theory]
    [InlineData(false, "label.chooseWindowForSource")]
    [InlineData(true, "label.chooseWindowForTile")]
    public void UnresolvedGroupChoiceShowsItsScopeAndRejectsAnUnavailableWindow(bool tileOnly, string labelKey)
    {
        WithWindow(window =>
        {
            Guid group = Guid.NewGuid();
            var (first, _) = AddTile(window, NewState(group, Crop(0.1)), occupied: false);
            var (second, _) = AddTile(window, NewState(group, Crop(0.4)), occupied: false);
            Invoke(window, "BeginTileWindowChoice", first.SlotId, tileOnly);
            Assert.Equal(LocalizedText.Get(labelKey), ((TextBlock)window.FindName("FilterLabel")).Text);

            var list = (ListBox)window.FindName("WindowList");
            list.ItemsSource = null;
            var item = new ListBoxItem { DataContext = Source(22, 84) };
            list.Items.Add(item);
            var doubleClick = new MouseButtonEventArgs(Mouse.PrimaryDevice, Environment.TickCount, MouseButton.Left)
            {
                RoutedEvent = Control.MouseDoubleClickEvent,
                Source = item
            };
            list.RaiseEvent(doubleClick);
            Assert.Equal(LocalizedText.Get("rule.cannotChoose"), ((TextBlock)window.FindName("RuleNotice")).Text);
            Assert.NotNull(Field<object?>(window, "_windowChoice"));
            Assert.True(first.IsUnresolved);
            Assert.True(second.IsUnresolved);
            Assert.Equal(group, first.Intent!.CropSourceGroup);
            Assert.Equal(group, second.Intent!.CropSourceGroup);
            Assert.Equal(Crop(0.1), first.SourceCrop);
            Assert.Equal(Crop(0.4), second.SourceCrop);

            using var input = new HwndSource(new HwndSourceParameters("IndependentCropFlowTests.Choice")
            {
                ParentWindow = new WindowInteropHelper(window).EnsureHandle(),
                WindowStyle = 0x40000000,
                Width = 1,
                Height = 1
            });
            var escape = new KeyEventArgs(Keyboard.PrimaryDevice, input, Environment.TickCount, Key.Escape)
            {
                RoutedEvent = Keyboard.PreviewKeyDownEvent
            };
            list.RaiseEvent(escape);
            Assert.True(escape.Handled);
            Assert.Null(Field<object?>(window, "_windowChoice"));
            Assert.Equal(LocalizedText.Get("label.filter"), ((TextBlock)window.FindName("FilterLabel")).Text);
        });
    }

    [Fact]
    public void EditingEitherTileKeepsTheOtherCropAndBothCropsSurviveSaving()
    {
        WithWindow(window =>
        {
            var (first, _) = AddTile(window, NewState(Guid.NewGuid(), Crop(0.1)));
            var (second, _) = AddTile(window, NewState(first.Intent!.CropSourceGroup!.Value, null));
            NormalizedRect firstCrop = Crop(0.2);
            NormalizedRect secondCrop = Crop(0.5);

            second.SetSourceCrop(secondCrop);
            Assert.Equal(Crop(0.1), first.SourceCrop);
            first.SetSourceCrop(firstCrop);
            Assert.Equal(secondCrop, second.SourceCrop);

            Invoke(window, "SaveState");
            var saved = AppState.Load().Slots.ToDictionary(tile => tile.SlotId);
            Assert.Equal(firstCrop, saved[first.SlotId].SourceCrop);
            Assert.Equal(secondCrop, saved[second.SlotId].SourceCrop);
            Assert.Equal(saved[first.SlotId].CropSourceGroup, saved[second.SlotId].CropSourceGroup);
        });
    }

    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    public void ResetAndEscapeAffectOnlyTheSelectedTile(int selected)
    {
        WithWindow(window =>
        {
            var (first, firstLayer) = AddTile(window, NewState(Guid.NewGuid(), Crop(0.1)));
            var (second, secondLayer) = AddTile(window, NewState(first.Intent!.CropSourceGroup!.Value, Crop(0.4)));
            ThumbnailSlot[] tiles = [first, second];
            Border[] layers = [firstLayer, secondLayer];
            NormalizedRect? otherCrop = tiles[1 - selected].SourceCrop;
            NormalizedRect? original = tiles[selected].SourceCrop;

            InstallSession(window, tiles[selected], layers[selected]);
            using var input = new HwndSource(new HwndSourceParameters("IndependentCropFlowTests.Input")
            {
                ParentWindow = new WindowInteropHelper(window).EnsureHandle(),
                WindowStyle = 0x40000000,
                Width = 1,
                Height = 1
            });
            var escape = new KeyEventArgs(Keyboard.PrimaryDevice, input, Environment.TickCount, Key.Escape)
            {
                RoutedEvent = Keyboard.PreviewKeyDownEvent
            };
            layers[selected].RaiseEvent(escape);
            Assert.True(escape.Handled);
            Assert.Null(Field<object?>(window, "_cropSelection"));
            Assert.Equal(original, tiles[selected].SourceCrop);
            Assert.Equal(otherCrop, tiles[1 - selected].SourceCrop);

            var menu = new ContextMenu();
            Invoke(window, "PopulateCropMenu", menu, selected);
            MenuItem reset = Assert.Single(menu.Items.OfType<MenuItem>(),
                item => Equals(item.Header, LocalizedText.Get("menu.resetCrop")));
            Assert.True(reset.IsEnabled);
            reset.RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));

            Assert.Null(tiles[selected].SourceCrop);
            Assert.Equal(otherCrop, tiles[1 - selected].SourceCrop);
            Assert.Equal(first.Intent!.CropSourceGroup, second.Intent!.CropSourceGroup);
            Invoke(window, "SaveState");
            var saved = AppState.Load().Slots.ToDictionary(tile => tile.SlotId);
            Assert.Null(saved[tiles[selected].SlotId].SourceCrop);
            Assert.Equal(otherCrop, saved[tiles[1 - selected].SlotId].SourceCrop);
        });
    }

    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    public void RemovingOneTilePreservesTheOtherTileAndItsCrop(int removed)
    {
        WithWindow(window =>
        {
            var (first, _) = AddTile(window, NewState(Guid.NewGuid(), Crop(0.1)));
            var (second, _) = AddTile(window, NewState(first.Intent!.CropSourceGroup!.Value, Crop(0.4)));
            ThumbnailSlot survivor = removed == 0 ? second : first;
            Guid survivorId = survivor.SlotId;
            NormalizedRect? survivorCrop = survivor.SourceCrop;

            Invoke(window, "RemoveSlot", removed);

            Assert.Same(survivor, Assert.Single(Field<List<ThumbnailSlot>>(window, "_slots")));
            Assert.Equal(survivorCrop, survivor.SourceCrop);
            Assert.Null(survivor.Intent!.CropSourceGroup);
            Invoke(window, "SaveState");
            SlotState saved = Assert.Single(AppState.Load().Slots);
            Assert.Equal(survivorId, saved.SlotId);
            Assert.Equal(survivorCrop, saved.SourceCrop);
        });
    }

    [Fact]
    public void RemovingRegisteredTileKeepsOneRestoreTargetWithItsOriginalRule()
    {
        WithWindow(window =>
        {
            Guid group = Guid.NewGuid();
            SlotState source = NewState(group, Crop(0.1));
            Field<WindowSlotRules>(window, "_slotRules").SetRule(source);
            AddTile(window, source);
            SlotState survivor = NewState(group, Crop(0.4));
            AddTile(window, survivor);
            Invoke(window, "RemoveSlot", 0);
            Invoke(window, "SaveState");

            AppState state = AppState.Load();
            Assert.Equal(source.RuleId, Assert.Single(state.SpecificWindowRules).RuleId);
            var restored = new MainWindow { ShowActivated = false };
            try
            {
                Invoke(restored, "RestorePanelLayout");
                Invoke(restored, "RestoreSlots");
                var tile = Assert.Single(Field<List<ThumbnailSlot>>(restored, "_slots"));
                Assert.Equal(survivor.SlotId, tile.SlotId);
                Assert.Equal(survivor.SourceCrop, tile.SourceCrop);
                Assert.Equal(source.RuleId, tile.Intent!.RuleId);
                Assert.True(tile.IsPinned);
                Assert.Null(tile.Intent.CropSourceGroup);
            }
            finally { restored.Close(); }
        });
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void AddingSecondTileFillsOnlyMissingRestorationIdentity(bool legacy)
    {
        Guid group = Guid.NewGuid();
        SlotState source = NewState(group, Crop(0.1));
        source.CropSourceGroup = null;
        if (legacy)
            source.Identity = null;
        WindowIdentity captured = Identity(22, 84);
        WindowIdentity expected = source.Identity ?? captured;
        SlotState second = NewState(group, null);
        second.Identity = captured;

        AppState.LinkCropTiles(source, second, captured);

        SlotState[] tiles = [source, second];
        Assert.All(tiles, tile =>
        {
            Assert.Same(expected, tile.Identity);
            Assert.Same(captured, tile.LastBindingIdentity);
            Assert.Equal(group, tile.CropSourceGroup);
        });
        Assert.Null(second.SourceCrop);
        Assert.Equal(2, WindowRestoreMatcher.Match(tiles, [Source(33, 99)]).Count);
    }

    [Fact]
    public void SharedChoiceChecksSiblingRuleBeforeBindingButAllowsDetachingUnregisteredTile()
    {
        Guid group = Guid.NewGuid();
        var rules = new WindowSlotRules();
        SlotState registered = NewState(group, Crop(0.1));
        rules.SetRule(registered);
        SlotState second = NewState(group, null);
        SlotState replacement = NewState(group, null);
        replacement.SlotId = second.SlotId;
        replacement.ProcessName = "other";
        SlotState[] slots = [second, registered];
        var apps = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { "OTHER" };

        Assert.True(WindowSlotRules.ConflictsWithAppRule(replacement, slots, apps));
        Assert.Equal(registered.ProcessName, Assert.Single(rules.All).ProcessName);
        replacement.CropSourceGroup = null;
        Assert.False(WindowSlotRules.ConflictsWithAppRule(replacement, slots, apps));
        rules.ApplySourceChoice(replacement, [replacement, registered]);
        Assert.Equal("synthetic", registered.ProcessName);
        Assert.Equal("synthetic", Assert.Single(rules.All).ProcessName);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void ExplicitReselectionViaSecondTileUpdatesTheOneRuleAndRestoresBoth(bool pinAgain)
    {
        Guid group = Guid.NewGuid();
        var rules = new WindowSlotRules();
        SlotState registered = NewState(group, Crop(0.1));
        rules.SetRule(registered);
        Guid? originalId = registered.RuleId;
        SlotState second = NewState(group, Crop(0.6));
        second.Title = "Mountain Observatory";
        SlotState[] tiles = [second, registered];

        rules.ApplySourceChoice(second, tiles, pinAgain);

        WindowRuleState rule = Assert.Single(rules.All);
        Assert.Equal(originalId, rule.RuleId);
        Assert.Equal(second.Title, rule.TitleAnchor);
        Assert.Null(second.RuleId);
        Assert.Equal(Crop(0.1), registered.SourceCrop);
        Assert.Equal(Crop(0.6), second.SourceCrop);
        var replacement = new WindowInfo
        {
            Handle = new IntPtr(33), ProcessName = second.ProcessName,
            Title = second.Title, Identity = Identity(33, 99)
        };
        Assert.Equal(2, WindowRestoreMatcher.Match(tiles.Select(rules.GetMatchState).ToArray(), [replacement]).Count);
    }

    [Fact]
    public void SavedSharedTilesRestoreTogetherButAmbiguousSourcesRequireChoiceForBoth()
    {
        WithWindow(window =>
        {
            var (first, _) = AddTile(window, NewState(Guid.NewGuid(), Crop(0.1)));
            var (second, _) = AddTile(window, NewState(first.Intent!.CropSourceGroup!.Value, null));
            Invoke(window, "SaveState");
            SlotState[] saved = AppState.Load().Slots.ToArray();
            Assert.Equal(2, saved.Length);
            Assert.Equal(first.SourceCrop, saved[0].SourceCrop);
            Assert.Null(saved[1].SourceCrop);
            Assert.Equal(saved[0].CropSourceGroup, saved[1].CropSourceGroup);

            WindowInfo replacement = Source(22, 84);
            WindowInfo competing = Source(33, 99);
            var choices = new HashSet<int>();
            Assert.Empty(WindowRestoreMatcher.Match(saved, [replacement, competing], choices));
            Assert.Equal(new[] { 0, 1 }, choices.Order().ToArray());

            choices.Clear();
            var matches = WindowRestoreMatcher.Match(saved, [replacement], choices);
            Assert.Equal(2, matches.Count);
            Assert.Same(replacement, matches[0]);
            Assert.Same(replacement, matches[1]);
            Assert.Empty(choices);

            var restored = new MainWindow { ShowActivated = false };
            try
            {
                Invoke(restored, "RestorePanelLayout");
                Invoke(restored, "RestoreSlots");
                ThumbnailSlot[] unresolved = Field<List<ThumbnailSlot>>(restored, "_slots").ToArray();
                Assert.Equal(2, unresolved.Length);
                Assert.All(unresolved, tile => Assert.True(tile.IsUnresolved));
                Assert.Equal(first.SourceCrop, unresolved[0].SourceCrop);
                Assert.Null(unresolved[1].SourceCrop);
                Assert.Equal(first.Intent!.CropSourceGroup, unresolved[1].Intent!.CropSourceGroup);
            }
            finally { restored.Close(); }
        });
    }

    private static (ThumbnailSlot Slot, Border Layer) AddTile(MainWindow window, SlotState state, bool occupied = true)
    {
        int index = (int)Invoke(window, "AddSlot", state.SlotId)!;
        ThumbnailSlot slot = Field<List<ThumbnailSlot>>(window, "_slots")[index];
        slot.SetUnresolved(state);
        if (occupied)
            typeof(ThumbnailSlot).GetProperty(nameof(ThumbnailSlot.Binding), BindingFlags.Instance | BindingFlags.NonPublic)!
                .SetValue(slot, new ThumbnailBinding(new IntPtr(11), 1));
        return (slot, Field<List<Border>>(window, "_cellHitLayers")[index]);
    }

    private static SlotState NewState(Guid group, NormalizedRect? crop) => new()
    {
        SlotId = Guid.NewGuid(),
        ProcessName = "synthetic",
        Title = "Shared dashboard",
        Identity = Identity(11, 42),
        LastBindingIdentity = Identity(11, 42),
        CropSourceGroup = group,
        SourceCrop = crop
    };

    private static NormalizedRect Crop(double x) => new() { X = x, Y = 0.1, Width = 0.3, Height = 0.5 };

    private static WindowIdentity Identity(int handle, int pid) => new()
    {
        Handle = handle,
        ProcessId = (uint)pid,
        ProcessStartTimeUtcTicks = pid * 100,
        ExecutablePath = @"C:\fixture\synthetic.exe",
        WindowClassName = "CropFixture"
    };

    private static WindowInfo Source(int handle, int pid) => new()
    {
        Handle = new IntPtr(handle),
        ProcessName = "synthetic",
        Title = "Shared dashboard",
        Identity = Identity(handle, pid)
    };

    private static MenuItem AddMenu(MainWindow window, int index)
    {
        var menu = (ContextMenu)Invoke(window, "CreateCellMenu", index)!;
        return Assert.Single(menu.Items.OfType<MenuItem>(),
            item => Equals(item.Header, LocalizedText.Get("menu.secondCrop")));
    }

    private static void InstallSession(MainWindow window, ThumbnailSlot slot, Border layer)
    {
        Type type = typeof(MainWindow).GetNestedType("CropSelectionSession", BindingFlags.NonPublic)!;
        object session = Activator.CreateInstance(type, BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic,
            binder: null, args: [slot, layer], culture: null)!;
        typeof(MainWindow).GetField("_cropSelection", BindingFlags.Instance | BindingFlags.NonPublic)!.SetValue(window, session);
        layer.Cursor = Cursors.Cross;
        var notice = (TextBlock)window.FindName("RuleNotice");
        notice.Text = LocalizedText.Get("crop.instructions");
        notice.Visibility = Visibility.Visible;
    }

    private static T Field<T>(object instance, string name) =>
        (T)instance.GetType().GetField(name, BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(instance)!;

    private static object? Invoke(MainWindow window, string name, params object[] args) =>
        typeof(MainWindow).GetMethod(name, BindingFlags.Instance | BindingFlags.NonPublic)!.Invoke(window, args);

    private static void WithWindow(Action<MainWindow> action)
    {
        string directory = Path.Combine(Directory.GetCurrentDirectory(), "IndependentCropFlowTests-" + Guid.NewGuid().ToString("N"));
        string? originalPath = Environment.GetEnvironmentVariable(AppState.StatePathOverrideEnvironmentVariable);
        Environment.SetEnvironmentVariable(AppState.StatePathOverrideEnvironmentVariable, Path.Combine(directory, "state.json"));
        try
        {
            Exception? failure = null;
            var thread = new Thread(() =>
            {
                MainWindow? window = null;
                try
                {
                    window = new MainWindow { ShowActivated = false };
                    Invoke(window, "RestorePanelLayout");
                    Invoke(window, "RestoreSlots");
                    typeof(MainWindow).GetField("_stateTrackingEnabled", BindingFlags.Instance | BindingFlags.NonPublic)!
                        .SetValue(window, true);
                    action(window);
                }
                catch (Exception ex) { failure = ex; }
                finally
                {
                    try { window?.Close(); }
                    catch (Exception ex) { failure ??= ex; }
                }
            }) { IsBackground = true };
            thread.SetApartmentState(ApartmentState.STA);
            thread.Start();
            thread.Join();
            if (failure != null)
                ExceptionDispatchInfo.Capture(failure).Throw();
        }
        finally
        {
            Environment.SetEnvironmentVariable(AppState.StatePathOverrideEnvironmentVariable, originalPath);
            if (Directory.Exists(directory))
                Directory.Delete(directory, recursive: true);
        }
    }
}
