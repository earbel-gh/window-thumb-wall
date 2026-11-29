using System.ComponentModel;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;

namespace WindowThumbWall;

public partial class MainWindow
{
    private CropSelectionSession? _cropSelection;
    private bool CropSelectionActive => _cropSelection != null;

    private void PopulateCropMenu(ContextMenu menu, int index)
    {
        if (index < 0 || index >= _slots.Count || !_slots[index].IsOccupied)
            return;

        ThumbnailSlot slot = _slots[index];
        var cropItem = new MenuItem { Header = LocalizedText.Get("menu.crop") };
        cropItem.Click += (_, _) => BeginCropSelection(_slots.IndexOf(slot));
        menu.Items.Add(cropItem);

        var resetItem = new MenuItem
        {
            Header = LocalizedText.Get("menu.resetCrop"),
            IsEnabled = slot.SourceCrop != null
        };
        resetItem.Click += (_, _) =>
        {
            if (!_slots.Contains(slot) || !slot.IsOccupied || slot.SourceCrop == null)
                return;

            CancelCropSelection();
            slot.SetSourceCrop(null);
            RequestStateSave();
        };
        menu.Items.Add(resetItem);
    }

    private void BeginCropSelection(int index)
    {
        CancelCropSelection();
        if (index < 0 || index >= _slots.Count || !_slots[index].IsOccupied)
            return;

        ThumbnailSlot slot = _slots[index];
        ShowCropSidebar();
        EndWindowChoice();
        UpdateLayout();
        Border hitLayer = _cellHitLayers[index];
        if (!hitLayer.IsVisible || !hitLayer.IsLoaded || !slot.BeginCropPreview())
        {
            ShowRuleNotice("crop.unavailable");
            return;
        }

        _cropSelection = new CropSelectionSession(slot, hitLayer);
        hitLayer.SetCurrentValue(FrameworkElement.CursorProperty, Cursors.Cross);
        hitLayer.LostMouseCapture += CropHitLayer_LostMouseCapture;
        hitLayer.Unloaded += CropHitLayer_Unloaded;
        hitLayer.IsVisibleChanged += CropHitLayer_IsVisibleChanged;
        hitLayer.SizeChanged += CropHitLayer_SizeChanged;
        LocationChanged += CropWindow_LocationChanged;
        Deactivated += CropWindow_Deactivated;
        ShowRuleNotice("crop.instructions");
    }

    private void ShowCropSidebar()
    {
        // Crop instructions and errors use the sidebar, like window selection.
        if (_isFullScreen)
            ToggleFullScreen();
        SetLeftPanelCollapsed(false);
    }

    private void ShowCropUnavailable()
    {
        ShowCropSidebar();
        ShowRuleNotice("crop.unavailable");
    }

    private bool TryHandleCropMouseDown(int index, MouseButtonEventArgs e)
    {
        if (_cropSelection is not { } session)
            return false;

        e.Handled = true;
        if (!IsCropSelectionTile(index, session) || session.Anchor != null)
            return true;

        if (!TryGetCropPreviewBounds(session, out Rect bounds))
            return true;

        Point start = session.HitLayer.PointToScreen(e.GetPosition(session.HitLayer));
        if (bounds.Contains(start) && start.X < bounds.Right && start.Y < bounds.Bottom &&
            session.HitLayer.CaptureMouse())
        {
            session.Anchor = new Point(
                (start.X - bounds.Left) / bounds.Width,
                (start.Y - bounds.Top) / bounds.Height);
        }

        return true;
    }

    private bool TryHandleCropMouseMove(int index, MouseEventArgs e)
    {
        if (_cropSelection is not { } session)
            return false;

        e.Handled = true;
        if (!IsCropSelectionTile(index, session) || session.Anchor is not Point anchor)
            return true;

        if (e.LeftButton != MouseButtonState.Pressed)
        {
            CancelCropSelection();
            return true;
        }

        if (!TryGetCropPreviewBounds(session, out Rect bounds))
            return true;

        Point end = session.HitLayer.PointToScreen(e.GetPosition(session.HitLayer));
        var selection = new Rect(ProjectCropAnchor(anchor, bounds), end);
        selection.Intersect(bounds);
        if (selection.IsEmpty || selection.Width < 1 || selection.Height < 1)
        {
            session.HideOutline();
        }
        else if (!session.ShowOutline(_mainHwnd, selection))
        {
            CancelCropSelection();
            ShowRuleNotice("crop.unavailable");
        }

        return true;
    }

    private bool TryHandleCropMouseUp(int index, MouseButtonEventArgs e)
    {
        if (_cropSelection is not { } session)
            return false;

        e.Handled = true;
        if (!IsCropSelectionTile(index, session) || session.Anchor is not Point anchor)
            return true;

        if (!TryGetCropPreviewBounds(session, out Rect bounds))
            return true;

        Point end = session.HitLayer.PointToScreen(e.GetPosition(session.HitLayer));
        NormalizedRect? crop = CropSelectionMapper.MapSelection(ProjectCropAnchor(anchor, bounds), end, bounds);
        if (crop != null)
            session.Slot.SetSourceCrop(crop);

        CancelCropSelection();
        if (crop == null)
            ShowRuleNotice("crop.invalid");
        else
            RequestStateSave();

        return true;
    }

