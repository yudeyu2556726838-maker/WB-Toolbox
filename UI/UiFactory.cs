using System;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Data;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Input;
using System.Windows.Shapes;

namespace WBToolbox.Native.UI
{
    internal enum AppIcon
    {
        Exchange,
        Languages,
        Calculator,
        Picture,
        PriceTag,
        Home,
        Settings,
        Pin,
        Minus,
        Close
    }

    // Share normalized bottom-to-top tracks across all glass surfaces.
    // Only the bubble drawing moves, not its parent or the text.
    internal sealed class SkyBubbles
    {
        internal const string ResourceKey = "WB.SkyBubbles";
        private static readonly double[] Durations = { 9, 11, 13, 15, 22, 26, 31, 34 };
        private readonly TranslateTransform[] tracks = new TranslateTransform[Durations.Length];
        private readonly AnimationClock[] rise = new AnimationClock[Durations.Length];
        private readonly AnimationClock[] fade = new AnimationClock[Durations.Length];
        private readonly DrawingImage bubble;
        internal bool Running { get; private set; }

        internal SkyBubbles()
        {
            var fill = new RadialGradientBrush();
            fill.GradientStops.Add(new GradientStop(Color.FromArgb(3, 209, 244, 255), 0));
            fill.GradientStops.Add(new GradientStop(Color.FromArgb(18, 141, 214, 255), 0.72));
            fill.GradientStops.Add(new GradientStop(Color.FromArgb(60, 211, 239, 255), 1));
            var rim = new LinearGradientBrush(Color.FromArgb(150, 255, 255, 255),
                Color.FromArgb(60, 100, 179, 240), 55);
            var art = new DrawingGroup();
            using (DrawingContext dc = art.Open())
            {
                dc.DrawEllipse(fill, new Pen(rim, 1.25), new Point(8, 8), 7.375, 7.375);
                dc.DrawEllipse(new SolidColorBrush(Color.FromArgb(178, 255, 255, 255)),
                    null, new Point(5.2, 4.6), 1.7, 1.1);
            }
            bubble = new DrawingImage(art);
            bubble.Freeze();
        }

        private static AnimationClock Loop(DoubleAnimationBase animation, double seconds, double phase)
        {
            animation.Duration = TimeSpan.FromSeconds(seconds);
            animation.BeginTime = TimeSpan.FromSeconds(-seconds * phase);
            animation.RepeatBehavior = RepeatBehavior.Forever;
            Motion.LimitFrameRate(animation);
            return (AnimationClock)animation.CreateClock(true);
        }

        internal void SetRunning(bool running)
        {
            if (Running == running) return;
            Running = running;
            for (int i = 0; i < tracks.Length; i++)
            {
                if (tracks[i] == null)
                {
                    double seconds = Durations[i];
                    double phase = (i * 0.381966 + 0.15) % 1;
                    rise[i] = Loop(new DoubleAnimation { From = 1, To = 0 }, seconds, phase);
                    var opacity = new DoubleAnimationUsingKeyFrames();
                    opacity.KeyFrames.Add(new LinearDoubleKeyFrame(0, KeyTime.FromPercent(0)));
                    opacity.KeyFrames.Add(new LinearDoubleKeyFrame(1, KeyTime.FromPercent(0.15)));
                    opacity.KeyFrames.Add(new LinearDoubleKeyFrame(1, KeyTime.FromPercent(0.79)));
                    opacity.KeyFrames.Add(new LinearDoubleKeyFrame(0, KeyTime.FromPercent(1)));
                    fade[i] = Loop(opacity, seconds, phase);
                    tracks[i] = new TranslateTransform();
                    tracks[i].ApplyAnimationClock(TranslateTransform.YProperty, rise[i]);
                }
                else if (running)
                {
                    rise[i].Controller.Resume();
                    fade[i].Controller.Resume();
                }
                else
                {
                    rise[i].Controller.Pause();
                    fade[i].Controller.Pause();
                }
            }
        }

        internal void Draw(DrawingContext dc, Size size, bool button, bool background)
        {
            double w = size.Width, h = size.Height;
            if (w < 23 || h < 23 || tracks[0] == null) return;
            if (background)
            {
                dc.PushOpacity(0.52);
                DrawOne(dc, w * 0.14, h, 36, 4);
                DrawOne(dc, w * 0.71, h, 50, 5);
                DrawOne(dc, w * 0.38, h, 28, 6);
                DrawOne(dc, w * 0.90, h, 42, 7);
                dc.Pop();
            }
            else if (button)
            {
                DrawOne(dc, w - 6.5, h, 5, 0);
                DrawOne(dc, 6.5, h, 3.5, 1);
            }
            else if (w >= 76 && h >= 38)
            {
                DrawOne(dc, w - 13, h, 10, h >= 155 ? 5 : 2);
                if (h >= 80)
                    DrawOne(dc, 15, h, 13, h >= 155 ? 6 : 3);
                if (h >= 155)
                {
                    DrawOne(dc, w * 0.78, h, 22, 7);
                    DrawOne(dc, w * 0.23, h, 18, 4);
                }
            }
        }

        private void DrawOne(DrawingContext dc, double x, double height, double diameter, int phase)
        {
            double inset = diameter / 2 + 3;
            double travel = height - 2 * inset;
            if (travel <= 0) return;
            dc.PushOpacity(0, fade[phase]);
            dc.PushTransform(new MatrixTransform(1, 0, 0, travel, x, inset));
            dc.PushTransform(tracks[phase]);
            double d = diameter / travel;
            dc.DrawImage(bubble, new Rect(-diameter / 2, -d / 2, diameter, d));
            dc.Pop();
            dc.Pop();
            dc.Pop();
        }
    }

