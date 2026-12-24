using System;
using System.Collections.Generic;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;

namespace WBToolbox.Native.UI
{
    // One playback clock per toolbox. Each presenter still owns its crop and pause state.
    internal sealed class VideoPlayback
    {
        private readonly HashSet<VideoBackgroundPresenter> clients = new HashSet<VideoBackgroundPresenter>();
        private readonly DispatcherTimer timer = new DispatcherTimer(DispatcherPriority.Render);
        private bool playing, covering;
        private int warmupTicks, coverTicks;
        private double resumePosition;
        internal MediaPlayer Player { get; private set; }
        internal BitmapSource Cover { get; private set; }
        internal Size SourceSize { get; private set; }
        internal bool Ready { get; private set; }
        internal int CompletedLoops { get; private set; }

        internal VideoPlayback()
        {
            timer.Interval = TimeSpan.FromMilliseconds(16);
            timer.Tick += Tick;
        }

        internal void Attach(VideoBackgroundPresenter client, Uri source)
        {
            if (Player != null && Player.Source != source)
                throw new InvalidOperationException("背景更换前需要先释放之前的视频");
            clients.Add(client);
            if (Player == null)
            {
                SourceSize = Size.Empty;
                CompletedLoops = 0;
                Player = new MediaPlayer { IsMuted = true, Volume = 0 };
                Player.MediaOpened += Opened;
                Player.MediaEnded += Ended;
                Player.MediaFailed += Failed;
                Player.Open(source);
            }
            Refresh(client);
            if (Ready) client.NotifyReady();
        }

        internal void Detach(VideoBackgroundPresenter client)
        {
            if (!clients.Remove(client)) return;
            if (clients.Count > 0)
            {
                UpdatePlayback();
                return;
            }
            timer.Stop();
            playing = covering = Ready = false;
            warmupTicks = coverTicks = 0;
            Cover = null;
            var player = Player;
            Player = null;
            if (player == null) return;
            player.MediaOpened -= Opened;
            player.MediaEnded -= Ended;
            player.MediaFailed -= Failed;
            player.Close();
        }

        private void UpdatePlayback()
        {
            if (Player == null) return;
            bool requested = false;
            foreach (var client in clients)
                if (client.IsPlayingRequested) { requested = true; break; }
            if (playing == requested) return;
            playing = requested;
            if (playing)
            {
                if (Ready) BeginCover(Player.Position.TotalMilliseconds);
                Player.Play();
                timer.Start();
            }
            else
            {
                timer.Stop();
                Player.Pause();
                covering = false;
            }
            RenderAll();
        }

        private void Opened(object sender, EventArgs args)
        {
            if (sender != Player) return;
            if (Player.NaturalVideoWidth <= 0 || Player.NaturalVideoHeight <= 0)
            {
                Fail(new InvalidOperationException("无法读取视频画面尺寸"));
                return;
            }
            SourceSize = new Size(Player.NaturalVideoWidth, Player.NaturalVideoHeight);
            RenderAll();
            if (playing) Player.Play();
        }

        private void Failed(object sender, ExceptionEventArgs args)
        {
            if (sender == Player) Fail(args.ErrorException ?? new InvalidOperationException("视频解码失败"));
        }

        private void Fail(Exception error)
        {
            timer.Stop();
            // A failure callback may detach its window immediately.
            foreach (var client in new List<VideoBackgroundPresenter>(clients))
                client.NotifyFailure(error);
        }

        private void BeginCover(double position)
        {
            covering = true;
            coverTicks = 0;
            resumePosition = position;
            timer.Start();
        }

        private void Ended(object sender, EventArgs args)
        {
            if (sender != Player || !playing) return;
            if (Ready) BeginCover(0);
            RenderAll();
            Player.Position = TimeSpan.Zero;
            Player.Play();
            CompletedLoops++;
        }

        private void Tick(object sender, EventArgs args)
        {
            if (Player == null || !playing || SourceSize.IsEmpty) return;
            double position;
            try { position = Player.Position.TotalMilliseconds; }
            catch (InvalidOperationException) { return; }
            if (!Ready)
            {
                // Wait for a fully decoded frame. Capture once, never per window or per loop.
                if (position < 8 || ++warmupTicks < 3) return;
                try { Cover = CaptureCover(); }
                catch (InvalidOperationException) { Cover = null; }
                Ready = true;
                RenderAll();
                foreach (var client in new List<VideoBackgroundPresenter>(clients)) client.NotifyReady();
            }
            if (covering && Math.Abs(position - resumePosition) >= 8 && ++coverTicks >= 2)
            {
                covering = false;
                RenderAll();
            }
            if (!covering) timer.Stop();
        }

        private BitmapSource CaptureCover()
        {
            double scale = Math.Min(1, 1920 / Math.Max(SourceSize.Width, SourceSize.Height));
            int width = Math.Max(1, (int)Math.Round(SourceSize.Width * scale));
            int height = Math.Max(1, (int)Math.Round(SourceSize.Height * scale));
            var visual = new DrawingVisual();
            using (var context = visual.RenderOpen())
                context.DrawVideo(Player, new Rect(0, 0, width, height));
            var frame = new RenderTargetBitmap(width, height, 96, 96, PixelFormats.Pbgra32);
            frame.Render(visual);
            frame.Freeze();
            return frame;
        }

        private void RenderAll()
        {
            foreach (var client in clients) client.RenderFrame(covering);
        }

        internal void Refresh(VideoBackgroundPresenter client)
        {
            UpdatePlayback();
            client.RenderFrame(covering);
        }
    }
}
