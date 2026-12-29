using System;
using System.ComponentModel;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Media.Effects;

namespace WBToolbox.Native.UI
{
    internal sealed class MiniWindow : Window
    {
        private const double Inset = 6;
        internal const double WindowSize = MiniIcon.Size + Inset * 2;
        internal event Action DragFinished;

        private readonly Action restoreAction;
        private readonly FrameworkElement transitionLayer;
        private readonly Image icon;
        private Point dragPointerOrigin;
        private Point dragWindowOrigin;
        private bool pointerPressed;
        private bool dragging;
        private bool restoreStarted;
        private bool interactive = true;
        private bool allowClose;

        internal MiniWindow(Action restoreAction, MainWindow.ModuleInfo module)
        {
            this.restoreAction = restoreAction;
            string caption = module == null ? "WB Toolbox" : module.Caption;
            Title = module == null ? "WB Toolbox Mini" : caption + " · 悬浮图标";
            Width = WindowSize;
            Height = WindowSize;
            MinWidth = WindowSize;
            MinHeight = WindowSize;
            MaxWidth = WindowSize;
            MaxHeight = WindowSize;
            WindowStyle = WindowStyle.None;
            ResizeMode = ResizeMode.NoResize;
            AllowsTransparency = true;
            ShowInTaskbar = false;
            Topmost = true;
            Background = Brushes.Transparent;
            UseLayoutRounding = true;
            SnapsToDevicePixels = true;

            var layout = new Grid { Width = MiniIcon.Size, Height = MiniIcon.Size };
            var shadow = new System.Windows.Shapes.Path
            {
                Data = MiniIcon.Outline, Fill = Brushes.Black, IsHitTestVisible = false,
                Effect = new DropShadowEffect
                {
                    BlurRadius = 5, ShadowDepth = 1.5, Direction = 270,
                    Opacity = 0.18, Color = Color.FromRgb(16, 46, 84)
                }
            };
            layout.Children.Add(shadow);

            Button restore = new Button();
            restore.Padding = new Thickness(0);
            restore.Background = Brushes.Transparent;
            restore.BorderThickness = new Thickness(0);
            restore.Cursor = Cursors.Hand;
            restore.ToolTip = "拖动图标，单击恢复 " + caption;
            AutomationProperties.SetName(restore, "恢复 " + caption);
            AutomationProperties.SetHelpText(restore, "按住鼠标拖动位置，单击恢复" + caption);
            restore.FocusVisualStyle = null;
            restore.Template = CreateTransparentButtonTemplate();
            var face = new Grid { Width = MiniIcon.Size, Height = MiniIcon.Size };
            icon = MiniIcon.Artwork(module);
            face.Children.Add(icon);
            if (module != null) face.Children.Add(MiniIcon.Badge(module.Glyph));
            restore.Content = face;
            restore.Click += delegate { Restore(); };
            layout.Children.Add(restore);
            if (module == null) AddShine(face);
            transitionLayer = layout;
            layout.Margin = new Thickness(Inset);
            Content = transitionLayer;
            PreviewMouseLeftButtonDown += HandlePointerDown;
            PreviewMouseMove += HandlePointerMove;
            PreviewMouseLeftButtonUp += HandlePointerUp;
            LostMouseCapture += delegate
            {
                pointerPressed = false;
                dragging = false;
            };
            Closing += HandleClosing;
            Loaded += delegate { restore.Focus(); };
        }

        private static void AddShine(Grid layout)
        {
            layout.Clip = MiniIcon.Outline;
            Border shine = new Border();
            shine.Width = 24;
            shine.HorizontalAlignment = HorizontalAlignment.Left;
            shine.IsHitTestVisible = false;
            TransformGroup shineTransforms = new TransformGroup();
            shineTransforms.Children.Add(new SkewTransform(-18, 0));
            TranslateTransform shineTranslate = new TranslateTransform(-32, 0);
            shineTransforms.Children.Add(shineTranslate);
            shine.RenderTransform = shineTransforms;
            shine.Background = new LinearGradientBrush(
                Color.FromArgb(0, 255, 255, 255),
                Color.FromArgb(75, 255, 255, 255),
                0);
            layout.Children.Add(shine);
            layout.MouseEnter += delegate
            {
                DoubleAnimation sweep = new DoubleAnimation(-32, 108, TimeSpan.FromMilliseconds(480));
                sweep.EasingFunction = new SineEase { EasingMode = EasingMode.EaseInOut };
                Motion.LimitFrameRate(sweep);
                shineTranslate.BeginAnimation(TranslateTransform.XProperty, sweep);
            };
        }