    // The reflection is drawn between the glass fill and its child. Only the
    // brush moves; the layout, glyphs, caret and click targets stay in place.
    internal sealed class GlassBorder : Border
    {
        private RadialGradientBrush reflection;

        private static readonly DependencyProperty BubblesProperty = DependencyProperty.Register(
            "Bubbles", typeof(SkyBubbles), typeof(GlassBorder),
            new FrameworkPropertyMetadata(null, FrameworkPropertyMetadataOptions.AffectsRender));

        public GlassBorder()
        {
            SetResourceReference(BubblesProperty, SkyBubbles.ResourceKey);
        }

        internal SkyBubbles Bubbles { get { return (SkyBubbles)GetValue(BubblesProperty); } }
        internal bool IsSkyHost { get; set; }

        protected override void OnRender(DrawingContext context)
        {
            base.OnRender(context);
            if (Bubbles != null) Bubbles.Draw(context, RenderSize, TemplatedParent is ButtonBase, IsSkyHost);
            if (reflection == null) return;
            double radius = CornerRadius.TopLeft;
            context.DrawRoundedRectangle(reflection, null, new Rect(RenderSize), radius, radius);
        }

        protected override void OnMouseEnter(MouseEventArgs e)
        {
            base.OnMouseEnter(e);
            if (reflection == null)
            {
                reflection = new RadialGradientBrush(Color.FromArgb(30, 204, 235, 255),
                    Color.FromArgb(0, 204, 235, 255))
                {
                    MappingMode = BrushMappingMode.Absolute,
                    Opacity = 0
                };
                InvalidateVisual();
            }
            MoveReflection(e.GetPosition(this));
            FadeReflection(1, 160);
        }

        protected override void OnMouseMove(MouseEventArgs e)
        {
            base.OnMouseMove(e);
            if (reflection != null && IsMouseOver) MoveReflection(e.GetPosition(this));
        }

        protected override void OnMouseLeave(MouseEventArgs e)
        {
            base.OnMouseLeave(e);
            if (reflection != null) FadeReflection(0, 260);
        }

        private void MoveReflection(Point pointer)
        {
            double radius = Math.Min(148, Math.Max(30, ActualWidth * 0.47));
            reflection.RadiusX = radius;
            reflection.RadiusY = Math.Min(radius, ActualHeight + 14);
            reflection.Center = reflection.GradientOrigin = pointer;
        }

