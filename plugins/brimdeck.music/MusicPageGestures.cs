using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Documents;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Shapes;
using System.Windows.Threading;
using BrimDeck.Core;
using BrimDeck.DesktopContracts;
using BrimDeck.Native;
using Microsoft.Win32;
using MediaState = BrimDeck.Core.MediaState;

namespace BrimDeck.Music;

// Gestures over the expanded music page (MusicGestures, set on the settings' quick actions page). Dragging with the left button
// draws the pointer's trail on GestureLayer, with the action the drag would run beneath it, and runs that action on release. A
// press on a control (the transport, the seek bar, the source button) is the control's, not a drag; a press on the cover starts
// one, and the cover then does not bring the player forward. A two-finger touchpad swipe to either side, or a tilt of the mouse
// wheel, arrives as the horizontal wheel (WM_MOUSEHWHEEL) and runs its action once per swipe (HorizontalSwipe).
public sealed partial class MusicPlugin
{
    private sealed partial class MusicPageView
    {
        private readonly Canvas GestureLayer = new() { IsHitTestVisible = false, ClipToBounds = true };
        private Point? _dragPress;
        private bool _dragging;
        private Polyline? _dragTrail;
        private Border? _dragLabel;
        // A drag recognised as a volume drag adjusts the volume as it goes on, by how far the pointer moves along its axis from where it
        // was recognised; it then keeps to the volume until released, whatever its trail does. Player marks the player's own volume.
        private (bool Horizontal, int Sign, double From, float Start, IVolumeLevel Device, bool Player)? _volumeDrag;
        // The player had no audio session when this drag looked for one; it does not look again until the next drag.
        private bool _playerVolumeMissing;
        // Puts away the label a touchpad swipe on the player's volume shows.
        private DispatcherTimer? _volumeFlash;
        private int _gestureFadeVersion;
        // Lets go of a press the cover is showing, when a drag that began on it takes over.
        private Action? _releaseCoverPress;

        private void AttachMusicGestures()
        {
            // Without a background the page's empty parts would not take the press.
            MusicContent.Background = Brushes.Transparent;
            Children.Add(GestureLayer);
            MusicContent.PreviewMouseLeftButtonDown += (_, e) => BeginMusicDrag(e);
            MusicContent.PreviewMouseMove += (_, e) => MoveMusicDrag(e);
            MusicContent.PreviewMouseLeftButtonUp += (_, e) => EndMusicDrag(e);
            MusicContent.LostMouseCapture += (_, e) => { if (ReferenceEquals(e.OriginalSource, MusicContent)) CancelGesture(); };
        }

        private bool GesturesAllowed => !_owner._disposed && IsMusicPage && !_seeking && !_musicSplitDrag &&
            (_request.PageInputEnabled?.Invoke(this) ?? true);

        private void BeginMusicDrag(MouseButtonEventArgs e)
        {
            _dragPress = null;
            if (!GesturesAllowed || !MusicGestures.AnyDrag(Settings) || OnControl(e.OriginalSource as DependencyObject)) return;
            _dragPress = e.GetPosition(GestureLayer);
        }
        private bool OnControl(DependencyObject? node)
        {
            for (; node is not null && !ReferenceEquals(node, MusicContent); node = node is Visual ? VisualTreeHelper.GetParent(node) : LogicalTreeHelper.GetParent(node))
            {
                if (node is ButtonBase or RangeBase or Thumb or TextBoxBase or Hyperlink) return true;
                // Player / lyrics column split: resizing must not start a music gesture drag.
                if (ReferenceEquals(node, _musicSplitGrip)) return true;
            }
            return false;
        }

        private void MoveMusicDrag(MouseEventArgs e)
        {
            if (_dragPress is not { } start) return;
            if (!GesturesAllowed || e.LeftButton != MouseButtonState.Pressed) { CancelGesture(); return; }
            var point = e.GetPosition(GestureLayer);
            if (!_dragging)
            {
                if ((point - start).Length < MusicGestures.DragStart) return;
                _dragging = true;
                _releaseCoverPress?.Invoke();
                MusicContent.CaptureMouse();
                StartTrail(start);
            }
            TrackTrail(point);
            e.Handled = true;
        }