    private bool IsCropSelectionTile(int index, CropSelectionSession session) =>
        index >= 0 && index < _slots.Count && ReferenceEquals(_slots[index], session.Slot);

    private bool TryGetCropPreviewBounds(CropSelectionSession session, out Rect bounds)
    {
        bounds = Rect.Empty;
        if (session.Slot.Binding == session.Binding && session.Slot.TryGetPreviewImageBounds(out bounds))
            return true;

        CancelCropSelection();
        ShowRuleNotice("crop.unavailable");
        return false;
    }

    private static Point ProjectCropAnchor(Point anchor, Rect bounds) =>
        new(bounds.Left + anchor.X * bounds.Width, bounds.Top + anchor.Y * bounds.Height);

    private void CancelCropSelection()
    {
        if (_cropSelection is not { } session)
            return;

        _cropSelection = null;
        LocationChanged -= CropWindow_LocationChanged;
        Deactivated -= CropWindow_Deactivated;
        Border hitLayer = session.HitLayer;
        hitLayer.LostMouseCapture -= CropHitLayer_LostMouseCapture;
        hitLayer.Unloaded -= CropHitLayer_Unloaded;
        hitLayer.IsVisibleChanged -= CropHitLayer_IsVisibleChanged;
        hitLayer.SizeChanged -= CropHitLayer_SizeChanged;
        hitLayer.SetCurrentValue(FrameworkElement.CursorProperty, session.OriginalCursor);
        session.HideOutline();
        if (hitLayer.IsMouseCaptured)
            hitLayer.ReleaseMouseCapture();

        session.Slot.EndCropPreview();
        if (RuleNotice.Text == LocalizedText.Get("crop.instructions"))
            RuleNotice.Visibility = Visibility.Collapsed;
    }

    private void CropHitLayer_LostMouseCapture(object sender, MouseEventArgs e)
    {
        if (_cropSelection?.Anchor != null && ReferenceEquals(e.OriginalSource, sender))
            CancelCropSelection();
    }

    private void CropHitLayer_Unloaded(object sender, RoutedEventArgs e) => CancelCropSelection();

    private void CropHitLayer_IsVisibleChanged(object sender, DependencyPropertyChangedEventArgs e)
    {
        if (e.NewValue is false)
            CancelCropSelection();
    }

    private void CropHitLayer_SizeChanged(object sender, SizeChangedEventArgs e) => CancelCropDrag();
    private void CropWindow_LocationChanged(object? sender, EventArgs e) => CancelCropDrag();
    private void CropWindow_Deactivated(object? sender, EventArgs e) => CancelCropSelection();

    private void CancelCropDrag()
    {
        if (_cropSelection?.Anchor != null)
            CancelCropSelection();
    }

    private sealed class CropSelectionSession(ThumbnailSlot slot, Border hitLayer)
    {
        private const int WsPopup = unchecked((int)0x80000000);
        private const int WsExTransparent = 0x00000020;
        private const int WsExNoActivate = 0x08000000;
        private const uint SwpShowWindow = 0x0040;
        private HwndSource? _outline;

        internal ThumbnailSlot Slot { get; } = slot;
        internal ThumbnailBinding? Binding { get; } = slot.Binding;
        internal Border HitLayer { get; } = hitLayer;
        internal Cursor? OriginalCursor { get; } = hitLayer.Cursor;
        internal Point? Anchor { get; set; }

        internal bool ShowOutline(IntPtr owner, Rect bounds)
        {
            int x = (int)Math.Floor(bounds.Left);
            int y = (int)Math.Floor(bounds.Top);
            int width = (int)Math.Ceiling(bounds.Right) - x;
            int height = (int)Math.Ceiling(bounds.Bottom) - y;

            if (_outline == null)
            {
                // Use a separate, click-through HWND above DWM. Native placement avoids
                // WPF Popup repositioning at screen edges or scaling desktop coordinates.
                var parameters = new HwndSourceParameters("Crop selection", width, height)
                {
                    ParentWindow = owner,
                    PositionX = x,
                    PositionY = y,
                    WindowStyle = WsPopup,
                    ExtendedWindowStyle = WsExTransparent | WsExNoActivate | (int)NativeMethods.WS_EX_TOOLWINDOW,
                    UsesPerPixelOpacity = true
                };
                try
                {
                    _outline = new HwndSource(parameters);
                    _outline.RootVisual = new Border
                    {
                        BorderBrush = Brushes.Gold,
                        BorderThickness = new Thickness(2),
                        Background = new SolidColorBrush(Color.FromArgb(35, 255, 215, 0)),
                        IsHitTestVisible = false
                    };
                }
                catch (Win32Exception)
                {
                    HideOutline();
                    return false;
                }
            }

            return NativeMethods.SetWindowPos(_outline.Handle, IntPtr.Zero, x, y, width, height,
                NativeMethods.SWP_NOACTIVATE | NativeMethods.SWP_NOZORDER | SwpShowWindow);
        }

        internal void HideOutline()
        {
            _outline?.Dispose();
            _outline = null;
        }
    }
}
