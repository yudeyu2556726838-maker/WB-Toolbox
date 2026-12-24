using System;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Threading;

namespace WBToolbox.Native.UI
{
    internal sealed partial class MainWindow
    {
        private const double PreferredCurrencyWindowHeight = 648;
        private const double PreferredTranslationWindowHeight = 610;
        private const double PreferredPricingWindowHeight = 708;

        private static double PreferredHeight(string key)
        {
            if (key == "pricing") return PreferredPricingWindowHeight;
            if (key == "translation") return PreferredTranslationWindowHeight;
            if (key == "calculator") return 540;
            if (key == "images") return 674;
            return PreferredCurrencyWindowHeight;
        }
        private const int WindowEnterSizeMove = 0x0231;
        private const int WindowExitSizeMove = 0x0232;

        private HwndSource mainWindowSource;
        private bool responsiveUpdatePending;
        private bool interactiveResize;
        private Size resizeStart;
        private bool userSized;

        private void HandleSourceInitialized(object sender, EventArgs args)
        {
            NativeWindowEffects.Apply(this, false);
            mainWindowSource = PresentationSource.FromVisual(this) as HwndSource;
            if (mainWindowSource != null)
            {
                mainWindowSource.AddHook(HandleWindowMessage);
            }
            Closed += delegate
            {
                if (mainWindowSource != null)
                {
                    mainWindowSource.RemoveHook(HandleWindowMessage);
                    mainWindowSource = null;
                }
            };
        }

        private IntPtr HandleWindowMessage(
            IntPtr windowHandle,
            int message,
            IntPtr wordParameter,
            IntPtr longParameter,
            ref bool handled)
        {
            if (message == WindowEnterSizeMove)
            {
                BeginInteractiveResize();
            }
            else if (message == WindowExitSizeMove)
            {
                EndInteractiveResize();
            }
            return IntPtr.Zero;
        }

        private void HandleSizeChanged(object sender, SizeChangedEventArgs args)
        {
            QueueResponsiveLayout();
        }

        private void QueueResponsiveLayout()
        {
            if (responsiveUpdatePending)
            {
                return;
            }
            responsiveUpdatePending = true;
            Dispatcher.BeginInvoke(DispatcherPriority.Render, new Action(delegate
            {
                responsiveUpdatePending = false;
                UpdateResponsiveLayout();
            }));
        }

        private void UpdateResponsiveLayout()
        {
            // Keep text at native DPI. Star rows reflow, then the page scrolls.
            if (brandCopy != null)
                brandCopy.Visibility = ActualWidth < 380 ? Visibility.Collapsed : Visibility.Visible;
        }

        private void BeginInteractiveResize()
        {
            if (interactiveResize || shellFrame == null)
            {
                return;
            }
            interactiveResize = true;
            resizeStart = RenderSize;
            if (edgeDock != null) edgeDock.Detach();
            Motion.PauseContinuousIn(shellFrame);
            UpdateBackgroundVideoPlayback();
            RenderOptions.SetBitmapScalingMode(backgroundImage, BitmapScalingMode.LowQuality);
            SetCardResizePerformanceMode(shellFrame, true);
        }

        private void AdjustWindowHeightForMode(string key)
        {
            if (WindowState != WindowState.Normal || miniTransitioning || userSized)
            {
                return;
            }

            bool wasDocked = edgeDock != null && edgeDock.Edge != DockEdge.None;
            if (wasDocked) edgeDock.Detach();
            double preferredHeight = PreferredHeight(key);
            double maximumHeight = Math.Max(MinHeight, SystemParameters.WorkArea.Height - 24);
            double targetHeight = Math.Min(preferredHeight, maximumHeight);
            double currentHeight = ActualHeight > 1 ? ActualHeight : Height;
            if (Math.Abs(currentHeight - targetHeight) > 0.5)
            {
                SetModeWindowHeight(targetHeight);
            }
            if (wasDocked) Dispatcher.BeginInvoke(DispatcherPriority.Loaded, new Action(delegate
            {
                if (!closed && edgeDock != null) edgeDock.AttachToNearestEdge();
            }));
        }

        private void SetModeWindowHeight(double targetHeight)
        {
            Rect workArea = SystemParameters.WorkArea;
            double clampedHeight = Math.Min(targetHeight, workArea.Height);
            double targetTop = Math.Min(Top, workArea.Bottom - clampedHeight);
            Top = Math.Max(workArea.Top, targetTop);
            Height = clampedHeight;
            QueueResponsiveLayout();
        }

        private void EndInteractiveResize()
        {
            if (!interactiveResize)
            {
                return;
            }
            interactiveResize = false;
            if (RenderSize != resizeStart) userSized = true;
            UpdateBackgroundVideoPlayback();
            RenderOptions.SetBitmapScalingMode(backgroundImage, BitmapScalingMode.HighQuality);
            SetCardResizePerformanceMode(shellFrame, false);
            if (IsVisible && !miniTransitioning)
            {
                Motion.ResumeContinuousIn(shellFrame);
                if (edgeDock != null) edgeDock.CompleteMove();
            }
            QueueResponsiveLayout();
        }

        private static bool HasOpenDropDown(DependencyObject root)
        {
            System.Windows.Controls.ComboBox combo = root as System.Windows.Controls.ComboBox;
            if (combo != null && combo.IsDropDownOpen) return true;
            for (int i = 0; i < VisualTreeHelper.GetChildrenCount(root); i++)
                if (HasOpenDropDown(VisualTreeHelper.GetChild(root, i))) return true;
            return false;
        }

        private static void SetCardResizePerformanceMode(DependencyObject root, bool enabled)
        {
            if (root == null)
            {
                return;
            }
            CardSurface card = root as CardSurface;
            if (card != null)
            {
                card.SetResizePerformanceMode(enabled);
            }
            int childCount = VisualTreeHelper.GetChildrenCount(root);
            for (int index = 0; index < childCount; index++)
            {
                SetCardResizePerformanceMode(VisualTreeHelper.GetChild(root, index), enabled);
            }
        }

        private void HandleDpiChanged(object sender, DpiChangedEventArgs args)
        {
            UpdateBackgroundCacheScale(args.NewDpi);
            QueueResponsiveLayout();
        }

        private void UpdateBackgroundCacheScale(DpiScale dpi)
        {
            if (backgroundCache == null)
            {
                return;
            }

            double scale = Math.Max(dpi.DpiScaleX, dpi.DpiScaleY);
            scale = Math.Max(1, Math.Min(3, scale));
            if (Math.Abs(backgroundCache.RenderAtScale - scale) >= 0.01)
            {
                backgroundCache.RenderAtScale = scale;
            }
        }
    }
}