        private void TrackTrail(Point point)
        {
            if (_dragTrail is { } trail && (trail.Points.Count == 0 || (point - trail.Points[^1]).Length >= 2)) trail.Points.Add(point);
            if (_volumeDrag is null)
            {
                var direction = DragDirection(point);
                var action = MusicGestures.Drag(Settings, direction);
                int sign = MusicGestures.VolumeSign(direction, action);
                bool player = MusicGestures.IsPlayerVolume(action);
                if (sign != 0 && (!player || !_playerVolumeMissing) && CanRunGesture(action))
                {
                    IVolumeLevel? device = player ? _selected?.Owner is { } owner ? PlayerVolume.Open(owner) : null : SystemVolume.Open();
                    if (device is not null)
                    {
                        bool horizontal = direction is GestureDirection.Left or GestureDirection.Right;
                        _volumeDrag = (horizontal, sign, horizontal ? point.X : point.Y, device.Level, device, player);
                    }
                    else if (player) _playerVolumeMissing = true;
                }
            }
            if (_volumeDrag is { } volume)
            {
                double level = MusicGestures.VolumeLevel(volume.Start, volume.Sign, (volume.Horizontal ? point.X : point.Y) - volume.From);
                volume.Device.Level = (float)level;
                ShowDragLabel(VolumeLabel(volume.Player, level), true);
            }
            else ShowDragAction(point);
        }

        private void EndMusicDrag(MouseButtonEventArgs e)
        {
            if (_dragPress is null) return;
            _dragPress = null;
            if (!_dragging) return;
            FinishTrail(e.GetPosition(GestureLayer));
            e.Handled = true;
        }

        private void FinishTrail(Point point)
        {
            var direction = DragDirection(point);
            bool adjusted = _volumeDrag is not null;
            // Released after the trail is put away, so LostMouseCapture finds nothing left to do.
            EndTrail();
            MusicContent.ReleaseMouseCapture();
            // A volume drag has done its work while it moved.
            var action = MusicGestures.Drag(Settings, direction);
            if (!adjusted && GesturesAllowed && !MusicGestures.IsVolume(action)) RunGesture(action);
        }

        // The horizontal wheel: answers whether the panel took it.
        bool IDesktopNativeWheel.Wheel(int delta, bool horizontal)
        {
            var now = DateTimeOffset.UtcNow;
            if (!horizontal) { _swipe.Vertical(now); return false; }
            if (!GesturesAllowed || Settings.MusicSwipeLeft == MusicGestureAction.None && Settings.MusicSwipeRight == MusicGestureAction.None) return false;
            int step = _swipe.Feed(delta, now);
            if (step != 0) RunGesture(MusicGestures.Swipe(Settings, MusicGestures.Fingers(step, TouchpadReversed())));
            return true;
        }
        // The touchpad's "scrolling direction" (Settings › Bluetooth & devices › Touchpad), read when a swipe completes.
        private static bool TouchpadReversed()
        {
            try
            {
                using var key = Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\PrecisionTouchPad");
                return key?.GetValue("ScrollDirection") is int value ? value != 0 : true;
            }
            catch (Exception ex) when (ex is System.Security.SecurityException or UnauthorizedAccessException or System.IO.IOException) { return true; }
        }

