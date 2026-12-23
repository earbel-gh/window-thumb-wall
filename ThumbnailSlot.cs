using System.Windows;
using System.Diagnostics;

namespace WindowThumbWall;

/// <summary>
/// Manages one DWM thumbnail registration bound to a <see cref="ThumbHost"/> cell.
/// The thumbnail is rendered by the DWM compositor on the top-level owner window
/// at the screen position that corresponds to the child HWND of the ThumbHost.
/// </summary>
internal sealed class ThumbnailSlot
{
    private readonly ThumbHost _host;
    private readonly IntPtr _ownerHwnd;
    private readonly DwmThumbnailRegistration _thumbnail;
    private bool _hasAppliedState;
    private bool _lastVisible;
    private NativeMethods.RECT _lastDestination;
    private NativeMethods.RECT? _lastSource;
    private bool _cropPreviewRequested;
    private bool _cropPreviewApplied;
    private bool _cropUpdateFailed;

    internal Guid SlotId { get; }
    internal ThumbnailBinding? Binding { get; private set; }
    internal IntPtr SourceHwnd => Binding?.Handle ?? IntPtr.Zero;
    internal string SourceTitle { get; private set; } = string.Empty;
    internal string SourceProcessName { get; private set; } = string.Empty;
    internal WindowIdentity? Identity { get; private set; }
    internal SlotState? Intent { get; private set; }
    internal SlotState? UnresolvedState => IsOccupied ? null : Intent;
    internal bool IsPinned => Intent?.RuleId != null;
    internal bool IsOccupied => SourceHwnd != IntPtr.Zero;
    internal bool IsUnresolved => !IsOccupied && UnresolvedState != null;
    internal bool HasRegistration => _thumbnail.Handle != IntPtr.Zero;
    internal NormalizedRect? SourceCrop => Intent?.SourceCrop;
    internal bool NeedsCropMaintenance =>
        IsOccupied && (SourceCrop != null || _cropPreviewRequested || _cropUpdateFailed);

    internal ThumbnailSlot(ThumbHost host, IntPtr ownerHwnd, Guid? slotId = null)
    {
        _host = host;
        _ownerHwnd = ownerHwnd;
        SlotId = slotId ?? Guid.NewGuid();
        _thumbnail = new DwmThumbnailRegistration(AcquireThumbnail, static handle => NativeMethods.DwmUnregisterThumbnail(handle));
    }

    internal bool Assign(ThumbnailBinding binding, string title, string processName, WindowIdentity identity, SlotState intent,
        NormalizedRect? sourceCrop = null)
    {
        if (intent.SlotId != SlotId || !_thumbnail.TryReplace(binding.Handle))
            return false;

        SetBinding(binding, title, processName, identity, intent, sourceCrop);
        return true;
    }

    internal IntPtr PrepareReplacement(IntPtr source) => _thumbnail.Prepare(source);

    internal void DiscardReplacement(IntPtr prepared) => _thumbnail.DiscardPrepared(prepared);

    internal void CommitReplacement(ref IntPtr prepared, ThumbnailBinding binding, string title, string processName,
        WindowIdentity identity, SlotState intent)
    {
        if (intent.SlotId != SlotId)
            throw new ArgumentException("The saved intent belongs to a different slot.", nameof(intent));
        _thumbnail.CommitPrepared(prepared);
        prepared = IntPtr.Zero;
        SetBinding(binding, title, processName, identity, intent, intent.SourceCrop);
    }

    private void SetBinding(ThumbnailBinding binding, string title, string processName, WindowIdentity identity,
        SlotState intent, NormalizedRect? sourceCrop)
    {
        ResetAppliedState();
        _cropUpdateFailed = false;
        Binding = binding;
        SourceTitle = title;
        SourceProcessName = processName;
        Identity = identity;
        intent.LastBindingIdentity = identity;
        intent.SourceCrop = NormalizedRect.Normalize(sourceCrop);
        Intent = intent;
        _cropPreviewRequested = false;

        UpdateThumbnail();
    }

    internal void SetUnresolved(SlotState state)
    {
        if (state.SlotId != SlotId)
            throw new ArgumentException("The saved intent belongs to a different slot.", nameof(state));
        Clear();
        Intent = state;
    }

