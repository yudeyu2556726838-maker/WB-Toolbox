using System;
using System.IO;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using Microsoft.Win32;
using WBToolbox.Native.Diagnostics;
using WBToolbox.Native.Services;

namespace WBToolbox.Native.UI
{
    internal sealed partial class MainWindow
    {
        // The window and its popup surfaces share tracks, but other windows
        // must keep animating when this one is hidden, docked or minimized.
        private readonly ResourceDictionary skyResources = new ResourceDictionary();
        private DispatcherTimer backgroundVideoRetryTimer;
        private int backgroundVideoFailureCount;
        private bool videoFallbackVisible;

        private void SelectCustomBackground(object sender, RoutedEventArgs args)
        {
            OpenFileDialog dialog = new OpenFileDialog
            {
                Title = "选择 WB Toolbox 背景",
                Filter = "图片文件|*.jpg;*.jpeg;*.png;*.bmp;*.gif|所有文件|*.*"
            };
            if (dialog.ShowDialog(this) != true) return;

            try
            {
                BitmapImage image = null;
                string imported = settingsStore.ImportBackground(dialog.FileName,
                    staged => image = EmbeddedAssets.LoadFile(staged));
                settings.BackgroundMode = AppSettings.BackgroundCustomImage;
                settings.CustomBackgroundPath = imported;
                settings.CustomBackgroundIsVideo = false;
                ApplyBackgroundToWindows(image);
            }
            catch (Exception error)
            {
                CrashLogger.Log(error);
                appearanceStatus.Text = "背景应用失败 · " + error.Message;
            }
        }

        private async void SelectCustomVideoBackground(object sender, RoutedEventArgs args)
        {
            if (toolbox.backgroundVideoImporting) return;
            OpenFileDialog dialog = new OpenFileDialog
            {
                Title = "选择 WB Toolbox 视频背景",
                Filter = "视频文件|*.mp4;*.wmv;*.avi;*.mov;*.m4v|所有文件|*.*"
            };
            if (dialog.ShowDialog(this) != true) return;
            string selectedVideoPath = dialog.FileName;

            Rect initialRegion = settings.BackgroundMode == AppSettings.BackgroundCustomVideo
                ? GetSavedVideoCrop()
                : new Rect(0, 0, 1, 1);
            VideoCropWindow cropWindow = new VideoCropWindow(selectedVideoPath, initialRegion)
            {
                Owner = this
            };
            backgroundVideo.SetPlaying(false);
            bool? accepted;
            try
            {
                accepted = cropWindow.ShowDialog();
            }
            finally
            {
                UpdateBackgroundVideoPlayback();
            }
            if (accepted != true) return;

            toolbox.backgroundVideoImporting = true;
            foreach (MainWindow window in AllWindows()) window.UpdateBackgroundSelectionButtons();
            VideoOptimizationResult preparedVideo = null;
            Exception optimizationError = null;
            try
            {
                if (footerStatus != null) footerStatus.Text = "正在分析并优化视频背景…";
                try
                {
                    preparedVideo = await VideoBackgroundOptimizer.PrepareAsync(selectedVideoPath);
                }
                catch (Exception error)
                {
                    optimizationError = error;
                    CrashLogger.Log(error);
                    preparedVideo = new VideoOptimizationResult(selectedVideoPath, false);
                }
                if (toolbox.closed) return;
                if (!closed && footerStatus != null)
                    footerStatus.Text = preparedVideo.Optimized
                        ? "视频已优化至流畅背景规格，正在保存…"
                        : "正在导入视频背景…";
                // The managed file can be locked by any open window, including
                // one minimized to the taskbar. Release every reader first.
                foreach (MainWindow window in AllWindows())
                {
                    window.StopBackgroundVideoRecovery();
                    window.backgroundVideo.SetPlaying(false);
                    window.backgroundVideo.CloseMedia();
                }
                string imported = await Task.Run(delegate
                {
                    return settingsStore.ImportVideoBackground(preparedVideo.Path);
                });
                if (toolbox.closed) return;
                Rect crop = VideoCropGeometry.Normalize(cropWindow.SelectedRegion);
                settings.BackgroundMode = AppSettings.BackgroundCustomVideo;
                settings.CustomBackgroundPath = imported;
                settings.CustomBackgroundIsVideo = true;
                settings.VideoCropX = crop.X;
                settings.VideoCropY = crop.Y;
                settings.VideoCropWidth = crop.Width;
                settings.VideoCropHeight = crop.Height;
                ApplyBackgroundToWindows(SafeLoadAsset(DefaultBackgroundResource));
                if (!closed && footerStatus != null)
                {
                    if (preparedVideo.Optimized)
                        footerStatus.Text = "视频背景已优化为 720p / 30 FPS 并应用";
                    else if (optimizationError != null)
                        footerStatus.Text = "系统优化不可用，已使用原视频";
                    else
                        footerStatus.Text = "视频背景已应用，无需重新编码";
                }
            }
            catch (Exception error)
            {
                CrashLogger.Log(error);
                if (!toolbox.closed && settings.BackgroundMode == AppSettings.BackgroundCustomVideo &&
                    !string.IsNullOrWhiteSpace(settings.CustomBackgroundPath) &&
                    File.Exists(settings.CustomBackgroundPath))
                {
                    BitmapImage fallback = SafeLoadAsset(DefaultBackgroundResource);
                    foreach (MainWindow window in AllWindows()) window.SetBackgroundSource(fallback);
                }
                if (!closed && appearanceStatus != null)
                    appearanceStatus.Text = "视频背景应用失败 · " + error.Message;
            }
            finally
            {
                if (preparedVideo != null && preparedVideo.Optimized)
                    VideoBackgroundOptimizer.DeleteTemporaryFile(preparedVideo.Path);
                toolbox.backgroundVideoImporting = false;
                if (!toolbox.closed)
                    foreach (MainWindow window in AllWindows()) window.UpdateBackgroundSelectionButtons();
            }
        }

