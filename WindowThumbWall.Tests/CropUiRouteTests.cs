using System.IO;
using System.Reflection;
using System.Runtime.ExceptionServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;

namespace WindowThumbWall.Tests;

[CollectionDefinition("Crop UI isolated state", DisableParallelization = true)]
public sealed class CropUiIsolatedStateCollection;

[Collection("Crop UI isolated state")]
public sealed class CropUiRouteTests
{
    [Theory]
    [InlineData(false, false)]
    [InlineData(false, true)]
    [InlineData(true, false)]
    [InlineData(true, true)]
    public void CropMenuOpensSidebarBeforeReportingUnavailable(bool fullscreen, bool collapsed)
    {
        WithWindow(window =>
        {
            var (slot, layer) = AddSyntheticSlot(window);
            if (collapsed)
                Click(window, "CollapseLeftPanelButton");
            if (fullscreen)
                Click(window, "FullScreenButton");

            Type choiceType = typeof(MainWindow).GetNestedType("WindowChoice", BindingFlags.NonPublic)!;
            object choice = Activator.CreateInstance(choiceType, BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic,
                binder: null, args: [slot.SlotId], culture: null)!;
            typeof(MainWindow).GetField("_windowChoice", BindingFlags.Instance | BindingFlags.NonPublic)!.SetValue(window, choice);
            ((TextBlock)window.FindName("FilterLabel")).Text = LocalizedText.Get("label.chooseWindowForSlot");
            object? focused = Keyboard.FocusedElement;
            NormalizedRect? original = slot.SourceCrop;

            Menu(CropMenu(window), "menu.crop").RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));

            Assert.False(Field<bool>(window, "_isFullScreen"));
            Assert.False(Field<bool>(window, "_isLeftPanelCollapsed"));
            Assert.Equal(Visibility.Visible, ((UIElement)window.FindName("LeftPanel")).Visibility);
            Assert.Null(Field<object?>(window, "_windowChoice"));
            Assert.Equal(LocalizedText.Get("label.filter"), ((TextBlock)window.FindName("FilterLabel")).Text);
            Assert.Equal(Visibility.Visible, Notice(window).Visibility);
            Assert.Equal(LocalizedText.Get("crop.unavailable"), Notice(window).Text);
            Assert.Null(Field<object?>(window, "_cropSelection"));
            Assert.Equal(original, slot.SourceCrop);
            Assert.Same(Cursors.Hand, layer.Cursor);
            Assert.Same(focused, Keyboard.FocusedElement);
        });
    }

    [Theory]
    [InlineData("collapse")]
    [InlineData("fullscreen-button")]
    [InlineData("fullscreen-enter")]
    [InlineData("fullscreen-escape")]
    public void SidebarOrFullscreenRouteCancelsActiveCrop(string route)
    {
        WithWindow(window =>
        {
            var (slot, layer) = AddSyntheticSlot(window);
            if (route == "fullscreen-escape")
                Click(window, "FullScreenButton");

            NormalizedRect? original = slot.SourceCrop;
            InstallSyntheticSession(window, slot, layer);
            object? focused = Keyboard.FocusedElement;
            if (route == "collapse")
                Click(window, "CollapseLeftPanelButton");
            else if (route == "fullscreen-button")
                Click(window, "FullScreenButton");
            else
            {
                using HwndSource source = InputSource(window);
                UIElement wall = (UIElement)window.FindName("ThumbGrid");
                Key key = route == "fullscreen-enter" ? Key.Enter : Key.Escape;
                Assert.True(RaiseKey(wall, source, key).Handled);
                if (key == Key.Escape)
                {
                    Assert.Null(Field<object?>(window, "_cropSelection"));
                    Assert.True(Field<bool>(window, "_isFullScreen"));
                    Assert.True(RaiseKey(wall, source, key).Handled);
                }
            }

            Assert.Null(Field<object?>(window, "_cropSelection"));
            Assert.Same(Cursors.Hand, layer.Cursor);
            Assert.Equal(Visibility.Collapsed, Notice(window).Visibility);
            Assert.Equal(original, slot.SourceCrop);
            Assert.Equal(route == "collapse", Field<bool>(window, "_isLeftPanelCollapsed"));
            Assert.Equal(route is "fullscreen-button" or "fullscreen-enter", Field<bool>(window, "_isFullScreen"));
            Assert.Same(focused, Keyboard.FocusedElement);
        });
    }

    [Theory]
    [InlineData(false, false)]
    [InlineData(false, true)]
    [InlineData(true, false)]
    [InlineData(true, true)]
    public void EscapeFromChildCancelsCropBeforeFullscreenAndPreservesFocus(bool fullscreen, bool collapsed)
    {
        WithWindow(window =>
        {
            if (collapsed)
                Click(window, "CollapseLeftPanelButton");
            if (fullscreen)
                Click(window, "FullScreenButton");

            var (slot, layer) = AddSyntheticSlot(window);
            NormalizedRect? original = slot.SourceCrop;
            InstallSyntheticSession(window, slot, layer);
            object? focused = Keyboard.FocusedElement;
            using HwndSource source = InputSource(window);
            var child = (UIElement)window.FindName("ThumbGrid");
            KeyEventArgs escape = RaiseKey(child, source, Key.Escape);

            Assert.Same(child, escape.OriginalSource);
            Assert.True(escape.Handled);
            Assert.Null(Field<object?>(window, "_cropSelection"));
            Assert.Same(Cursors.Hand, layer.Cursor);
            Assert.Equal(original, slot.SourceCrop);
            Assert.Equal(fullscreen, Field<bool>(window, "_isFullScreen"));
            Assert.Equal(collapsed, Field<bool>(window, "_isLeftPanelCollapsed"));
            Assert.Same(focused, Keyboard.FocusedElement);

            if (fullscreen)
            {
                Assert.True(RaiseKey(child, source, Key.Escape).Handled);
                Assert.False(Field<bool>(window, "_isFullScreen"));
                Assert.Equal(collapsed, Field<bool>(window, "_isLeftPanelCollapsed"));
            }
        });
    }

    [Fact]
    public void UnavailablePreviewAndFailedDragKeepCropAndAllowRetry()
    {
        WithWindow(window =>
        {
            var (slot, layer) = AddSyntheticSlot(window);
            NormalizedRect? original = slot.SourceCrop;
            ContextMenu menu = CropMenu(window);
            MenuItem crop = Menu(menu, "menu.crop");

            crop.RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));
            Assert.Null(Field<object?>(window, "_cropSelection"));
            Assert.Equal(LocalizedText.Get("crop.unavailable"), Notice(window).Text);
            Assert.Equal(original, slot.SourceCrop);
            Assert.Same(Cursors.Hand, layer.Cursor);

            InstallSyntheticSession(window, slot, layer);
            var mouse = new MouseButtonEventArgs(Mouse.PrimaryDevice, Environment.TickCount, MouseButton.Left)
            {
                RoutedEvent = UIElement.PreviewMouseLeftButtonDownEvent
            };
            layer.RaiseEvent(mouse);
            Assert.True(mouse.Handled);
            Assert.Null(Field<object?>(window, "_cropSelection"));
            Assert.Equal(LocalizedText.Get("crop.unavailable"), Notice(window).Text);
            Assert.Equal(original, slot.SourceCrop);
            Assert.Same(Cursors.Hand, layer.Cursor);

            crop.RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));
            Assert.Null(Field<object?>(window, "_cropSelection"));
            Assert.Equal(original, slot.SourceCrop);
        });
    }

    [Fact]
    public void ResetMenuClickPersistsCropAndRecoversAfterSaveFailureWithSidebarCollapsed()
    {
        WithWindow(window =>
        {
            var (slot, _) = AddSyntheticSlot(window);
            Guid group = slot.Intent!.CropSourceGroup!.Value;
            ContextMenu menu = CropMenu(window);
            MenuItem reset = Menu(menu, "menu.resetCrop");
            Assert.True(reset.IsEnabled);

            Click(window, "CollapseLeftPanelButton");
            Border layer = Field<List<Border>>(window, "_cellHitLayers")[0];
            InstallSyntheticSession(window, slot, layer);
            reset.RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));
            Assert.Null(Field<object?>(window, "_cropSelection"));
            Assert.Same(Cursors.Hand, layer.Cursor);
            Assert.Null(slot.SourceCrop);
            Assert.Equal(group, slot.Intent.CropSourceGroup);
            Assert.False(Menu(CropMenu(window), "menu.resetCrop").IsEnabled);

            AppState state = Field<AppState>(window, "_state");
            string path = state.SourcePath!;
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            using (FileStream held = File.Open(path, FileMode.CreateNew, FileAccess.ReadWrite, FileShare.None))
            {
                Invoke(window, "SaveState");
                Assert.Equal(Visibility.Visible, ((UIElement)window.FindName("StateNotice")).Visibility);
                Assert.Equal(Visibility.Visible, ((UIElement)window.FindName("StateRetryButton")).Visibility);
            }
            File.Delete(path);
            Click(window, "StateRetryButton");
            Assert.Equal(Visibility.Collapsed, ((UIElement)window.FindName("StateNotice")).Visibility);
            AppState reloaded = AppState.Load();
            SlotState saved = Assert.Single(reloaded.Slots);
            Assert.Equal(slot.SlotId, saved.SlotId);
            Assert.Equal(group, saved.CropSourceGroup);
            Assert.Null(saved.SourceCrop);
            Assert.True(reloaded.IsLeftPanelCollapsed);
        });
    }

    [Fact]
    public void SavedCropRestoresAsUnresolvedWithoutLosingAutomaticIntent()
    {
        WithWindow(window =>
        {
            var (slot, _) = AddSyntheticSlot(window);
            slot.Intent!.IsAutomatic = true;
            Guid id = slot.SlotId;
            Guid? group = slot.Intent.CropSourceGroup;
            NormalizedRect? crop = slot.SourceCrop;
            Click(window, "CollapseLeftPanelButton");
            Invoke(window, "SaveState");

            var restored = new MainWindow { ShowActivated = false };
            try
            {
                Invoke(restored, "RestorePanelLayout");
                Invoke(restored, "RestoreSlots");
                ThumbnailSlot savedSlot = Assert.Single(Field<List<ThumbnailSlot>>(restored, "_slots"));
                Assert.True(savedSlot.IsUnresolved);
                Assert.True(savedSlot.Intent!.IsAutomatic);
                Assert.Equal(id, savedSlot.SlotId);
                Assert.Equal(group, savedSlot.Intent.CropSourceGroup);
                Assert.Equal(crop, savedSlot.SourceCrop);
                Assert.True(Field<bool>(restored, "_isLeftPanelCollapsed"));
            }
            finally { restored.Close(); }
        });
    }

    [Fact]
    public void EnterOnSidebarButtonRemainsUnconsumedDuringCrop()
    {
        WithWindow(window =>
        {
            var (slot, layer) = AddSyntheticSlot(window);
            InstallSyntheticSession(window, slot, layer);
            using HwndSource source = InputSource(window);
            var button = (Button)window.FindName("CollapseLeftPanelButton");
            object? focused = Keyboard.FocusedElement;
            KeyEventArgs enter = RaiseKey(button, source, Key.Enter);

            Assert.Same(button, enter.OriginalSource);
            Assert.False(enter.Handled);
            Assert.NotNull(Field<object?>(window, "_cropSelection"));
            Assert.False(Field<bool>(window, "_isFullScreen"));
            Assert.Same(focused, Keyboard.FocusedElement);
            Assert.True(RaiseKey(button, source, Key.Escape).Handled);
            Assert.Null(Field<object?>(window, "_cropSelection"));
        });
    }

    [Fact]
    public void RegistrationRefreshStateResetKeepsFailedCropRecoveryPending()
    {
        WithWindow(window =>
        {
            var (slot, _) = AddSyntheticSlot(window);
            slot.Intent!.SourceCrop = null;
            typeof(ThumbnailSlot).GetField("_cropUpdateFailed", BindingFlags.Instance | BindingFlags.NonPublic)!
                .SetValue(slot, true);

            typeof(ThumbnailSlot).GetMethod("ResetAppliedState", BindingFlags.Instance | BindingFlags.NonPublic)!
                .Invoke(slot, null);

            Assert.True(slot.NeedsCropMaintenance);
            slot.Clear();
            Assert.False(slot.NeedsCropMaintenance);
        });
    }

    [Fact]
    public void RemovingSecondCropRestoresAutomaticSlotLifetimeWithoutLosingItsCrop()
    {
        WithWindow(window =>
        {
            var (original, _) = AddSyntheticSlot(window);
            original.Intent!.IsAutomatic = true;
            Guid group = original.Intent.CropSourceGroup!.Value;
            int secondIndex = (int)Invoke(window, "AddSlot", Guid.NewGuid())!;
            var second = Field<List<ThumbnailSlot>>(window, "_slots")[secondIndex];
            SlotState secondState = NewState(second.SlotId);
            secondState.CropSourceGroup = group;
            second.SetUnresolved(secondState);
            NormalizedRect? crop = original.SourceCrop;

            Invoke(window, "RemoveSlot", secondIndex);

            Assert.Null(original.Intent.CropSourceGroup);
            Assert.Equal(crop, original.SourceCrop);
            Assert.False((bool)typeof(MainWindow).GetMethod("IsTransientAutomatic", BindingFlags.Static | BindingFlags.NonPublic)!
                .Invoke(null, [original.Intent])!);
            original.Intent.SourceCrop = null;
            Assert.True((bool)typeof(MainWindow).GetMethod("IsTransientAutomatic", BindingFlags.Static | BindingFlags.NonPublic)!
                .Invoke(null, [original.Intent])!);
        });
    }

    [Fact]
    public void CropSiblingsCannotBindToDifferentLiveWindows()
    {
        WithWindow(window =>
        {
            var (slot, _) = AddSyntheticSlot(window);
            SlotState sibling = NewState(Guid.NewGuid());
            sibling.CropSourceGroup = slot.Intent!.CropSourceGroup;
            SlotState unrelated = NewState(Guid.NewGuid());

            Assert.True((bool)Invoke(window, "CanBindCropSource", sibling, new IntPtr(1))!);
            Assert.False((bool)Invoke(window, "CanBindCropSource", sibling, new IntPtr(2))!);
            Assert.False((bool)Invoke(window, "CanBindCropSource", unrelated, new IntPtr(1))!);
            Assert.True((bool)Invoke(window, "HasBoundCropSource", sibling)!);
            Assert.Null(Invoke(window, "FindBoundCropSource", sibling));
        });
    }

    [Fact]
    public void ProvisionalBinding_PreservesManualAnchorAndExplicitChoiceStopsReconsideration()
    {
        WithWindow(window =>
        {
            var (slot, _) = AddSyntheticSlot(window);
            SlotState intent = slot.Intent!;
            var original = new WindowIdentity
            {
                Handle = 10, ProcessId = 42, ProcessStartTimeUtcTicks = 123,
                ExecutablePath = @"C:\fixture\app.exe", WindowClassName = "Fixture"
            };
            intent.Title = "Chat | Original topic | Example";
            intent.Identity = original;
            intent.LastBindingIdentity = original;
            SlotState snapshot = (SlotState)Invoke(window, "GetMatchAnchor", intent)!;
            var currentIdentity = new WindowIdentity
            {
                Handle = 1, ProcessId = 84, ProcessStartTimeUtcTicks = 456,
                ExecutablePath = original.ExecutablePath, WindowClassName = original.WindowClassName
            };
            intent.LastBindingIdentity = currentIdentity;
            WindowInfo current = new()
            {
                Handle = (IntPtr)1, ProcessName = intent.ProcessName,
                Title = "Chat | Different topic | Example", Identity = currentIdentity
            };

            Invoke(window, "TrackProvisionalBinding", slot, snapshot, current);
            var provisional = Field<Dictionary<Guid, ProvisionalBinding>>(window, "_provisionalBindings");
            Assert.Same(original, Assert.Single(provisional).Value.Anchor.LastBindingIdentity);
            Assert.Same(original, intent.Identity);

            Invoke(window, "ForgetProvisionalChoice", slot.SlotId, intent.CropSourceGroup!.Value, false);
            Assert.Empty(provisional);

            SlotState alreadyBound = (SlotState)Invoke(window, "GetMatchAnchor", intent)!;
            Invoke(window, "TrackProvisionalBinding", slot, alreadyBound, current);
            Assert.Empty(provisional);
        });
    }

    [Fact]
    public void ReboundCropSiblingWaitsForCacheAndRestoresOnlyToReplacementAfterRestart()
    {
        WithWindow(window =>
        {
            var (rebound, _) = AddSyntheticSlot(window);
            SlotState replacement = rebound.Intent!;
            var old = Source(2, 20, "old-editor");
            var current = Source(1, 10, "new-editor");
            replacement.ProcessName = current.ProcessName;
            replacement.Title = current.Title;
            replacement.Identity = current.Identity;
            replacement.LastBindingIdentity = current.Identity;

            int siblingIndex = (int)Invoke(window, "AddSlot", Guid.NewGuid())!;
            ThumbnailSlot sibling = Field<List<ThumbnailSlot>>(window, "_slots")[siblingIndex];
            SlotState waiting = NewState(sibling.SlotId);
            waiting.CropSourceGroup = replacement.CropSourceGroup;
            waiting.ProcessName = old.ProcessName;
            waiting.Title = old.Title;
            waiting.Identity = old.Identity;
            waiting.SourceCrop = new NormalizedRect { X = 0.6, Width = 0.4, Height = 1 };
            NormalizedRect? crop = waiting.SourceCrop;
            sibling.SetUnresolved(waiting);

            // Model a successful explicit rebind before the window cache catches up.
            Field<WindowSlotRules>(window, "_slotRules").ApplySourceChoice(replacement, [replacement, waiting]);
            Invoke(window, "RetrySpecificWindowRules");
            Assert.True(sibling.IsUnresolved);
            Invoke(window, "SaveState");

            List<SlotState> restored = AppState.Load().Slots;
            Assert.Equal(2, restored.Count);
            SlotState saved = Assert.Single(restored, tile => tile.SlotId == sibling.SlotId);
            Assert.Equal(crop, saved.SourceCrop);
            Assert.Equal(replacement.CropSourceGroup, saved.CropSourceGroup);
            Assert.Equal(current.ProcessName, saved.ProcessName);
            Assert.Equal(current.Identity!.ExecutablePath, saved.LastBindingIdentity?.ExecutablePath);
            Assert.Empty(WindowRestoreMatcher.Match(restored, [old]));
            var matches = WindowRestoreMatcher.Match(restored, [old, current]);
            Assert.Equal(2, matches.Count);
            Assert.All(matches.Values, match => Assert.Same(current, match));
        });

        static WindowInfo Source(int handle, int pid, string process) => new()
        {
            Handle = new IntPtr(handle),
            ProcessName = process,
            Title = "Crop dashboard",
            Identity = new WindowIdentity
            {
                Handle = handle,
                ProcessId = (uint)pid,
                ProcessStartTimeUtcTicks = pid * 100,
                ExecutablePath = $@"C:\fixture\{process}.exe",
                WindowClassName = "CropFixture"
            }
        };
    }

    [Fact]
    public void ResetMenuFromRemovedSlotDoesNotMutateReplacement()
    {
        WithWindow(window =>
        {
            var (oldSlot, _) = AddSyntheticSlot(window);
            MenuItem reset = Menu(CropMenu(window), "menu.resetCrop");
            List<ThumbnailSlot> slots = Field<List<ThumbnailSlot>>(window, "_slots");
            slots.Remove(oldSlot);
            var replacement = new ThumbnailSlot(new ThumbHost(), IntPtr.Zero);
            var replacementState = NewState(replacement.SlotId);
            replacement.SetUnresolved(replacementState);
            slots.Add(replacement);

            reset.RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));
            Assert.NotNull(oldSlot.SourceCrop);
            Assert.NotNull(replacement.SourceCrop);
        });
    }

    private static (ThumbnailSlot Slot, Border Layer) AddSyntheticSlot(MainWindow window)
    {
        int index = (int)Invoke(window, "AddSlot", Guid.NewGuid())!;
        ThumbnailSlot slot = Field<List<ThumbnailSlot>>(window, "_slots")[index];
        slot.SetUnresolved(NewState(slot.SlotId));
        typeof(ThumbnailSlot).GetProperty(nameof(ThumbnailSlot.Binding), BindingFlags.Instance | BindingFlags.NonPublic)!
            .SetValue(slot, new ThumbnailBinding(new IntPtr(1), 1));
        return (slot, Field<List<Border>>(window, "_cellHitLayers")[index]);
    }

    private static SlotState NewState(Guid id) => new()
    {
        SlotId = id,
        ProcessName = "synthetic",
        Title = "Synthetic crop",
        CropSourceGroup = Guid.NewGuid(),
        SourceCrop = new NormalizedRect { X = 0.1, Y = 0.2, Width = 0.5, Height = 0.6 }
    };

    private static void InstallSyntheticSession(MainWindow window, ThumbnailSlot slot, Border layer)
    {
        Type type = typeof(MainWindow).GetNestedType("CropSelectionSession", BindingFlags.NonPublic)!;
        object session = Activator.CreateInstance(type, BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic,
            binder: null, args: [slot, layer], culture: null)!;
        typeof(MainWindow).GetField("_cropSelection", BindingFlags.Instance | BindingFlags.NonPublic)!.SetValue(window, session);
        layer.Cursor = Cursors.Cross;
        Notice(window).Text = LocalizedText.Get("crop.instructions");
        Notice(window).Visibility = Visibility.Visible;
    }

    private static ContextMenu CropMenu(MainWindow window)
    {
        var menu = new ContextMenu();
        Invoke(window, "PopulateCropMenu", menu, 0);
        return menu;
    }

    private static MenuItem Menu(ContextMenu menu, string key) =>
        Assert.Single(menu.Items.OfType<MenuItem>(), item => Equals(item.Header, LocalizedText.Get(key)));

    private static TextBlock Notice(MainWindow window) => (TextBlock)window.FindName("RuleNotice");

    private static void Click(MainWindow window, string name) =>
        ((Button)window.FindName(name)).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));

    private static HwndSource InputSource(MainWindow window) => new(new HwndSourceParameters("CropUiRouteTests.Input")
    {
        ParentWindow = new WindowInteropHelper(window).EnsureHandle(),
        WindowStyle = 0x40000000,
        Width = 1,
        Height = 1
    });

    private static KeyEventArgs RaiseKey(UIElement element, HwndSource source, Key key)
    {
        var args = new KeyEventArgs(Keyboard.PrimaryDevice, source, Environment.TickCount, key)
        {
            RoutedEvent = Keyboard.PreviewKeyDownEvent
        };
        element.RaiseEvent(args);
        return args;
    }

    private static T Field<T>(object instance, string name) =>
        (T)instance.GetType().GetField(name, BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(instance)!;

    private static object? Invoke(MainWindow window, string name, params object[] args) =>
        typeof(MainWindow).GetMethod(name, BindingFlags.Instance | BindingFlags.NonPublic)!.Invoke(window, args);

    private static void WithWindow(Action<MainWindow> action)
    {
        string directory = Path.Combine(Directory.GetCurrentDirectory(), "CropUiRouteTests-" + Guid.NewGuid().ToString("N"));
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