    internal bool RefreshRegistration(ThumbnailBinding expected, TaskbarWindowOrder windows)
    {
        if (Binding != expected || !_thumbnail.TryRefresh(expected, windows, IsNativeSourceValid))
            return false;

        ResetAppliedState();
        UpdateThumbnail();
        return true;
    }

    internal void ReleaseRegistration()
    {
        _thumbnail.Release();
        ResetAppliedState();
    }

    internal void Clear()
    {
        _cropPreviewRequested = false;
        _cropUpdateFailed = false;
        ReleaseRegistration();
        ResetSourceInfo();
    }

    private void ResetAppliedState()
    {
        _hasAppliedState = false;
        _lastVisible = false;
        _lastDestination = default;
        _lastSource = null;
        _cropPreviewApplied = false;
    }

    internal void SetSourceCrop(NormalizedRect? crop)
    {
        if (Intent == null)
            return;

        Intent.SourceCrop = NormalizedRect.Normalize(crop);
        UpdateThumbnail();
    }

    internal bool BeginCropPreview()
    {
        _cropPreviewRequested = true;
        UpdateThumbnail();
        if (TryGetPreviewImageBounds(out _))
            return true;

        EndCropPreview();
        return false;
    }

    internal void EndCropPreview()
    {
        if (!_cropPreviewRequested)
            return;

        _cropPreviewRequested = false;
        UpdateThumbnail();
    }

    internal bool TryGetPreviewImageBounds(out Rect screenBounds)
    {
        screenBounds = Rect.Empty;
        var origin = new NativeMethods.POINT();
        if (!_cropPreviewRequested || !_cropPreviewApplied || !_lastVisible ||
            !NativeMethods.ClientToScreen(_ownerHwnd, ref origin))
            return false;

        screenBounds = new Rect(
            origin.X + _lastDestination.Left, origin.Y + _lastDestination.Top,
            _lastDestination.Right - _lastDestination.Left, _lastDestination.Bottom - _lastDestination.Top);
        return true;
    }

    /// <summary>
    /// Recalculates the destination rectangle from the ThumbHost's native HWND
    /// position relative to the owner window's client area, then pushes it to DWM.
    /// Also auto-hides the thumbnail when the host HWND is not visible.
    /// </summary>
    internal void UpdateThumbnail()
    {
        if (_thumbnail.Handle == IntPtr.Zero || _host.Hwnd == IntPtr.Zero) return;

        // If the host HWND is hidden (e.g. cell collapsed), hide the DWM thumbnail.
        if (!NativeMethods.IsWindowVisible(_host.Hwnd))
        {
            HideThumbnail();
            return;
        }

        NativeMethods.GetClientRect(_host.Hwnd, out var hostRect);
        if (hostRect.Right <= 0 || hostRect.Bottom <= 0)
        {
            if (_cropPreviewRequested || SourceCrop != null)
                HideThumbnail();
            return;
        }

        var hostPt = new NativeMethods.POINT();
        bool hostMapped = NativeMethods.ClientToScreen(_host.Hwnd, ref hostPt);

        var mainPt = new NativeMethods.POINT();
        bool ownerMapped = NativeMethods.ClientToScreen(_ownerHwnd, ref mainPt);

        int left   = hostPt.X - mainPt.X;
        int top    = hostPt.Y - mainPt.Y;
        int right  = left + hostRect.Right;
        int bottom = top + hostRect.Bottom;
        var destination = new NativeMethods.RECT
        {
            Left = left,
            Top = top,
            Right = right,
            Bottom = bottom
        };

        bool preview = _cropPreviewRequested;
        NormalizedRect? crop = preview ? null : NormalizedRect.Normalize(SourceCrop);
        bool restoringFullSource = !preview && crop == null && _lastSource.HasValue;
        NativeMethods.RECT? source = null;
        if (preview || crop != null)
        {
            if (!hostMapped || !ownerMapped ||
                NativeMethods.DwmQueryThumbnailSourceSize(_thumbnail.Handle, out var size) < 0 ||
                size.Width <= 0 || size.Height <= 0)
            {
                ReportCropUpdateFailure();
                HideThumbnail();
                return;
            }

            NativeMethods.RECT region = CropSelectionMapper.ToSourceRect(crop, size.Width, size.Height);
            Rect fit = CropSelectionMapper.GetImageBounds(new Size(hostRect.Right, hostRect.Bottom),
                new Size(region.Right - region.Left, region.Bottom - region.Top), capAtNativeSize: crop != null);
            destination.Left += (int)fit.Left;
            destination.Top += (int)fit.Top;
            destination.Right = destination.Left + (int)fit.Width;
            destination.Bottom = destination.Top + (int)fit.Height;
            source = region;
        }
        else if (_lastSource.HasValue)
        {
            // DWM retains rcSource when the flag is omitted. A fresh registration restores
            // the original native source behavior, including after the source window resizes.
            if (!IsNativeSourceValid() || !_thumbnail.TryReplace(SourceHwnd))
            {
                ReportCropUpdateFailure();
                HideThumbnail();
                return;
            }
            ResetAppliedState();
        }

        if (_hasAppliedState && _lastVisible && RectEquals(_lastDestination, destination) &&
            Nullable.Equals(_lastSource, source))
        {
            _cropPreviewApplied = preview;
            return;
        }

        var props = new NativeMethods.DWM_THUMBNAIL_PROPERTIES
        {
            dwFlags = NativeMethods.DWM_TNP_RECTDESTINATION | NativeMethods.DWM_TNP_VISIBLE,
            rcDestination = destination,
            fVisible = true
        };
        if (source is { } sourceRect)
        {
            props.dwFlags |= NativeMethods.DWM_TNP_RECTSOURCE;
            props.rcSource = sourceRect;
        }
        int updateHr = NativeMethods.DwmUpdateThumbnailProperties(_thumbnail.Handle, ref props);
        if (updateHr == 0)
        {
            _hasAppliedState = true;
            _lastVisible = true;
            _lastDestination = destination;
            _lastSource = source;
            _cropPreviewApplied = preview;
            _cropUpdateFailed = false;
        }
        else if (preview || crop != null || restoringFullSource || _cropUpdateFailed)
        {
            ReportCropUpdateFailure();
            HideThumbnail();
        }
    }