        private void ResetCustomBackground(object sender, RoutedEventArgs args)
        {
            settings.BackgroundMode = AppSettings.BackgroundPlain;
            settings.CustomBackgroundPath = null;
            settings.CustomBackgroundIsVideo = false;
            settings.VideoCropX = 0;
            settings.VideoCropY = 0;
            settings.VideoCropWidth = 1;
            settings.VideoCropHeight = 1;
            ApplyBackgroundToWindows(null);
        }

        private void SelectBuiltInBackgroundSkin(object sender, RoutedEventArgs args)
        {
            settings.BackgroundMode = AppSettings.BackgroundBuiltInSkin;
            settings.CustomBackgroundPath = null;
            settings.CustomBackgroundIsVideo = false;
            ApplyBackgroundToWindows(SafeLoadAsset(DefaultBackgroundResource));
        }

        private void ApplyBackgroundToWindows(BitmapImage image)
        {
            // Imported images are frozen and can be reused without decoding
            // the full resolution file for each new module.
            ApplyThemePalette();
            foreach (MainWindow window in AllWindows()) window.SetBackgroundSource(image);
            toolbox.SaveSettingsQuietly();
        }

        private void SetBackgroundSource(BitmapImage image, bool waitForImport = false)
        {
            StopBackgroundVideoRecovery();
            backgroundVideo.CloseMedia();
            videoFallbackVisible = settings.BackgroundMode == AppSettings.BackgroundCustomVideo;
            backgroundImage.Source = videoFallbackVisible && image == null
                ? SafeLoadAsset(DefaultBackgroundResource) : image;
            if (videoFallbackVisible && !waitForImport)
            {
                try
                {
                    backgroundVideo.Open(settings.CustomBackgroundPath, GetSavedVideoCrop());
                }
                catch (Exception error)
                {
                    HandleBackgroundVideoFailed(backgroundVideo, new VideoPlaybackFailedEventArgs(error));
                    return;
                }
            }
            UpdateBackgroundLayerVisibility();
            UpdateBackgroundOpacity();
            UpdateBackgroundVideoPlayback();
            if (appearanceStatus != null) appearanceStatus.Text = GetBackgroundStatusText();
            UpdateBackgroundSelectionButtons();
        }