        private bool CanRunGesture(MusicGestureAction action) => MusicGestures.IsSystemVolume(action) || _mediaTrack is { } track && action switch
        {
            MusicGestureAction.PlayerVolumeUp or MusicGestureAction.PlayerVolumeDown => _selected?.Owner is not null,
            MusicGestureAction.NextTrack => track.CanNext,
            MusicGestureAction.PreviousTrack => track.CanPrevious,
            MusicGestureAction.PlayPause => track.CanToggle,
            MusicGestureAction.NextPlayer => NeighbourSource(1) is not null,
            MusicGestureAction.PreviousPlayer => NeighbourSource(-1) is not null,
            _ => false
        };
        // The source after or before the current one in the source menu's order, going round from the last to the first; none while
        // only one plays.
        private string? NeighbourSource(int step)
        {
            var tracks = _owner.AvailableSessions().Select(source => source.Track).ToList();
            int at = _mediaTrack is { } track ? tracks.FindIndex(t => t.Id == track.Id) : -1;
            return at >= 0 && tracks.Count > 1 ? tracks[((at + step) % tracks.Count + tracks.Count) % tracks.Count].Id : null;
        }
        private void RunGesture(MusicGestureAction action)
        {
            if (!CanRunGesture(action)) return;
            if (MusicGestures.IsSystemVolume(action)) { VolumeKeys.Press(action == MusicGestureAction.VolumeUp, MusicGestures.VolumeSteps); return; }
            if (MusicGestures.IsPlayerVolume(action))
            {
                using var volume = _selected?.Owner is { } owner ? PlayerVolume.Open(owner) : null;
                if (volume is null) { FlashGestureLabel(PlayerVolumeMissing, false); return; }
                double level = MusicGestures.PlayerVolumeStepped(volume.Level, action);
                volume.Level = (float)level;
                FlashGestureLabel(VolumeLabel(true, level), true);
                return;
            }
            if (_mediaTrack is not { } track) return;
            switch (action)
            {
                case MusicGestureAction.NextTrack: _owner._context.Track(RunMediaCommand(track, MediaCommand.Next)); break;
                case MusicGestureAction.PreviousTrack: _owner._context.Track(RunMediaCommand(track, MediaCommand.Previous)); break;
                case MusicGestureAction.PlayPause: _owner._context.Track(RunMediaCommand(track, MediaCommand.PlayPause)); break;
                default: if (NeighbourSource(action == MusicGestureAction.NextPlayer ? 1 : -1) is { } source) _owner.SelectPlaybackSource(source); break;
            }
        }
        private static string VolumeLabel(bool player, double level) => player
            ? Loc.T($"播放器音量 {Math.Round(level * 100)}%", $"Player volume {Math.Round(level * 100)}%")
            : Loc.T($"音量 {Math.Round(level * 100)}%", $"Volume {Math.Round(level * 100)}%");
        // The player has no audio session to adjust, as before it plays for the first time.
        private static string PlayerVolumeMissing => Loc.T("播放器尚未输出声音", "The player has not played sound yet");
        private string GestureLabel(MusicGestureAction action) => !CanRunGesture(action) ? MusicSettingsForm.GestureName(MusicGestureAction.None)
            : MusicGestures.IsPlayerVolume(action) && _playerVolumeMissing ? PlayerVolumeMissing
            : action == MusicGestureAction.PlayPause ? _mediaTrack?.State == MediaState.Playing ? Loc.T("暂停", "Pause") : Loc.T("播放", "Play")
            : MusicSettingsForm.GestureName(action);

