using System;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using Microsoft.Web.WebView2.Core;
using Microsoft.Web.WebView2.Wpf;

namespace WBToolbox.Native.UI
{
    // The page owns its editors, results and any interactive verification.
    // No script injection, scraping, clipboard monitoring or external launch.
    internal sealed class YandexWebPanel : Grid, IDisposable
    {
        private readonly string url;
        private readonly Button refresh;
        private readonly TextBlock status;
        private readonly Grid viewport;
        private WebView2 browser;
        private bool disposed;
        private bool dark;

        internal YandexWebPanel(string url, bool dark, Action back)
        {
            this.url = url;
            this.dark = dark;
            CardSurface card = UiFactory.Card(UiFactory.TranslatorBrush, 19, new Thickness(8));
            Children.Add(card);
            Grid layout = new Grid();
            card.Child = layout;
            layout.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            layout.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            layout.RowDefinitions.Add(new RowDefinition());

            DockPanel bar = new DockPanel();
            Button edit = UiFactory.Button("返回编辑", false);
            edit.Click += delegate { back(); };
            bar.Children.Add(edit);
            refresh = UiFactory.Button("刷新", false);
            refresh.Click += delegate { Reload(); };
            DockPanel.SetDock(refresh, Dock.Right);
            bar.Children.Add(refresh);
            TextBlock title = UiFactory.Text("Yandex", 16, FontWeights.Bold);
            title.HorizontalAlignment = HorizontalAlignment.Center;
            title.VerticalAlignment = VerticalAlignment.Center;
            bar.Children.Add(title);
            layout.Children.Add(bar);

            status = UiFactory.MutedText("正在加载网页…", 13);
            status.TextWrapping = TextWrapping.Wrap;
            status.Margin = new Thickness(4, 6, 4, 0);
            Grid.SetRow(status, 1);
            layout.Children.Add(status);
            viewport = new Grid { Margin = new Thickness(0, 7, 0, 0) };
            viewport.SizeChanged += delegate { FitPage(); };
            Grid.SetRow(viewport, 2);
            layout.Children.Add(viewport);
            Loaded += delegate { if (!disposed && browser == null) StartBrowser(); };
        }

        private void Message(string text)
        {
            status.Text = text;
            status.Visibility = string.IsNullOrEmpty(text) ? Visibility.Collapsed : Visibility.Visible;
        }

        internal static bool Allowed(string address)
        {
            Uri uri;
            return Uri.TryCreate(address, UriKind.Absolute, out uri) &&
                uri.Scheme == Uri.UriSchemeHttps && uri.IsDefaultPort && uri.UserInfo.Length == 0 &&
                (uri.Host == "translate.yandex.com" || uri.Host == "translate.yandex.ru" ||
                 uri.Host == "yandex.com" || uri.Host == "yandex.ru" ||
                 uri.Host == "captcha.yandex.com" || uri.Host == "captcha.yandex.ru");
        }

        internal void SetDark(bool value)
        {
            dark = value;
            if (browser != null && browser.CoreWebView2 != null)
                browser.CoreWebView2.Profile.PreferredColorScheme = dark
                    ? CoreWebView2PreferredColorScheme.Dark : CoreWebView2PreferredColorScheme.Light;
        }

        private void FitPage()
        {
            if (browser == null || browser.CoreWebView2 == null || viewport.ActualWidth < 1) return;
            // Allow room for the site's toolbar and the Windows scrollbar.
            double scale = (viewport.ActualWidth - 18) / 444;
            double zoom = Math.Max(0.54, Math.Min(1, scale));
            if (Math.Abs(browser.ZoomFactor - zoom) > 0.01) browser.ZoomFactor = zoom;
        }

        private async void StartBrowser()
        {
            Message("正在加载网页…");
            refresh.IsEnabled = false;
            try
            {
                var view = new WebView2
                {
                    CreationProperties = new CoreWebView2CreationProperties
                    {
                        UserDataFolder = Path.Combine(Environment.GetFolderPath(
                            Environment.SpecialFolder.LocalApplicationData), "WBToolbox", "WebView2"),
                        IsInPrivateModeEnabled = true
                    },
                    AllowExternalDrop = false
                };
                browser = view;
                viewport.Children.Add(view);
                await view.EnsureCoreWebView2Async();
                if (disposed || browser != view) return;
                CoreWebView2 core = view.CoreWebView2;
                core.Settings.AreHostObjectsAllowed = false;
                core.Settings.IsWebMessageEnabled = false;
                core.Settings.IsGeneralAutofillEnabled = false;
                core.Settings.IsPasswordAutosaveEnabled = false;
                core.Settings.AreDevToolsEnabled = false;
                core.Settings.IsStatusBarEnabled = false;
                core.NewWindowRequested += (s, e) => e.Handled = true;
                core.LaunchingExternalUriScheme += (s, e) => e.Cancel = true;
                core.DownloadStarting += (s, e) => e.Cancel = true;
                core.NavigationStarting += (s, e) =>
                {
                    if (!Allowed(e.Uri)) e.Cancel = true;
                    else Message("正在加载网页…");
                };
                core.NavigationCompleted += (s, e) =>
                {
                    if (disposed || browser != view || e.WebErrorStatus == CoreWebView2WebErrorStatus.OperationCanceled) return;
                    if (!e.IsSuccess && e.HttpStatusCode == 0)
                        Message("网页暂时无法加载，请检查网络后刷新。");
                    else
                        Message(null);
                };
                core.ProcessFailed += (s, e) =>
                {
                    if (e.ProcessFailedKind != CoreWebView2ProcessFailedKind.BrowserProcessExited &&
                        e.ProcessFailedKind != CoreWebView2ProcessFailedKind.RenderProcessExited) return;
                    Dispatcher.BeginInvoke(new Action(delegate
                    {
                        if (disposed || browser != view) return;
                        ReleaseBrowser();
                        Message("网页已停止运行，请点击刷新重试。");
                    }));
                };
                SetDark(dark);
                FitPage();
                core.Navigate(url);
            }
            catch (Exception)
            {
                if (disposed) return;
                ReleaseBrowser();
                Message("内嵌网页启动失败，请检查 Microsoft Edge WebView2 运行时后刷新。");
            }
            finally { if (!disposed) refresh.IsEnabled = true; }
        }

        private void Reload()
        {
            if (browser == null) StartBrowser();
            else browser.CoreWebView2.Reload();
        }

        private void ReleaseBrowser()
        {
            if (browser == null) return;
            var old = browser;
            browser = null;
            viewport.Children.Remove(old);
            old.Dispose();
        }

        public void Dispose()
        {
            disposed = true;
            ReleaseBrowser();
        }
    }
}
