using System;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;

namespace WBToolbox.Native.UI
{
    internal sealed class VideoPlaybackFailedEventArgs : EventArgs
    {
        internal VideoPlaybackFailedEventArgs(Exception error)
        {
            Error = error;
        }

        internal Exception Error { get; private set; }
    }

    internal static class VideoCropGeometry
    {
        internal const double MinimumRegionSize = 0.15;

        internal static Rect Normalize(Rect region)
        {
            double x = IsFinite(region.X) ? region.X : 0;
            double y = IsFinite(region.Y) ? region.Y : 0;
            double width = IsFinite(region.Width) ? region.Width : 1;
            double height = IsFinite(region.Height) ? region.Height : 1;
            x = Math.Max(0, Math.Min(1 - MinimumRegionSize, x));
            y = Math.Max(0, Math.Min(1 - MinimumRegionSize, y));
            width = Math.Max(MinimumRegionSize, Math.Min(1 - x, width));
            height = Math.Max(MinimumRegionSize, Math.Min(1 - y, height));
            return new Rect(x, y, width, height);
        }

        internal static Rect CalculateMediaBounds(Size viewport, Size source, Rect region)
        {
            if (viewport.Width <= 0 || viewport.Height <= 0 ||
                source.Width <= 0 || source.Height <= 0)
            {
                return Rect.Empty;
            }

            Rect crop = Normalize(region);
            double cropWidth = source.Width * crop.Width;
            double cropHeight = source.Height * crop.Height;
            double scale = Math.Max(viewport.Width / cropWidth, viewport.Height / cropHeight);
            double mediaWidth = source.Width * scale;
            double mediaHeight = source.Height * scale;
            double left = ((viewport.Width - (cropWidth * scale)) / 2) -
                (crop.X * source.Width * scale);
            double top = ((viewport.Height - (cropHeight * scale)) / 2) -
                (crop.Y * source.Height * scale);
            return new Rect(left, top, mediaWidth, mediaHeight);
        }

        private static bool IsFinite(double value)
        {
            return !double.IsNaN(value) && !double.IsInfinity(value);
        }
    }

    internal sealed class VideoBackgroundPresenter : Grid, IDisposable
    {
        private readonly VideoPlayback playback;
        private Rect cropRegion;
        private bool disposed;
        private bool attached;

        internal VideoBackgroundPresenter(VideoPlayback playback)
        {
            this.playback = playback;
            ClipToBounds = true;
            IsHitTestVisible = false;
            Visibility = Visibility.Collapsed;
        }

        internal event EventHandler<VideoPlaybackFailedEventArgs> PlaybackFailed;
        internal event EventHandler PlaybackReady;
        internal MediaPlayer ActivePlayer { get { return attached ? playback.Player : null; } }
        internal bool HasVideo { get { return ActivePlayer != null; } }
        internal bool UsesLoopFrameCover { get { return attached && playback.Cover != null; } }
        internal bool LoopFrameCoverReady { get { return UsesLoopFrameCover && playback.Ready; } }
        internal bool IsPlayingRequested { get; private set; }
        internal bool IsFrameCoverVisible { get; private set; }
        internal int CompletedLoopCount { get { return playback.CompletedLoops; } }

        internal void Open(string path, Rect region)
        {
            if (disposed) throw new ObjectDisposedException("VideoBackgroundPresenter");
            if (string.IsNullOrWhiteSpace(path)) throw new ArgumentException("视频路径不能为空", "path");
            CloseMedia();
            cropRegion = VideoCropGeometry.Normalize(region);
            Visibility = Visibility.Visible;
            attached = true;
            try { playback.Attach(this, new Uri(path, UriKind.Absolute)); }
            catch { CloseMedia(); throw; }
        }

        internal void SetPlaying(bool playing)
        {
            if (IsPlayingRequested == playing) return;
            IsPlayingRequested = playing;
            if (attached) playback.Refresh(this);
        }

        internal void CloseMedia()
        {
            if (!attached) return;
            attached = false;
            IsFrameCoverVisible = false;
            Visibility = Visibility.Collapsed;
            InvalidateVisual();
            playback.Detach(this);
        }

        internal void RenderFrame(bool covering)
        {
            IsFrameCoverVisible = UsesLoopFrameCover && (!IsPlayingRequested || covering);
            InvalidateVisual();
        }

        protected override void OnRender(DrawingContext context)
        {
            base.OnRender(context);
            if (!HasVideo || playback.SourceSize.IsEmpty) return;
            Rect bounds = VideoCropGeometry.CalculateMediaBounds(RenderSize, playback.SourceSize, cropRegion);
            if (bounds.IsEmpty) return;
            if (IsFrameCoverVisible) context.DrawImage(playback.Cover, bounds);
            else context.DrawVideo(ActivePlayer, bounds);
        }

        internal void NotifyReady()
        {
            if (attached && PlaybackReady != null) PlaybackReady(this, EventArgs.Empty);
        }

        internal void NotifyFailure(Exception error)
        {
            if (attached && PlaybackFailed != null) PlaybackFailed(this, new VideoPlaybackFailedEventArgs(error));
        }

        public void Dispose()
        {
            disposed = true;
            CloseMedia();
        }
    }
}