        private void StartTrail(Point start)
        {
            _volumeFlash?.Stop(); _playerVolumeMissing = false;
            _gestureFadeVersion++;
            GestureLayer.BeginAnimation(OpacityProperty, null);
            GestureLayer.Opacity = 1;
            GestureLayer.Children.Clear();
            _dragTrail = new Polyline { Stroke = Brush(Look.Primary), Opacity = .45, StrokeThickness = 4, StrokeLineJoin = PenLineJoin.Round,
                StrokeStartLineCap = PenLineCap.Round, StrokeEndLineCap = PenLineCap.Round };
            _dragTrail.Points.Add(start);
            _dragLabel = NewGestureLabel();
            GestureLayer.Children.Add(_dragTrail); GestureLayer.Children.Add(_dragLabel);
        }
        private Border NewGestureLabel() => new()
        {
            Child = new TextBlock { FontFamily = _request.PanelFont, FontSize = 12, TextWrapping = TextWrapping.NoWrap },
            Background = Brush(Look.Hex("popup")), BorderBrush = Brush(Look.Hex("popupBorder")),
            BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(8), Padding = new Thickness(8, 3, 8, 4)
        };
        // A touchpad swipe draws no trail: the player's new volume shows in the label alone, centred in the panel, for a moment.
        private void FlashGestureLabel(string words, bool runs)
        {
            if (_dragging) return;
            _gestureFadeVersion++;
            GestureLayer.BeginAnimation(OpacityProperty, null);
            GestureLayer.Opacity = 1;
            GestureLayer.Children.Clear();
            var label = NewGestureLabel();
            var text = (TextBlock)label.Child;
            text.Text = words; text.Foreground = Brush(runs ? Look.Primary : Look.Tertiary);
            label.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
            Canvas.SetLeft(label, Math.Max(4, (GestureLayer.ActualWidth - label.DesiredSize.Width) / 2));
            Canvas.SetTop(label, Math.Max(4, (GestureLayer.ActualHeight - label.DesiredSize.Height) / 2));
            GestureLayer.Children.Add(label);
            if (_volumeFlash is null)
            {
                _volumeFlash = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(900) };
                _volumeFlash.Tick += (_, _) => { _volumeFlash.Stop(); if (!_dragging) FadeGestureLayer(); };
            }
            _volumeFlash.Stop(); _volumeFlash.Start();
        }
        // The label sits centred under the trail, or above it when there is no room below, and inside the panel.
        // The trail as drawn, with the pointer's latest point, which the trail skips while it is under 2 DIPs from the last one.
        private GestureDirection DragDirection(Point pointer) => _dragTrail is { } trail
            ? MusicGestures.Direction([.. trail.Points.Select(p => (p.X, p.Y)), (pointer.X, pointer.Y)]) : GestureDirection.None;
        private void ShowDragAction(Point pointer)
        {
            var action = MusicGestures.Drag(Settings, DragDirection(pointer));
            ShowDragLabel(GestureLabel(action), CanRunGesture(action) && !(MusicGestures.IsPlayerVolume(action) && _playerVolumeMissing));
        }
        private void ShowDragLabel(string words, bool runs)
        {
            if (_dragTrail is not { } trail || _dragLabel is not { Child: TextBlock text } label) return;
            text.Text = words;
            text.Foreground = Brush(runs ? Look.Primary : Look.Tertiary);
            label.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
            var size = label.DesiredSize;
            double left = trail.Points.Min(p => p.X), right = trail.Points.Max(p => p.X), top = trail.Points.Min(p => p.Y), bottom = trail.Points.Max(p => p.Y);
            double width = GestureLayer.ActualWidth, height = GestureLayer.ActualHeight, gap = 10;
            double x = Math.Clamp((left + right - size.Width) / 2, 4, Math.Max(4, width - size.Width - 4));
            double y = bottom + gap + size.Height <= height - 4 ? bottom + gap : Math.Max(4, top - gap - size.Height);
            Canvas.SetLeft(label, x); Canvas.SetTop(label, y);
        }
        private void EndTrail()
        {
            _dragging = false; _dragTrail = null; _dragLabel = null;
            _volumeDrag?.Device.Dispose(); _volumeDrag = null;
            FadeGestureLayer();
        }
        private void CancelGesture(bool immediate = false)
        {
            _dragPress = null;
            _releaseCoverPress?.Invoke();
            if (_dragging) EndTrail();
            if (MusicContent.IsMouseCaptured) MusicContent.ReleaseMouseCapture();
            if (!immediate) return;
            _volumeFlash?.Stop();
            _gestureFadeVersion++;
            GestureLayer.BeginAnimation(OpacityProperty, null);
            GestureLayer.Opacity = 1;
            GestureLayer.Children.Clear();
        }
        private void FadeGestureLayer()
        {
            if (GestureLayer.Children.Count == 0) return;
            if (!Animates) { GestureLayer.Children.Clear(); return; }
            int version = ++_gestureFadeVersion;
            var fade = new DoubleAnimation(0, TimeSpan.FromMilliseconds(180)) { EasingFunction = MusicPageMotion.Out };
            fade.Completed += (_, _) => { if (version == _gestureFadeVersion && !_dragging) { GestureLayer.Children.Clear(); GestureLayer.BeginAnimation(OpacityProperty, null); GestureLayer.Opacity = 1; } };
            GestureLayer.BeginAnimation(OpacityProperty, fade);
        }
    }
}
