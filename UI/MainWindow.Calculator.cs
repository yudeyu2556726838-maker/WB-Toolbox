using System;
using System.Collections.Generic;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using WBToolbox.Native.Core;

namespace WBToolbox.Native.UI
{
    internal sealed partial class MainWindow
    {
        private readonly Calculator calculator = new Calculator();
        private readonly Dictionary<string, Button> calculatorButtons = new Dictionary<string, Button>();
        private TextBlock calculatorDisplay;
        private TextBlock calculatorExpression;
        private Button calculatorCopy;

        private FrameworkElement BuildCalculatorPanel()
        {
            CardSurface card = UiFactory.Card(UiFactory.ConverterBrush, 19, new Thickness(12, 10, 12, 10));
            card.Margin = new Thickness(0, 0, 0, 4);
            Grid layout = new Grid();
            Grid heading = new Grid { Margin = new Thickness(0, 0, 0, 8) };
            TextBlock title = UiFactory.Text("计算器", 20, FontWeights.Bold);
            title.VerticalAlignment = VerticalAlignment.Center;
            heading.Children.Add(title);
            calculatorCopy = UiFactory.Button("复制结果", false);
            calculatorCopy.HorizontalAlignment = HorizontalAlignment.Right;
            calculatorCopy.ToolTip = "复制结果 (Ctrl+C)";
            calculatorCopy.Click += delegate { CopyCalculatorResult(); };
            heading.Children.Add(calculatorCopy);
            AddRow(layout, heading);

            GlassBorder screen = new GlassBorder
            {
                CornerRadius = new CornerRadius(15),
                Padding = new Thickness(12, 6, 12, 6),
                BorderThickness = new Thickness(1)
            };
            screen.SetResourceReference(Border.BackgroundProperty, UiFactory.ResultBrush);
            screen.SetResourceReference(Border.BorderBrushProperty, UiFactory.MetricBorderBrush);
            StackPanel lines = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
            calculatorExpression = UiFactory.MutedText(string.Empty, 15);
            calculatorExpression.MinHeight = 21;
            calculatorExpression.TextWrapping = TextWrapping.NoWrap;
            calculatorExpression.TextTrimming = TextTrimming.CharacterEllipsis;
            calculatorExpression.TextAlignment = TextAlignment.Right;
            lines.Children.Add(calculatorExpression);
            calculatorDisplay = UiFactory.Text(calculator.Display, 34, FontWeights.Bold);
            calculatorDisplay.TextAlignment = TextAlignment.Right;
            calculatorDisplay.SizeChanged += delegate { FitCalculatorDisplay(); };
            AutomationProperties.SetName(calculatorDisplay, "计算器结果");
            lines.Children.Add(calculatorDisplay);
            screen.Child = lines;
            AddRow(layout, screen, 1.55, 84);

            UniformGrid keypad = new UniformGrid { Columns = 4, Rows = 5, Margin = new Thickness(-3, 6, -3, -3) };
            string[] keys = {
                "C", "⌫", "%", "÷",
                "7", "8", "9", "×",
                "4", "5", "6", "−",
                "1", "2", "3", "+",
                "±", "0", ".", "="
            };
            foreach (string key in keys)
            {
                Button button = UiFactory.Button(key, key == "=");
                button.Margin = new Thickness(3);
                button.Padding = new Thickness(1);
                button.FontSize = 20;
                button.FontWeight = FontWeights.SemiBold;
                if (key != "=" && key != "." && !char.IsDigit(key[0]))
                {
                    button.SetResourceReference(Control.BackgroundProperty, UiFactory.AccentSoftBrush);
                    button.SetResourceReference(Control.ForegroundProperty, key == "C" ? UiFactory.DangerBrush : UiFactory.AccentBrush);
                }
                if (key == "C") button.ToolTip = "清空 (Esc)";
                if (key == "⌫") button.ToolTip = "退格 (Backspace)";
                if (key == "±") button.ToolTip = "切换正负号 (F9)";
                if (key == "=") button.ToolTip = "计算 (Enter)";
                if (button.ToolTip != null) AutomationProperties.SetName(button, button.ToolTip.ToString());
                button.Click += delegate { PressCalculatorKey(key); };
                calculatorButtons.Add(key, button);
                keypad.Children.Add(button);
            }
            AddRow(layout, keypad, 5, 193);
            card.Child = layout;
            return WrapScroll(card);
        }

        private void PressCalculatorKey(string key)
        {
            calculator.Press(key);
            calculatorExpression.Text = calculator.Expression;
            calculatorExpression.ToolTip = string.IsNullOrEmpty(calculator.Expression) ? null : calculator.Expression;
            calculatorDisplay.Text = calculator.Display;
            calculatorDisplay.SetResourceReference(TextBlock.ForegroundProperty,
                calculator.HasError ? UiFactory.DangerBrush : UiFactory.TextBrush);
            calculatorCopy.IsEnabled = !calculator.HasError;
            calculatorCopy.Content = "复制结果";
            FitCalculatorDisplay();
        }

        private void FitCalculatorDisplay()
        {
            if (calculatorDisplay.ActualWidth < 1) return;
            // Keep glyphs at native DPI. Very long decimals may occupy two lines.
            double glyphWidth = calculator.HasError ? 1.1 : 0.68;
            double size = Math.Floor(calculatorDisplay.ActualWidth / (glyphWidth * calculator.Display.Length));
            calculatorDisplay.FontSize = Math.Max(16, Math.Min(34, size));
        }

        private void CopyCalculatorResult()
        {
            if (calculator.HasError) return;
            try
            {
                Clipboard.SetText(calculator.Display);
                calculatorCopy.Content = "已复制";
            }
            catch (System.Runtime.InteropServices.ExternalException)
            {
                calculatorCopy.Content = "复制失败";
            }
        }

        private void HandleCalculatorKey(KeyEventArgs args)
        {
            ModifierKeys modifiers = Keyboard.Modifiers;
            if (modifiers == ModifierKeys.Control && args.Key == Key.C)
            {
                CopyCalculatorResult();
                args.Handled = true;
                return;
            }
            if (modifiers != ModifierKeys.None && modifiers != ModifierKeys.Shift) return;
            Key key = args.Key;
            string input;
            if (modifiers == ModifierKeys.Shift)
            {
                if (key == Key.D5) input = "%";
                else if (key == Key.D8) input = "×";
                else if (key == Key.OemPlus) input = "+";
                else return;
            }
            else if (key >= Key.D0 && key <= Key.D9) input = (key - Key.D0).ToString();
            else if (key >= Key.NumPad0 && key <= Key.NumPad9) input = (key - Key.NumPad0).ToString();
            else
            {
                switch (key)
                {
                    case Key.Decimal: case Key.OemPeriod: case Key.OemComma: input = "."; break;
                    case Key.Add: input = "+"; break;
                    case Key.Subtract: case Key.OemMinus: input = "−"; break;
                    case Key.Multiply: input = "×"; break;
                    case Key.Divide: case Key.OemQuestion: input = "÷"; break;
                    case Key.OemPlus: case Key.Enter: input = "="; break;
                    case Key.Back: input = "⌫"; break;
                    case Key.F9: input = "±"; break;
                    case Key.Escape: case Key.Delete: case Key.C: input = "C"; break;
                    default: return;
                }
            }
            args.Handled = true;
            PressCalculatorKey(input);
        }
    }
}
