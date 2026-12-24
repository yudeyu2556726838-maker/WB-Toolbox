using System;
using System.Collections.Generic;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Media;

namespace WBToolbox.Native.UI
{
    internal sealed partial class MainWindow
    {
        private readonly MainWindow toolbox;
        private readonly Dictionary<string, MainWindow> moduleWindows = new Dictionary<string, MainWindow>();
        private readonly Dictionary<string, Button> detachButtons = new Dictionary<string, Button>();
        private bool hiddenByClose;

        private bool IsDetached { get { return toolbox != this; } }
        private bool NeedsRates { get { return activeMode == "currency" || activeMode == "pricing"; } }

        internal sealed class ModuleInfo
        {
            internal readonly string Key;
            internal readonly string Caption;
            internal readonly string Glyph;
            internal readonly Color Accent;

            internal ModuleInfo(string key, string caption, string glyph, Color accent)
            {
                Key = key;
                Caption = caption;
                Glyph = glyph;
                Accent = accent;
            }
        }

        // The menu and the floating icons always use the same short names.
        private static readonly ModuleInfo[] Modules =
        {
            new ModuleInfo("currency", "汇率换算", "汇", Color.FromRgb(42, 105, 185)),
            new ModuleInfo("translation", "四语翻译", "译", Color.FromRgb(123, 85, 192)),
            new ModuleInfo("pricing", "WB 定价", "价", Color.FromRgb(15, 132, 126)),
            new ModuleInfo("calculator", "计算器", "算", Color.FromRgb(78, 102, 134)),
            new ModuleInfo("images", "图片编辑", "图", Color.FromRgb(172, 76, 109))
        };

        private static ModuleInfo ModuleFor(string key)
        {
            foreach (ModuleInfo module in Modules)
                if (module.Key == key) return module;
            throw new ArgumentOutOfRangeException("key");
        }

        private IEnumerable<MainWindow> AllWindows()
        {
            yield return toolbox;
            foreach (MainWindow window in toolbox.moduleWindows.Values) yield return window;
        }

        private void UpdateDetachButton(string key)
        {
            Button button = detachButtons[key];
            bool open = moduleWindows.ContainsKey(key);
            button.Content = open ? "切换到" : "独立打开";
            string action = (open ? "切换到" : "独立打开") + ModuleFor(key).Caption + "窗口";
            button.ToolTip = action;
            AutomationProperties.SetName(button, action);
        }

        private void OpenModuleWindow(string key)
        {
            MainWindow window;
            if (moduleWindows.TryGetValue(key, out window))
            {
                window.RestoreFromExternalActivation();
                return;
            }

            // No WPF Owner: minimizing the toolbox must not minimize its tools.
            window = new MainWindow(settingsStore, this, key);
            PositionModuleWindow(window);
            moduleWindows.Add(key, window);
            window.Closed += delegate
            {
                moduleWindows.Remove(key);
                UpdateDetachButton(key);
                if (hiddenByClose && moduleWindows.Count == 0 && !closed) Close();
            };
            UpdateDetachButton(key);
            window.Show();
            window.Activate();
        }

        private void PositionModuleWindow(MainWindow window)
        {
            MainWindow anchor = this;
            foreach (MainWindow other in AllWindows())
                if (other.IsActive) anchor = other;

            Rect area = EdgeDockController.WorkAreaFor(anchor);
            area.Inflate(-12, -12);
            window.Width = Math.Max(window.MinWidth, Math.Min(window.Width, area.Width));
            window.Height = Math.Max(window.MinHeight, Math.Min(PreferredHeight(window.activeMode), area.Height));
            double top = Math.Max(area.Top, Math.Min(anchor.Top, area.Bottom - window.Height));
            List<Rect> occupied = new List<Rect>();
            List<double> candidates = new List<double>();
            foreach (MainWindow other in AllWindows())
            {
                if (!other.IsVisible || other.WindowState == WindowState.Minimized) continue;
                Rect bounds = new Rect(other.Left, other.Top, other.ActualWidth, other.ActualHeight);
                occupied.Add(bounds);
                candidates.Add(bounds.Right + 12);
                candidates.Add(bounds.Left - window.Width - 12);
            }
            window.WindowStartupLocation = WindowStartupLocation.Manual;
            foreach (double left in candidates)
            {
                Rect candidate = new Rect(left, top, window.Width, window.Height);
                if (!area.Contains(candidate) || occupied.Exists(candidate.IntersectsWith)) continue;
                window.Left = left;
                window.Top = top;
                return;
            }
            // Smaller displays: stagger the remaining title bars inside the work area.
            double offset = 32 * (1 + moduleWindows.Count);
            double x = anchor.Left + offset;
            double y = top + offset;
            if (x + window.Width > area.Right) x = anchor.Left - offset;
            if (y + window.Height > area.Bottom) y = top - offset;
            window.Left = Math.Max(area.Left, Math.Min(x, area.Right - window.Width));
            window.Top = Math.Max(area.Top, Math.Min(y, area.Bottom - window.Height));
        }
    }
}