    private void ReportCropUpdateFailure()
    {
        if (!_cropUpdateFailed)
            Trace.TraceWarning("Could not update a cropped thumbnail; the update will be retried.");
        _cropUpdateFailed = true;
    }

    private void HideThumbnail()
    {
        _cropPreviewApplied = false;
        if (_hasAppliedState && !_lastVisible)
            return;

        var hide = new NativeMethods.DWM_THUMBNAIL_PROPERTIES
        {
            dwFlags = NativeMethods.DWM_TNP_VISIBLE,
            fVisible = false
        };
        if (NativeMethods.DwmUpdateThumbnailProperties(_thumbnail.Handle, ref hide) == 0)
        {
            _hasAppliedState = true;
            _lastVisible = false;
        }
    }

    /// <summary>
    /// Returns false (and auto-clears) if the source window no longer exists.
    /// </summary>
    internal bool CheckValid()
    {
        if (SourceHwnd == IntPtr.Zero) return true;
        if (!NativeMethods.IsWindow(SourceHwnd))
        {
            Clear();
            return false;
        }
        return true;
    }

    internal bool IsSourceWindowValid(TaskbarWindowOrder windows) =>
        Binding is ThumbnailBinding binding && binding.IsObservedCurrent(windows) && IsNativeSourceValid();

    private bool IsNativeSourceValid() =>
        NativeMethods.IsWindow(SourceHwnd) && Identity?.IsSameLiveProcessAndClass(SourceHwnd) == true;

    internal void UpdateSourceTitle(string title)
    {
        SourceTitle = title;
    }

    internal void UpdateIdentity(WindowIdentity identity)
    {
        Identity = identity;
    }

    private IntPtr AcquireThumbnail(IntPtr sourceHwnd)
    {
        if (_host.Hwnd == IntPtr.Zero || sourceHwnd == IntPtr.Zero)
            return IntPtr.Zero;

        int hr = NativeMethods.DwmRegisterThumbnail(_ownerHwnd, sourceHwnd, out IntPtr id);
        return hr >= 0 ? id : IntPtr.Zero;
    }

    private void ResetSourceInfo()
    {
        Binding = null;
        SourceTitle = string.Empty;
        SourceProcessName = string.Empty;
        Identity = null;
        Intent = null;
    }

    private static bool RectEquals(NativeMethods.RECT a, NativeMethods.RECT b) =>
        a.Left == b.Left &&
        a.Top == b.Top &&
        a.Right == b.Right &&
        a.Bottom == b.Bottom;
}