        private void ApplySavedBackground()
        {
            Resources.MergedDictionaries.Add(skyResources);
            if (IsDetached)
            {
                SetBackgroundSource(toolbox.backgroundImage.Source as BitmapImage, toolbox.backgroundVideoImporting);
                return;
            }
            BitmapImage image = null;
            try
            {
                if (settings.BackgroundMode == AppSettings.BackgroundBuiltInSkin)
                {
                    image = SafeLoadAsset(DefaultBackgroundResource);
                }
                else if (settings.BackgroundMode == AppSettings.BackgroundCustomVideo)
                {
                    if (string.IsNullOrWhiteSpace(settings.CustomBackgroundPath) ||
                        !File.Exists(settings.CustomBackgroundPath))
                        throw new FileNotFoundException("未找到已保存的视频背景");
                }
                else if (settings.BackgroundMode == AppSettings.BackgroundCustomImage)
                {
                    if (string.IsNullOrWhiteSpace(settings.CustomBackgroundPath) ||
                        !File.Exists(settings.CustomBackgroundPath))
                        throw new FileNotFoundException("未找到已保存的图片背景");
                    image = EmbeddedAssets.LoadFile(settings.CustomBackgroundPath);
                }
            }
            catch (Exception error)
            {
                CrashLogger.Log(error);
                settings.BackgroundMode = AppSettings.BackgroundPlain;
                settings.CustomBackgroundPath = null;
                settings.CustomBackgroundIsVideo = false;
                ApplyThemePalette();
            }
            SetBackgroundSource(image);
        }

        private void UpdateBackgroundOpacity()
        {
            bool image = settings.BackgroundMode == AppSettings.BackgroundBuiltInSkin ||
                settings.BackgroundMode == AppSettings.BackgroundCustomImage ||
                videoFallbackVisible;
            bool video = settings.BackgroundMode == AppSettings.BackgroundCustomVideo;
            backgroundImage.Opacity = image ? (settings.DarkTheme ? 0.90 : 0.95) : 0;
            if (backgroundVideo != null)
            {
                backgroundVideo.Opacity = video && !videoFallbackVisible
                    ? (settings.DarkTheme ? 0.90 : 0.95)
                    : (video && videoFallbackVisible ? 0.01 : 0);
            }
        }

        private Rect GetSavedVideoCrop()
        {
            return VideoCropGeometry.Normalize(new Rect(
                settings.VideoCropX,
                settings.VideoCropY,
                settings.VideoCropWidth,
                settings.VideoCropHeight));
        }

        private string GetBackgroundStatusText()
        {
            if (settings.BackgroundMode == AppSettings.BackgroundBuiltInSkin)
                return "内置皮肤 · 天空少女。";
            if (settings.BackgroundMode == AppSettings.BackgroundCustomImage)
                return "正在使用本地图片背景。";
            if (settings.BackgroundMode == AppSettings.BackgroundCustomVideo)
                return "正在使用本地视频背景 · 静音循环 · 已保存显示区域。";
            return settings.DarkTheme
                ? "默认纯色背景 · 深色模式为深蓝灰。"
                : "默认纯色背景 · 浅色模式为白色。";
        }

        private void HandleBackgroundVideoFailed(object sender, VideoPlaybackFailedEventArgs args)
        {
            CrashLogger.Log(args.Error);
            if (settings.BackgroundMode != AppSettings.BackgroundCustomVideo ||
                string.IsNullOrWhiteSpace(settings.CustomBackgroundPath)) return;
            backgroundVideo.CloseMedia();
            videoFallbackVisible = true;
            backgroundImage.Source = SafeLoadAsset(DefaultBackgroundResource);
            UpdateBackgroundLayerVisibility();
            UpdateBackgroundOpacity();
            UpdateBackgroundSelectionButtons();
            bool retryScheduled = ScheduleBackgroundVideoRecovery();
            if (appearanceStatus != null)
                appearanceStatus.Text = retryScheduled
                    ? "视频解码暂时中断，正在自动恢复。"
                    : "视频解码失败，背景设置仍已保留。";
            if (footerStatus != null)
                footerStatus.Text = retryScheduled
                    ? "视频背景暂时使用静态皮肤，设置已保留"
                    : "视频背景暂不可用，可稍后重新切换";
        }

        private void HandleBackgroundVideoReady(object sender, EventArgs args)
        {
            backgroundVideoFailureCount = 0;
            StopBackgroundVideoRecovery();
            if (!videoFallbackVisible) return;
            videoFallbackVisible = false;
            backgroundImage.Source = null;
            UpdateBackgroundOpacity();
            if (appearanceStatus != null) appearanceStatus.Text = GetBackgroundStatusText();
            if (footerStatus != null) footerStatus.Text = "视频背景已恢复";
        }