        private void FadeReflection(double target, int milliseconds)
        {
            double start = reflection.Opacity;
            reflection.Opacity = target;
            reflection.BeginAnimation(Brush.OpacityProperty,
                new DoubleAnimation(start, target, TimeSpan.FromMilliseconds(milliseconds))
                {
                    FillBehavior = FillBehavior.Stop,
                    EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut }
                });
        }
    }

    internal sealed class CardSurface : Grid
    {
        private readonly Border backgroundSurface;
        private readonly Border contentSurface;
        private readonly System.Windows.Media.Effects.Effect cardShadow;

        internal CardSurface(string brushKey, double radius, Thickness padding)
        {
            Margin = new Thickness(0, 0, 0, 8);

            backgroundSurface = new Border();
            backgroundSurface.CornerRadius = new CornerRadius(radius);
            backgroundSurface.BorderThickness = new Thickness(1);
            backgroundSurface.IsHitTestVisible = false;
            backgroundSurface.SetResourceReference(Border.BackgroundProperty, brushKey);
            backgroundSurface.SetResourceReference(Border.BorderBrushProperty, UiFactory.BorderBrush);
            cardShadow = new System.Windows.Media.Effects.DropShadowEffect
            {
                BlurRadius = 18,
                ShadowDepth = 6,
                Opacity = 0.13,
                Color = Color.FromRgb(15, 23, 42)
            };
            backgroundSurface.Effect = cardShadow;
            Children.Add(backgroundSurface);

            contentSurface = new GlassBorder();
            contentSurface.CornerRadius = new CornerRadius(radius);
            contentSurface.Padding = padding;
            contentSurface.BorderThickness = new Thickness(1);
            contentSurface.BorderBrush = Brushes.Transparent;
            contentSurface.Background = Brushes.Transparent;
            Children.Add(contentSurface);
        }

        internal UIElement Child
        {
            get { return contentSurface.Child; }
            set { contentSurface.Child = value; }
        }

        internal void SetResizePerformanceMode(bool enabled)
        {
            backgroundSurface.Effect = enabled ? null : cardShadow;
        }
    }

    internal static class UiFactory
    {
        internal const string WindowBrush = "WB.WindowBrush";
        internal const string SkyBrush = "WB.SkyBrush";
        internal const string ChromeBrush = "WB.ChromeBrush";
        internal const string SurfaceBrush = "WB.SurfaceBrush";
        internal const string SurfaceRaisedBrush = "WB.SurfaceRaisedBrush";
        internal const string RateBrush = "WB.RateBrush";
        internal const string ConverterBrush = "WB.ConverterBrush";
        internal const string TranslatorBrush = "WB.TranslatorBrush";
        internal const string PricingBrush = "WB.PricingBrush";
        internal const string PricingGlassBrush = "WB.PricingGlassBrush";
        internal const string PricingFieldBrush = "WB.PricingFieldBrush";
        internal const string PricingBorderBrush = "WB.PricingBorderBrush";
        internal const string ResultBrush = "WB.ResultBrush";
        internal const string InputBrush = "WB.InputBrush";
        internal const string TextBrush = "WB.TextBrush";
        internal const string MutedBrush = "WB.MutedBrush";
        internal const string AccentBrush = "WB.AccentBrush";
        internal const string AccentSoftBrush = "WB.AccentSoftBrush";
        internal const string PrimaryBrush = "WB.PrimaryBrush";
        internal const string PrimaryTextBrush = "WB.PrimaryTextBrush";
        internal const string BorderBrush = "WB.BorderBrush";
        internal const string InputBorderBrush = "WB.InputBorderBrush";
        internal const string DangerBrush = "WB.DangerBrush";
        internal const string SuccessBrush = "WB.SuccessBrush";
        internal const string ButtonTemplateKey = "WB.ButtonTemplate";
        internal const string InputTemplateKey = "WB.InputTemplate";
        internal const string ComboTemplateKey = "WB.ComboTemplate";

        internal static void InstallPalette(Application application, bool dark)
        {
            InstallPalette(application, dark, true);
        }

        internal static void InstallPalette(Application application, bool dark, bool plain)
        {
            ResourceDictionary resources = application.Resources;
            resources[SkyBrush] = Brush(dark ? "#101722" : "#FFFFFF");
            resources[ChromeBrush] = plain ? (Brush)Brushes.Transparent : Gradient(
                dark ? "#AC0D1D35" : "#BAFFFFFF",
                dark ? "#920C2344" : "#9CF4F9FF",
                dark ? "#400D1D35" : "#48E8F5FF", 0);
            if (plain)
                InstallPlainColors(resources, dark);
            else
                InstallDecoratedColors(resources, dark);

            resources[DangerBrush] = Brush(dark ? "#FFADBB" : "#AA2342");
            resources[SuccessBrush] = Brush(dark ? "#80E5CD" : "#09665E");
            resources[MetricBorderBrush] = plain
                ? Brush(dark ? "#AC65829F" : "#BAA3B8D2")
                : Brush(dark ? "#928DBCE7" : "#CAFFFFFF");
            // Flyouts overlap other text, so retain a denser glass layer here.
            resources[PopupBrush] = Gradient(
                dark ? "#F02B405B" : "#F5FFFFFF",
                dark ? "#E61C2C41" : "#E8F4F8FF",
                dark ? "#EF19283B" : "#F0EDF3FE", 135);

            if (!resources.Contains(ButtonTemplateKey))
            {
                resources[ButtonTemplateKey] = CreateButtonTemplate(11);
                resources[InputTemplateKey] = CreateTextBoxTemplate(10);
                resources[ComboTemplateKey] = CreateComboBoxTemplate();
            }
        }

        internal const string MetricBorderBrush = "WB.MetricBorderBrush";
        internal const string PopupBrush = "WB.PopupBrush";

        private static void InstallPlainColors(ResourceDictionary resources, bool dark)
        {
            resources[WindowBrush] = Brushes.Transparent;
            resources[SurfaceBrush] = Gradient(
                dark ? "#78294161" : "#78FFFFFF",
                dark ? "#60263852" : "#60F4F4F4",
                dark ? "#58304863" : "#58E8E8E8",
                145);
            resources[SurfaceRaisedBrush] = Gradient(
                dark ? "#A63C5574" : "#A6FFFFFF",
                dark ? "#A62C4059" : "#A6E8F0FA",
                dark ? "#A0304967" : "#A0E5E5E5",
                145);
            resources[RateBrush] = Gradient(
                dark ? "#82294161" : "#82FFFFFF",
                dark ? "#68233852" : "#68E8F0FA",
                dark ? "#602C4059" : "#60D5DDF0",
                142);
            resources[ConverterBrush] = Gradient(
                dark ? "#802B415E" : "#80FFFFFF",
                dark ? "#66233852" : "#66E4ECF7",
                dark ? "#5C23334C" : "#5CD5DDF0",
                150);
            resources[TranslatorBrush] = Gradient(
                dark ? "#802B415E" : "#80FFFFFF",
                dark ? "#66233852" : "#66E4ECF7",
                dark ? "#5C23334C" : "#5CD5DDF0",
                150);
            resources[PricingBrush] = Gradient(
                dark ? "#802B415E" : "#80FFFFFF",
                dark ? "#66233852" : "#66E4ECF7",
                dark ? "#5C23334C" : "#5CD5DDF0",
                145);
            resources[PricingGlassBrush] = Gradient(
                dark ? "#52101C2D" : "#62FFFFFF",
                dark ? "#42132032" : "#4CF4F4F4",
                dark ? "#3A142133" : "#40E8E8E8",
                145);
            resources[PricingFieldBrush] = Gradient(
                dark ? "#66405E80" : "#78FFFFFF",
                dark ? "#52304863" : "#64F1F1F1",
                dark ? "#4A304967" : "#58E5E5E5",
                145);
            resources[PricingBorderBrush] = Brush(dark ? "#B36380A2" : "#A497ADC7");
            resources[ResultBrush] = Gradient(
                dark ? "#70356294" : "#8CBFDDFF",
                dark ? "#60335888" : "#72DFEDFF",
                dark ? "#60374A76" : "#72C9D6FF",
                135);
            resources[InputBrush] = Brush(dark ? "#B5101C2D" : "#B5FFFFFF");
            resources[TextBrush] = Brush(dark ? "#FFF2F6FD" : "#FF142236");
            resources[MutedBrush] = Brush(dark ? "#FFCAD7E8" : "#FF384B62");
            resources[AccentBrush] = Brush(dark ? "#FFA4D0FF" : "#FF134F98");
            resources[AccentSoftBrush] = Gradient(
                dark ? "#7A4273A7" : "#AEFFFFFF",
                dark ? "#70446291" : "#A8CADFFF",
                dark ? "#70364C77" : "#A8D5DFFC",
                135);
            resources[PrimaryBrush] = Gradient(
                dark ? "#FFC2E4FF" : "#F0264F7A",
                dark ? "#FFA8D3FF" : "#EA1F3857",
                dark ? "#FF94BDF5" : "#E61D3050",
                135);
            resources[PrimaryTextBrush] = Brush(dark ? "#FF142236" : "#FFFFFFFF");
            resources[BorderBrush] = Brush(dark ? "#FF465B75" : "#FFC4CFDC");
            resources[InputBorderBrush] = Brush(dark ? "#FF67819F" : "#FF92A4BA");
        }

        private static void InstallDecoratedColors(ResourceDictionary resources, bool dark)
        {
            resources[WindowBrush] = Gradient(
                dark ? "#2206204B" : "#16E8F9FF",
                dark ? "#161B235E" : "#10DCE5FF",
                dark ? "#20532368" : "#14FFF0FA", 145);
            resources[SurfaceBrush] = Gradient(
                dark ? "#76062452" : "#68FFFFFF",
                dark ? "#58124884" : "#50D8F1FF",
                dark ? "#50452168" : "#46FFE1F3", 145);
            resources[SurfaceRaisedBrush] = Gradient(
                dark ? "#940B2A5E" : "#A3FFFFFF",
                dark ? "#8042316E" : "#8ED9EEFF",
                dark ? "#8422426B" : "#96F7E8FC", 145);
            resources[RateBrush] = Gradient(
                dark ? "#80062452" : "#72FFFFFF",
                dark ? "#60144884" : "#54D8F1FF",
                dark ? "#58452168" : "#4CFFE1F3", 142);
            resources[ConverterBrush] = Gradient(
                dark ? "#78051C45" : "#70FFFFFF",
                dark ? "#5A103D7C" : "#52EAF5FF",
                dark ? "#523D1E66" : "#48FFE1F3", 150);
            resources[TranslatorBrush] = Gradient(
                dark ? "#7806204B" : "#70FFFFFF",
                dark ? "#5A124886" : "#52DFF3FF",
                dark ? "#52451F68" : "#48F8E4FC", 150);
            resources[PricingBrush] = Gradient(
                dark ? "#7806204B" : "#70FFFFFF",
                dark ? "#5A124886" : "#52DAF1FF",
                dark ? "#52451F68" : "#48F4E1FF", 145);
            resources[PricingGlassBrush] = Gradient(
                dark ? "#52082140" : "#58FFFFFF",
                dark ? "#42163154" : "#42DFF3FF",
                dark ? "#3A2C2048" : "#38F8E4FC", 145);
            resources[PricingFieldBrush] = Gradient(
                dark ? "#660A2448" : "#76FFFFFF",
                dark ? "#52172C50" : "#64D8F1FF",
                dark ? "#4A241E44" : "#58F2E5FF", 145);
            resources[PricingBorderBrush] = Brush(dark ? "#8A90CBF5" : "#AA5B91D3");
            resources[ResultBrush] = Gradient(
                dark ? "#62094989" : "#68DCF6FF",
                dark ? "#54422C84" : "#58EADEFF",
                dark ? "#54422C84" : "#58EADEFF", 135);
            resources[InputBrush] = Brush(dark ? "#9A082858" : "#B5FCFEFF");
            resources[TextBrush] = Brush(dark ? "#F4F8FF" : "#173D69");
            resources[MutedBrush] = Brush(dark ? "#D5E9F8" : "#244F78");
            resources[AccentBrush] = Brush(dark ? "#BCE4FF" : "#365FD6");
            resources[AccentSoftBrush] = Gradient(
                dark ? "#72346AA8" : "#A8E7F7FF",
                dark ? "#685D3D80" : "#A2F2E5FF",
                dark ? "#685D3D80" : "#A2F2E5FF", 135);
            resources[PrimaryBrush] = Gradient(
                dark ? "#F0CB448B" : "#E6CB448B",
                dark ? "#F05A67D5" : "#ED536FDB",
                dark ? "#E49A56C7" : "#E78A58C8", 135);
            resources[PrimaryTextBrush] = Brush("#FFFFFFFF");
            resources[BorderBrush] = Brush(dark ? "#7F84C6FF" : "#B8FFFFFF");
            resources[InputBorderBrush] = Brush(dark ? "#B876C3FF" : "#AA5B91D3");
        }

        internal static CardSurface Card(string brushKey, double radius, Thickness padding)
        {
            return new CardSurface(brushKey, radius, padding);
        }

        internal static Border Pill(string text)
        {
            Border pill = new GlassBorder();
            pill.CornerRadius = new CornerRadius(8);
            pill.Padding = new Thickness(8, 3, 8, 3);
            pill.BorderThickness = new Thickness(1);
            pill.SetResourceReference(Border.BackgroundProperty, AccentSoftBrush);
            pill.SetResourceReference(Border.BorderBrushProperty, BorderBrush);
            TextBlock value = Text(text, 12, FontWeights.Medium);
            value.HorizontalAlignment = HorizontalAlignment.Center;
            pill.Child = value;
            return pill;
        }

        internal static void ClipToRoundedRectangle(FrameworkElement element, double radius)
        {
            if (element == null)
            {
                throw new ArgumentNullException("element");
            }

            SizeChangedEventHandler update = delegate
            {
                double width = Math.Max(0, element.ActualWidth);
                double height = Math.Max(0, element.ActualHeight);
                element.Clip = width > 0 && height > 0
                    ? new RectangleGeometry(new Rect(0, 0, width, height), radius, radius)
                    : null;
            };
            element.SizeChanged += update;
            element.Loaded += delegate { update(element, null); };
        }

        internal static TextBlock Text(string value, double size, FontWeight weight)
        {
            TextBlock text = new TextBlock();
            text.Text = value;
            text.FontSize = size;
            text.FontWeight = weight;
            text.TextWrapping = TextWrapping.Wrap;
            text.SetResourceReference(TextBlock.ForegroundProperty, TextBrush);
            return text;
        }

        internal static TextBlock MutedText(string value, double size)
        {
            TextBlock text = Text(value, size, FontWeights.Normal);
            text.SetResourceReference(TextBlock.ForegroundProperty, MutedBrush);
            return text;
        }

        internal static TextBox TextBox(string initialValue)
        {
            TextBox input = new TextBox();
            input.Text = initialValue;
            input.FontSize = 16;
            input.FontWeight = FontWeights.SemiBold;
            input.Padding = new Thickness(10, 7, 10, 7);
            input.BorderThickness = new Thickness(1);
            input.SetResourceReference(Control.TemplateProperty, InputTemplateKey);
            input.SetResourceReference(Control.BackgroundProperty, InputBrush);
            input.SetResourceReference(Control.ForegroundProperty, TextBrush);
            input.SetResourceReference(Control.BorderBrushProperty, InputBorderBrush);
            return input;
        }

        internal static ComboBox ComboBox()
        {
            ComboBox input = new ComboBox();
            input.FocusVisualStyle = null;
            input.FontSize = 14;
            input.FontWeight = FontWeights.Medium;
            input.Padding = new Thickness(7, 4, 5, 4);
            input.BorderThickness = new Thickness(1);
            input.MinHeight = 27;
            input.SetResourceReference(Control.TemplateProperty, ComboTemplateKey);
            input.SetResourceReference(Control.BackgroundProperty, InputBrush);
            input.SetResourceReference(Control.ForegroundProperty, TextBrush);
            input.SetResourceReference(Control.BorderBrushProperty, InputBorderBrush);

            Style itemStyle = new Style(typeof(ComboBoxItem));
            itemStyle.Setters.Add(new Setter(FrameworkElement.FocusVisualStyleProperty, null));
            itemStyle.Setters.Add(new Setter(Control.ForegroundProperty, new DynamicResourceExtension(TextBrush)));
            itemStyle.Setters.Add(new Setter(Control.BackgroundProperty, Brushes.Transparent));
            itemStyle.Setters.Add(new Setter(Control.PaddingProperty, new Thickness(8, 6, 8, 6)));
            Trigger highlighted = new Trigger { Property = ComboBoxItem.IsHighlightedProperty, Value = true };
            highlighted.Setters.Add(new Setter(Control.BackgroundProperty, new DynamicResourceExtension(AccentSoftBrush)));
            itemStyle.Triggers.Add(highlighted);
            input.ItemContainerStyle = itemStyle;
            return input;
        }

        internal static Button Button(string caption, bool accent)
        {
            Button button = new Button();
            button.FocusVisualStyle = null;
            button.Content = caption;
            button.FontSize = 14;
            button.FontWeight = FontWeights.Medium;
            button.Padding = new Thickness(10, 6, 10, 6);
            button.MinHeight = 32;
            button.BorderThickness = new Thickness(1);
            button.Cursor = System.Windows.Input.Cursors.Hand;
            button.SetResourceReference(Control.TemplateProperty, ButtonTemplateKey);
            button.SetResourceReference(Control.ForegroundProperty, accent ? PrimaryTextBrush : TextBrush);
            button.SetResourceReference(Control.BackgroundProperty, accent ? PrimaryBrush : SurfaceRaisedBrush);
            button.SetResourceReference(Control.BorderBrushProperty, accent ? BorderBrush : InputBorderBrush);
            Motion.AttachButton(button);
            return button;
        }

        internal static Button IconButton(string caption, string toolTip)
        {
            Button button = Button(caption, false);
            button.Width = 32;
            button.MinWidth = 32;
            button.Height = 32;
            button.MinHeight = 32;
            button.Padding = new Thickness(0);
            button.FontSize = 14;
            button.ToolTip = toolTip;
            return button;
        }

        internal static Button VectorIconButton(AppIcon icon, string toolTip)
        {
            Button button = Button(string.Empty, false);
            button.Width = 32;
            button.MinWidth = 32;
            button.Height = 32;
            button.MinHeight = 32;
            button.Padding = new Thickness(6);
            button.ToolTip = toolTip;
            button.Content = VectorIcon(icon);
            return button;
        }

        internal static FrameworkElement VectorIcon(AppIcon icon)
        {
            GeometryGroup geometry = new GeometryGroup();
            if (icon == AppIcon.Exchange)
            {
                geometry.Children.Add(Geometry.Parse("M 8,3 L 4,7 L 8,11 M 4,7 L 20,7 M 16,21 L 20,17 L 16,13 M 20,17 L 4,17"));
            }
            else if (icon == AppIcon.Languages)
            {
                geometry.Children.Add(Geometry.Parse("M 5,8 L 11,14 M 4,14 L 10,8 L 12,5 M 2,5 L 14,5 M 7,2 L 8,2 M 22,22 L 17,12 L 12,22 M 14,18 L 20,18"));
            }
            else if (icon == AppIcon.PriceTag)
            {
                geometry.Children.Add(Geometry.Parse("M 3,3 L 12,3 L 21,12 L 12,21 L 3,12 Z"));
                geometry.Children.Add(new EllipseGeometry(new Point(8, 8), 1.5, 1.5));
            }
            else if (icon == AppIcon.Home)
            {
                geometry.Children.Add(Geometry.Parse("M 2,11 L 12,3 L 22,11 M 5,9 L 5,21 L 10,21 L 10,14 L 14,14 L 14,21 L 19,21 L 19,9"));
            }
            else if (icon == AppIcon.Picture)
            {
                geometry.Children.Add(new RectangleGeometry(new Rect(2, 3, 20, 18), 3, 3));
                geometry.Children.Add(new EllipseGeometry(new Point(8, 9), 1.7, 1.7));
                geometry.Children.Add(Geometry.Parse("M 3,18 L 8,14 L 11,17 L 16,11 L 22,17"));
            }
            else if (icon == AppIcon.Calculator)
            {
                geometry.Children.Add(new RectangleGeometry(new Rect(4, 2, 16, 20), 2, 2));
                geometry.Children.Add(Geometry.Parse("M 8,6 L 16,6 M 16,14 L 16,18"));
                geometry.Children.Add(new EllipseGeometry(new Point(16, 10), 0.8, 0.8));
                geometry.Children.Add(new EllipseGeometry(new Point(12, 10), 0.8, 0.8));
                geometry.Children.Add(new EllipseGeometry(new Point(8, 10), 0.8, 0.8));
                geometry.Children.Add(new EllipseGeometry(new Point(12, 14), 0.8, 0.8));
                geometry.Children.Add(new EllipseGeometry(new Point(8, 14), 0.8, 0.8));
                geometry.Children.Add(new EllipseGeometry(new Point(12, 18), 0.8, 0.8));
                geometry.Children.Add(new EllipseGeometry(new Point(8, 18), 0.8, 0.8));
            }
            else if (icon == AppIcon.Settings)
            {
                geometry.Children.Add(Geometry.Parse("M 9.671,4.136 A 2.34,2.34 0 0 1 14.33,4.136 A 2.34,2.34 0 0 0 17.649,6.051 A 2.34,2.34 0 0 1 19.979,10.084 A 2.34,2.34 0 0 0 19.979,13.915 A 2.34,2.34 0 0 1 17.649,17.948 A 2.34,2.34 0 0 0 14.33,19.863 A 2.34,2.34 0 0 1 9.671,19.863 A 2.34,2.34 0 0 0 6.351,17.948 A 2.34,2.34 0 0 1 4.021,13.915 A 2.34,2.34 0 0 0 4.021,10.084 A 2.34,2.34 0 0 1 6.35,6.051 A 2.34,2.34 0 0 0 9.671,4.136"));
                geometry.Children.Add(new EllipseGeometry(new Point(12, 12), 3, 3));
            }
            else if (icon == AppIcon.Pin)
            {
                geometry.Children.Add(Geometry.Parse("M 12,17 L 12,22 M 9,10.76 A 2,2 0 0 1 7.89,12.55 L 6.11,13.45 A 2,2 0 0 0 5,15.24 L 5,16 A 1,1 0 0 0 6,17 L 18,17 A 1,1 0 0 0 19,16 L 19,15.24 A 2,2 0 0 0 17.89,13.45 L 16.11,12.55 A 2,2 0 0 1 15,10.76 L 15,7 A 1,1 0 0 1 16,6 A 2,2 0 0 0 16,2 L 8,2 A 2,2 0 0 0 8,6 A 1,1 0 0 1 9,7 Z"));
            }
            else if (icon == AppIcon.Minus)
            {
                geometry.Children.Add(Geometry.Parse("M 5,12 L 19,12"));
            }
            else
            {
                geometry.Children.Add(Geometry.Parse("M 18,6 L 6,18 M 6,6 L 18,18"));
            }

            Path path = new Path
            {
                Data = geometry,
                Fill = Brushes.Transparent,
                StrokeThickness = 2,
                StrokeStartLineCap = PenLineCap.Round,
                StrokeEndLineCap = PenLineCap.Round,
                StrokeLineJoin = PenLineJoin.Round,
                Stretch = Stretch.None,
                Width = 24,
                Height = 24
            };
            path.SetResourceReference(Shape.StrokeProperty, TextBrush);
            Viewbox viewbox = new Viewbox
            {
                Stretch = Stretch.Uniform,
                Child = path
            };
            return viewbox;
        }

        private static ControlTemplate CreateButtonTemplate(double radius)
        {
            FrameworkElementFactory border = new FrameworkElementFactory(typeof(GlassBorder));
            border.SetValue(Border.CornerRadiusProperty, new CornerRadius(radius));
            border.SetBinding(Border.BackgroundProperty, new Binding("Background") { RelativeSource = RelativeSource.TemplatedParent });
            border.SetBinding(Border.BorderBrushProperty, new Binding("BorderBrush") { RelativeSource = RelativeSource.TemplatedParent });
            border.SetBinding(Border.BorderThicknessProperty, new Binding("BorderThickness") { RelativeSource = RelativeSource.TemplatedParent });
            border.SetBinding(Border.PaddingProperty, new Binding("Padding") { RelativeSource = RelativeSource.TemplatedParent });

            FrameworkElementFactory content = new FrameworkElementFactory(typeof(ContentPresenter));
            content.SetValue(FrameworkElement.HorizontalAlignmentProperty, HorizontalAlignment.Center);
            content.SetValue(FrameworkElement.VerticalAlignmentProperty, VerticalAlignment.Center);
            content.SetBinding(ContentPresenter.ContentProperty, new Binding("Content") { RelativeSource = RelativeSource.TemplatedParent });
            content.SetBinding(ContentPresenter.ContentTemplateProperty, new Binding("ContentTemplate") { RelativeSource = RelativeSource.TemplatedParent });
            border.AppendChild(content);

            ControlTemplate template = new ControlTemplate(typeof(Button));
            template.VisualTree = border;
            Trigger disabled = new Trigger { Property = UIElement.IsEnabledProperty, Value = false };
            disabled.Setters.Add(new Setter(UIElement.OpacityProperty, 0.74));
            template.Triggers.Add(disabled);
            return template;
        }

        private static ControlTemplate CreateTextBoxTemplate(double radius)
        {
            FrameworkElementFactory border = new FrameworkElementFactory(typeof(GlassBorder));
            border.Name = "InputBorder";
            border.SetValue(Border.CornerRadiusProperty, new CornerRadius(radius));
            border.SetBinding(Border.BackgroundProperty, new Binding("Background") { RelativeSource = RelativeSource.TemplatedParent });
            border.SetBinding(Border.BorderBrushProperty, new Binding("BorderBrush") { RelativeSource = RelativeSource.TemplatedParent });
            border.SetBinding(Border.BorderThicknessProperty, new Binding("BorderThickness") { RelativeSource = RelativeSource.TemplatedParent });

            FrameworkElementFactory host = new FrameworkElementFactory(typeof(ScrollViewer));
            host.Name = "PART_ContentHost";
            host.SetBinding(Control.PaddingProperty, new Binding("Padding") { RelativeSource = RelativeSource.TemplatedParent });
            border.AppendChild(host);

            ControlTemplate template = new ControlTemplate(typeof(TextBox));
            template.VisualTree = border;
            Trigger focused = new Trigger { Property = UIElement.IsKeyboardFocusWithinProperty, Value = true };
            focused.Setters.Add(new Setter(Border.BorderThicknessProperty, new Thickness(2), "InputBorder"));
            template.Triggers.Add(focused);
            Trigger disabled = new Trigger { Property = UIElement.IsEnabledProperty, Value = false };
            disabled.Setters.Add(new Setter(UIElement.OpacityProperty, 0.58));
            template.Triggers.Add(disabled);
            return template;
        }

        private static ControlTemplate CreateComboBoxTemplate()
        {
            FrameworkElementFactory root = new FrameworkElementFactory(typeof(Grid));

            FrameworkElementFactory shell = new FrameworkElementFactory(typeof(Border));
            shell.Name = "ComboShell";
            shell.SetValue(Border.CornerRadiusProperty, new CornerRadius(9));
            shell.SetBinding(Border.BackgroundProperty, new Binding("Background") { RelativeSource = RelativeSource.TemplatedParent });
            shell.SetBinding(Border.BorderBrushProperty, new Binding("BorderBrush") { RelativeSource = RelativeSource.TemplatedParent });
            shell.SetBinding(Border.BorderThicknessProperty, new Binding("BorderThickness") { RelativeSource = RelativeSource.TemplatedParent });
            root.AppendChild(shell);

            FrameworkElementFactory toggle = new FrameworkElementFactory(typeof(ToggleButton));
            toggle.Name = "DropDownToggle";
            toggle.SetValue(Control.FocusableProperty, false);
            toggle.SetValue(ButtonBase.ClickModeProperty, ClickMode.Press);
            toggle.SetValue(Control.BackgroundProperty, Brushes.Transparent);
            toggle.SetValue(Control.BorderThicknessProperty, new Thickness(0));
            toggle.SetValue(Control.TemplateProperty, CreateTransparentToggleTemplate());
            toggle.SetBinding(ToggleButton.IsCheckedProperty, new Binding("IsDropDownOpen")
            {
                RelativeSource = RelativeSource.TemplatedParent,
                Mode = BindingMode.TwoWay
            });
            root.AppendChild(toggle);

            FrameworkElementFactory content = new FrameworkElementFactory(typeof(ContentPresenter));
            content.Name = "SelectionContent";
            content.SetValue(FrameworkElement.MarginProperty, new Thickness(8, 3, 24, 3));
            content.SetValue(FrameworkElement.VerticalAlignmentProperty, VerticalAlignment.Center);
            content.SetValue(UIElement.IsHitTestVisibleProperty, false);
            content.SetBinding(ContentPresenter.ContentProperty, new Binding("SelectionBoxItem") { RelativeSource = RelativeSource.TemplatedParent });
            content.SetBinding(ContentPresenter.ContentTemplateProperty, new Binding("SelectionBoxItemTemplate") { RelativeSource = RelativeSource.TemplatedParent });
            root.AppendChild(content);

            FrameworkElementFactory arrow = new FrameworkElementFactory(typeof(TextBlock));
            arrow.SetValue(TextBlock.TextProperty, "⌄");
            arrow.SetValue(TextBlock.FontSizeProperty, 12.0);
            arrow.SetValue(TextBlock.FontWeightProperty, FontWeights.Bold);
            arrow.SetValue(FrameworkElement.HorizontalAlignmentProperty, HorizontalAlignment.Right);
            arrow.SetValue(FrameworkElement.VerticalAlignmentProperty, VerticalAlignment.Center);
            arrow.SetValue(FrameworkElement.MarginProperty, new Thickness(0, 0, 8, 3));
            arrow.SetValue(UIElement.IsHitTestVisibleProperty, false);
            arrow.SetBinding(TextBlock.ForegroundProperty, new Binding("Foreground") { RelativeSource = RelativeSource.TemplatedParent });
            root.AppendChild(arrow);

            FrameworkElementFactory popup = new FrameworkElementFactory(typeof(Popup));
            popup.Name = "PART_Popup";
            popup.SetValue(Popup.PlacementProperty, PlacementMode.Bottom);
            popup.SetValue(Popup.AllowsTransparencyProperty, true);
            popup.SetValue(Popup.FocusableProperty, false);
            popup.SetValue(Popup.PopupAnimationProperty, PopupAnimation.Fade);
            popup.SetBinding(Popup.IsOpenProperty, new Binding("IsDropDownOpen")
            {
                RelativeSource = RelativeSource.TemplatedParent,
                Mode = BindingMode.TwoWay
            });

            FrameworkElementFactory popupBorder = new FrameworkElementFactory(typeof(GlassBorder));
            popupBorder.SetValue(Border.CornerRadiusProperty, new CornerRadius(10));
            popupBorder.SetValue(Border.BorderThicknessProperty, new Thickness(1));
            popupBorder.SetValue(Border.PaddingProperty, new Thickness(3));
            popupBorder.SetValue(FrameworkElement.MaxHeightProperty, 280.0);
            popupBorder.SetBinding(FrameworkElement.MinWidthProperty, new Binding("ActualWidth") { RelativeSource = RelativeSource.TemplatedParent });
            popupBorder.SetResourceReference(Border.BackgroundProperty, PopupBrush);
            popupBorder.SetBinding(Border.BorderBrushProperty, new Binding("BorderBrush") { RelativeSource = RelativeSource.TemplatedParent });

            FrameworkElementFactory scroll = new FrameworkElementFactory(typeof(ScrollViewer));
            scroll.SetValue(ScrollViewer.CanContentScrollProperty, true);
            scroll.SetValue(ScrollViewer.VerticalScrollBarVisibilityProperty, ScrollBarVisibility.Auto);
            FrameworkElementFactory items = new FrameworkElementFactory(typeof(ItemsPresenter));
            scroll.AppendChild(items);
            popupBorder.AppendChild(scroll);
            popup.AppendChild(popupBorder);
            root.AppendChild(popup);

            ControlTemplate template = new ControlTemplate(typeof(System.Windows.Controls.ComboBox));
            template.VisualTree = root;
            Trigger open = new Trigger { Property = System.Windows.Controls.ComboBox.IsDropDownOpenProperty, Value = true };
            open.Setters.Add(new Setter(Border.BorderThicknessProperty, new Thickness(2), "ComboShell"));
            template.Triggers.Add(open);
            Trigger disabled = new Trigger { Property = UIElement.IsEnabledProperty, Value = false };
            disabled.Setters.Add(new Setter(UIElement.OpacityProperty, 0.58));
            template.Triggers.Add(disabled);
            return template;
        }

        private static ControlTemplate CreateTransparentToggleTemplate()
        {
            FrameworkElementFactory border = new FrameworkElementFactory(typeof(GlassBorder));
            border.SetValue(Border.CornerRadiusProperty, new CornerRadius(9));
            border.SetValue(Border.BackgroundProperty, Brushes.Transparent);
            ControlTemplate template = new ControlTemplate(typeof(ToggleButton));
            template.VisualTree = border;
            return template;
        }

        private static SolidColorBrush Brush(string hex)
        {
            SolidColorBrush brush = new SolidColorBrush((Color)ColorConverter.ConvertFromString(hex));
            brush.Freeze();
            return brush;
        }

        private static LinearGradientBrush Gradient(string start, string middle, string end, double angle)
        {
            double radians = angle * Math.PI / 180.0;
            Point startPoint = new Point(0.5 - Math.Cos(radians) * 0.5, 0.5 - Math.Sin(radians) * 0.5);
            Point endPoint = new Point(0.5 + Math.Cos(radians) * 0.5, 0.5 + Math.Sin(radians) * 0.5);
            LinearGradientBrush brush = new LinearGradientBrush();
            brush.StartPoint = startPoint;
            brush.EndPoint = endPoint;
            brush.GradientStops.Add(new GradientStop((Color)ColorConverter.ConvertFromString(start), 0));
            brush.GradientStops.Add(new GradientStop((Color)ColorConverter.ConvertFromString(middle), 0.56));
            brush.GradientStops.Add(new GradientStop((Color)ColorConverter.ConvertFromString(end), 1));
            brush.Freeze();
            return brush;
        }
    }
}
