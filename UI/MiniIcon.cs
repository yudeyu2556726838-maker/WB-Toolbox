using System;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;

namespace WBToolbox.Native.UI
{
    internal static class MiniIcon
    {
        internal const double Size = 64;
        internal const double CornerRatio = 0.30;
        internal static readonly Geometry Outline = CreateOutline();

        private static Geometry CreateOutline()
        {
            Geometry shape = Geometry.Parse(
                "M32 0 C43 0 49 0 54 2.5 C57.3 4.1 59.9 6.7 61.5 10 C64 15 64 21 64 32 " +
                "C64 43 64 49 61.5 54 C59.9 57.3 57.3 59.9 54 61.5 C49 64 43 64 32 64 " +
                "C21 64 15 64 10 61.5 C6.7 59.9 4.1 57.3 2.5 54 C0 49 0 43 0 32 " +
                "C0 21 0 15 2.5 10 C4.1 6.7 6.7 4.1 10 2.5 C15 0 21 0 32 0 Z");
            shape.Freeze();
            return shape;
        }

        private static Pen Stroke(Brush ink, double width)
        {
            return new Pen(ink, width)
            {
                StartLineCap = PenLineCap.Round, EndLineCap = PenLineCap.Round, LineJoin = PenLineJoin.Round
            };
        }

        internal static Image Artwork(MainWindow.ModuleInfo module)
        {
            var art = new DrawingGroup();
            using (var dc = art.Open())
            {
                if (module == null)
                {
                    dc.DrawGeometry(new SolidColorBrush(Color.FromRgb(42, 94, 210)), null, Outline);
                    dc.DrawGeometry(null, Stroke(Brushes.White, 5.8), Geometry.Parse(
                        "M12.2 20.3 L21.1 43.4 Q22.2 46 23.7 43.4 L31 25.1 Q32 22.8 33 25.1 L40.3 43.4 Q41.6 46 42.9 43.4 L51.8 20.3"));
                    dc.DrawLine(Stroke(new SolidColorBrush(Color.FromRgb(163, 237, 255)), 5.8),
                        new Point(42.9, 43.4), new Point(51.8, 20.3));
                }
                else
                {
                    var fill = new LinearGradientBrush(Colors.White, module.Tint, new Point(0, 0), new Point(0.75, 1));
                    dc.DrawGeometry(fill, null, Outline);
                    var ink = new SolidColorBrush(module.Accent);
                    dc.PushTransform(new MatrixTransform(0.82, 0, 0, 0.82, 3, 2));
                    DrawSymbol(dc, module.Icon, ink);
                    dc.Pop();
                    dc.DrawEllipse(ink, null, new Point(49, 49), 11, 11);
                }
            }
            var source = new DrawingImage(art);
            source.Freeze();
            return new Image { Width = Size, Height = Size, Source = source };
        }

        internal static TextBlock Badge(string glyph)
        {
            var text = new TextBlock
            {
                Text = glyph, Foreground = Brushes.White,
                FontFamily = new FontFamily("Microsoft YaHei UI, Microsoft YaHei"),
                FontSize = 13, FontWeight = FontWeights.Bold,
                HorizontalAlignment = HorizontalAlignment.Center,
                VerticalAlignment = VerticalAlignment.Center,
                Margin = new Thickness(34, 34, 0, 0)
            };
            TextOptions.SetTextFormattingMode(text, TextFormattingMode.Display);
            TextOptions.SetTextHintingMode(text, TextHintingMode.Fixed);
            return text;
        }

        private static void DrawSymbol(DrawingContext dc, AppIcon icon, Brush ink)
        {
            switch (icon)
            {
                case AppIcon.Exchange:
                    dc.DrawGeometry(null, Stroke(ink, 3.3), Geometry.Parse("M12 21H43L35 13 M44 34H13L21 42"));
                    break;
                case AppIcon.Languages:
                    dc.DrawGeometry(null, Stroke(ink, 3), Geometry.Parse(
                        "M10 18H32 M21 12V18 M27 18 Q25 31 11 37 M15 24 Q18 30 25 33 " +
                        "M28 41 L36 22 Q37 20 38 22 L46 41 M31 34H43"));
                    break;
                case AppIcon.PriceTag:
                    dc.DrawGeometry(null, Stroke(ink, 3.3), Geometry.Parse(
                        "M12 23V14Q12 12 14 12H28Q30 12 32 14L44 26Q47 29 44 32L32 44Q29 47 26 44L14 32Q12 30 12 28Z"));
                    dc.DrawEllipse(ink, null, new Point(20, 20), 3, 3);
                    break;
                case AppIcon.Calculator:
                    dc.DrawGeometry(null, Stroke(ink, 3.6), Geometry.Parse(
                        "M14 19H25 M19.5 13.5V24.5 M34 19H45 M15 32L24 41 M15 41L24 32 M34 33H45 M34 40H45"));
                    break;
                case AppIcon.Picture:
                    dc.DrawRoundedRectangle(null, Stroke(ink, 3.1), new Rect(11, 13, 36, 29), 6, 6);
                    dc.DrawGeometry(null, Stroke(ink, 3), Geometry.Parse(
                        "M13 37 L20 30Q22 28 24 30L27 33L36 24Q38 22 40 24L47 31"));
                    dc.DrawEllipse(ink, null, new Point(20.75, 21.75), 3.25, 3.25);
                    break;
                default:
                    throw new ArgumentOutOfRangeException("icon");
            }
        }
    }
}
