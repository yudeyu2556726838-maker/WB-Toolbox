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
        private readonly Dictionary<string, ToolPage> pages = new Dictionary<string, ToolPage>();
        private ToolPage activePage;
        private RateFeed rateFeed;
        private IRateConsumer subscription;

        private RateFeed Rates
        {
            get { return toolbox.rateFeed ?? (toolbox.rateFeed = new RateFeed()); }
        }

        internal sealed class ModuleInfo
        {
            internal readonly string Key, Caption, Glyph, Subtitle, Footer;
            internal readonly Color Accent, Tint;
            internal readonly double Height;
            internal readonly AppIcon Icon;
            internal readonly Func<MainWindow, ToolPage> Create;

            internal ModuleInfo(string key, string caption, string glyph, Color accent, Color tint,
                double height, AppIcon icon, string subtitle, string footer, Func<MainWindow, ToolPage> create)
            {
                Key = key;
                Caption = caption;
                Glyph = glyph;
                Accent = accent;
                Tint = tint;
                Height = height;
                Icon = icon;
                Subtitle = subtitle;
                Footer = footer;
                Create = create;
            }
        }

        // Menu order also defines the Ctrl+number shortcuts.
        private static readonly ModuleInfo[] Modules =
        {
            new ModuleInfo("currency", "汇率换算", "汇", Color.FromRgb(34, 91, 197), Color.FromRgb(189, 220, 253), 648, AppIcon.Exchange,
                "CNY / RUB / USD / JPY", "仅供参考 · MOEX 行情 · CBR 备用", w => new CurrencyPage(w.Rates)),
            new ModuleInfo("translation", "四语翻译", "译", Color.FromRgb(114, 81, 191), Color.FromRgb(223, 209, 255), 610, AppIcon.Languages,
                "ZH / RU / EN / JP", "中俄英日互译 · Ctrl + Enter 翻译", w => new TranslationPage()),
            new ModuleInfo("pricing", "WB 定价", "价", Color.FromRgb(6, 121, 101), Color.FromRgb(180, 238, 220), 708, AppIcon.PriceTag,
                "WILDBERRIES / DPX", "DPX 东莞自发货定价参考", w => new PricingPage()),
            new ModuleInfo("calculator", "计算器", "算", Color.FromRgb(178, 87, 28), Color.FromRgb(255, 219, 177), 540, AppIcon.Calculator,
                "CALCULATOR", "Enter 计算 · Esc 清空 · Ctrl+C 复制结果", w => new CalculatorPage()),
            new ModuleInfo("images", "图片编辑", "图", Color.FromRgb(176, 56, 96), Color.FromRgb(255, 208, 220), 674, AppIcon.Picture,
                "IMAGE EDITOR", "本地处理 · 批量应用相同设置 · 保留原图", w => new ImagePage())
        };

        internal T Page<T>() where T : ToolPage
        {
            foreach (var page in pages.Values)
                if (page is T) return (T)page;
            return null;
        }

        private void ShowMode(string key)
        {
            if (IsDetached && key != activeMode)
            {
                toolbox.OpenModuleWindow(key);
                return;
            }
            ModuleInfo module = ModuleFor(key);
            ToolPage page;
            if (!pages.TryGetValue(key, out page))
            {
                page = module.Create(this);
                page.Initialize(this, settings, SaveSettingsQuietly, skyResources, module.Footer);
                page.StatusChanged += message => { if (activePage == page) footerStatus.Text = message; };
                page.View.Visibility = Visibility.Collapsed;
                pages.Add(key, page);
                contentHost.Children.Add(page.View);
            }
            if (activePage != null && activePage != page)
            {
                activePage.DismissPopups();
                Motion.PauseContinuousIn(activePage.View);
                activePage.View.Visibility = Visibility.Collapsed;
                if (loaded) AdjustWindowHeightForMode(key);
            }
            activePage = page;
            activeMode = key;
            page.View.Visibility = Visibility.Visible;
            Motion.ResumeContinuousIn(page.View);
            QueueResponsiveLayout();
            RefreshModeButtonStyles();
            if (!IsDetached) modeToggleButton.Content = UiFactory.VectorIcon(module.Icon);
            brandSubtitle.Text = module.Subtitle;
            footerStatus.Text = page.Footer;
            if (loaded) Motion.SpringIn(page.View, false);
            UpdateRateSubscription();
        }

        private void UpdateRateSubscription()
        {
            bool visible = loaded && !closed && IsVisible && WindowState != WindowState.Minimized &&
                !miniTransitioning && miniWindow == null && !backgroundVideoDockPaused;
            var next = visible ? activePage as IRateConsumer : null;
            if (next == subscription) return;
            IRateConsumer old = subscription;
            subscription = next;
            // Subscribe first to avoid cancelling a shared in-flight fetch during a page switch.
            if (next != null) Rates.Subscribe(next);
            if (old != null) Rates.Unsubscribe(old);
        }

        private void PauseRates()
        {
            if (subscription == null) return;
            Rates.Unsubscribe(subscription);
            subscription = null;
        }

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
                if (!hiddenByClose || moduleWindows.Count != 0 || closed) return;
                // Show the owner before Close: WPF cannot show a window inside its Closing event.
                var images = Page<ImagePage>();
                if (images != null && images.Editor.IsExporting) RestoreFromExternalActivation();
                Close();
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
            window.Height = Math.Max(window.MinHeight, Math.Min(ModuleFor(window.activeMode).Height, area.Height));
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