        internal void Restore()
        {
            if (restoreStarted || !interactive)
            {
                return;
            }

            restoreStarted = true;
            IsHitTestVisible = false;
            restoreAction();
            Motion.BlurImageOut(icon);
            Motion.FadeScaleOut(transitionLayer, 0.82, delegate { CloseImmediately(); });
        }

        internal void SetInteractive(bool interactive)
        {
            this.interactive = interactive;
            if (!restoreStarted)
            {
                IsHitTestVisible = interactive;
            }
        }

        internal void CloseImmediately()
        {
            if (allowClose)
            {
                return;
            }
            allowClose = true;
            Close();
        }

        private void HandleClosing(object sender, CancelEventArgs args)
        {
            if (allowClose)
            {
                return;
            }

            args.Cancel = true;
            if (interactive)
            {
                Restore();
            }
        }

        private static ControlTemplate CreateTransparentButtonTemplate()
        {
            ControlTemplate template = new ControlTemplate(typeof(Button));
            FrameworkElementFactory presenter = new FrameworkElementFactory(typeof(ContentPresenter));
            presenter.SetValue(HorizontalAlignmentProperty, HorizontalAlignment.Stretch);
            presenter.SetValue(VerticalAlignmentProperty, VerticalAlignment.Stretch);
            template.VisualTree = presenter;
            return template;
        }

        private void HandlePointerDown(object sender, MouseButtonEventArgs args)
        {
            if (restoreStarted || args.ChangedButton != MouseButton.Left)
            {
                return;
            }

            pointerPressed = true;
            dragging = false;
            dragPointerOrigin = GetScreenPoint(args.GetPosition(this));
            dragWindowOrigin = new Point(Left, Top);
            CaptureMouse();
            args.Handled = true;
        }

        private void HandlePointerMove(object sender, MouseEventArgs args)
        {
            if (!pointerPressed || restoreStarted)
            {
                return;
            }
            if (args.LeftButton != MouseButtonState.Pressed)
            {
                ReleasePointer();
                return;
            }

            Point current = GetScreenPoint(args.GetPosition(this));
            Vector delta = current - dragPointerOrigin;
            if (!dragging)
            {
                if (Math.Abs(delta.X) < SystemParameters.MinimumHorizontalDragDistance &&
                    Math.Abs(delta.Y) < SystemParameters.MinimumVerticalDragDistance)
                {
                    return;
                }
                dragging = true;
            }

            MoveByDragDelta(delta);
            args.Handled = true;
        }

        internal void MoveByDragDelta(Vector delta)
        {
            Point origin = pointerPressed ? dragWindowOrigin : new Point(Left, Top);
            Point position = ClampToVirtualScreen(new Point(
                origin.X + delta.X,
                origin.Y + delta.Y));
            Left = position.X;
            Top = position.Y;
        }

        private void HandlePointerUp(object sender, MouseButtonEventArgs args)
        {
            if (!pointerPressed || args.ChangedButton != MouseButton.Left)
            {
                return;
            }

            bool shouldRestore = !dragging;
            ReleasePointer();
            args.Handled = true;
            if (shouldRestore)
            {
                Restore();
            }
        }

        private void ReleasePointer()
        {
            bool moved = dragging;
            pointerPressed = false;
            dragging = false;
            if (IsMouseCaptured)
            {
                ReleaseMouseCapture();
            }
            if (moved && !restoreStarted && DragFinished != null) DragFinished();
        }

        private Point GetScreenPoint(Point pointInWindow)
        {
            Point devicePoint = PointToScreen(pointInWindow);
            PresentationSource source = PresentationSource.FromVisual(this);
            if (source != null && source.CompositionTarget != null)
            {
                return source.CompositionTarget.TransformFromDevice.Transform(devicePoint);
            }
            return devicePoint;
        }

        private Point ClampToVirtualScreen(Point desired)
        {
            double maximumLeft = SystemParameters.VirtualScreenLeft + SystemParameters.VirtualScreenWidth - ActualWidth;
            double maximumTop = SystemParameters.VirtualScreenTop + SystemParameters.VirtualScreenHeight - ActualHeight;
            return new Point(
                Math.Min(Math.Max(SystemParameters.VirtualScreenLeft, desired.X), maximumLeft),
                Math.Min(Math.Max(SystemParameters.VirtualScreenTop, desired.Y), maximumTop));
        }
    }
}