        private bool ScheduleBackgroundVideoRecovery()
        {
            if (closed || settings.BackgroundMode != AppSettings.BackgroundCustomVideo ||
                string.IsNullOrWhiteSpace(settings.CustomBackgroundPath) ||
                !File.Exists(settings.CustomBackgroundPath)) return false;
            backgroundVideoFailureCount++;
            if (backgroundVideoFailureCount > 2) return false;
            if (backgroundVideoRetryTimer == null)
            {
                backgroundVideoRetryTimer = new DispatcherTimer(
                    DispatcherPriority.Background, Dispatcher);
                backgroundVideoRetryTimer.Tick += RetryBackgroundVideo;
            }
            backgroundVideoRetryTimer.Stop();
            backgroundVideoRetryTimer.Interval = TimeSpan.FromMilliseconds(
                backgroundVideoFailureCount == 1 ? 1500 : 5000);
            backgroundVideoRetryTimer.Start();
            return true;
        }

        private void RetryBackgroundVideo(object sender, EventArgs args)
        {
            backgroundVideoRetryTimer.Stop();
            if (closed || settings.BackgroundMode != AppSettings.BackgroundCustomVideo ||
                string.IsNullOrWhiteSpace(settings.CustomBackgroundPath) ||
                !File.Exists(settings.CustomBackgroundPath)) return;
            try
            {
                backgroundVideo.Open(settings.CustomBackgroundPath, GetSavedVideoCrop());
                UpdateBackgroundVideoPlayback();
            }
            catch (Exception error)
            {
                CrashLogger.Log(error);
                ScheduleBackgroundVideoRecovery();
            }
        }

        private void StopBackgroundVideoRecovery()
        {
            if (backgroundVideoRetryTimer != null) backgroundVideoRetryTimer.Stop();
            backgroundVideoFailureCount = 0;
        }

        private void UpdateBackgroundVideoPlayback()
        {
            if (backgroundVideo == null) return;
            bool shouldPlay = settings.BackgroundMode == AppSettings.BackgroundCustomVideo &&
                (!toolbox.backgroundVideoImporting || backgroundVideo.HasVideo) &&
                !closed && loaded && IsVisible && WindowState != WindowState.Minimized &&
                !miniTransitioning && !interactiveResize && !backgroundVideoDockPaused;
            backgroundVideo.SetPlaying(shouldPlay);
        }

        private void UpdateBackgroundLayerVisibility()
        {
            bool decorated = settings.BackgroundMode != AppSettings.BackgroundPlain;
            if (backgroundTint != null)
                backgroundTint.Visibility = decorated ? Visibility.Visible : Visibility.Collapsed;
            if (backgroundAmbient != null)
            {
                bool sky = settings.BackgroundMode == AppSettings.BackgroundBuiltInSkin;
                if (sky && !skyResources.Contains(SkyBubbles.ResourceKey))
                    skyResources[SkyBubbles.ResourceKey] = skyBubbles;
                else if (!sky)
                    skyResources.Remove(SkyBubbles.ResourceKey);
                skyBubbles.SetRunning(sky && !closed && (!loaded || IsVisible) &&
                    !interactiveResize && !backgroundVideoDockPaused &&
                    WindowState != WindowState.Minimized && !miniTransitioning && miniWindow == null);
                // The sky layer replaces the four bobbing circles, not the stars.
                for (int i = 0; i < 4; i++)
                    ((Canvas)backgroundAmbient).Children[i].Visibility = sky ? Visibility.Collapsed : Visibility.Visible;
                backgroundAmbient.Visibility = Visibility.Visible;
                backgroundAmbient.Opacity = decorated
                    ? (settings.DarkTheme ? 0.52 : 0.66)
                    : (settings.DarkTheme ? 0.30 : 0.48);
            }
        }

        private void UpdateBackgroundSelectionButtons()
        {
            SetBackgroundButtonState(
                plainBackgroundButton,
                settings.BackgroundMode == AppSettings.BackgroundPlain);
            SetBackgroundButtonState(
                builtInSkinButton,
                settings.BackgroundMode == AppSettings.BackgroundBuiltInSkin);
            SetBackgroundButtonState(
                customImageBackgroundButton,
                settings.BackgroundMode == AppSettings.BackgroundCustomImage);
            SetBackgroundButtonState(
                customVideoBackgroundButton,
                settings.BackgroundMode == AppSettings.BackgroundCustomVideo);
        }

        private void SetBackgroundButtonState(Button button, bool selected)
        {
            if (button == null) return;
            button.IsEnabled = !toolbox.backgroundVideoImporting;
            button.SetResourceReference(
                Control.BackgroundProperty,
                selected ? UiFactory.AccentSoftBrush : UiFactory.SurfaceRaisedBrush);
        }
    }
}
