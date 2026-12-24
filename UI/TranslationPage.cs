using System;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Threading;
using WBToolbox.Native.Services;

namespace WBToolbox.Native.UI
{
    internal sealed class TranslationPage : ToolPage
    {
        private sealed class LanguageOption
        {
            internal LanguageOption(string code, string name)
            {
                Code = code;
                Name = name;
            }

            internal string Code { get; private set; }
            internal string Name { get; private set; }

            public override string ToString()
            {
                return Name;
            }
        }

        private ITranslationService translationService;
        private ComboBox translationEngine;
        private PasswordBox yandexKey;
        private ScrollViewer translationPage;
        private CardSurface translationEditor;
        private YandexWebPanel yandexWeb;
        private Thumb translationGrip;
        private TranslationEngine SelectedEngine
        {
            get { return (TranslationEngine)translationEngine.SelectedIndex; }
        }
        private ComboBox sourceLanguage;
        private ComboBox targetLanguage;
        private TextBox translationSource;
        private TextBox translationResult;
        private TextBlock translationStatus;
        private TextBlock translationCount;
        private TextBlock translationDirection;
        private Button translateButton;
        private Button translationCopyButton;
        private CancellationTokenSource translationCancellation;
        private int translationRequestVersion;

        protected override FrameworkElement Build()
        {
            CardSurface card = UiFactory.Card(UiFactory.TranslatorBrush, 19, new Thickness(14, 12, 14, 12));
            Grid layout = new Grid();

            Grid heading = new Grid();
            heading.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            heading.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            heading.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            TextBlock title = UiFactory.Text("互译", 19, FontWeights.Bold);
            title.VerticalAlignment = VerticalAlignment.Center;
            heading.Children.Add(title);
            Border directionPill = UiFactory.Pill("中 → 俄");
            directionPill.MinWidth = 58;
            directionPill.MinHeight = 30;
            directionPill.MaxHeight = 30;
            directionPill.Padding = new Thickness(6, 3, 6, 3);
            directionPill.HorizontalAlignment = HorizontalAlignment.Right;
            directionPill.VerticalAlignment = VerticalAlignment.Center;
            translationDirection = directionPill.Child as TextBlock;
            translationDirection.VerticalAlignment = VerticalAlignment.Center;
            translationEngine = UiFactory.ComboBox();
            AutomationProperties.SetName(translationEngine, "翻译引擎");
            translationEngine.ToolTip = "选择翻译引擎";
            translationEngine.MinWidth = 124;
            translationEngine.VerticalAlignment = VerticalAlignment.Center;
            translationEngine.Margin = new Thickness(0, 0, 7, 0);
            translationEngine.ItemsSource = new[] { "自动选择", "Google", "Bing", "MyMemory", "Yandex API", "Yandex 网页版" };
            TranslationEngine saved;
            translationEngine.SelectedIndex = Enum.TryParse(settings.TranslationEngine, out saved) &&
                Enum.IsDefined(typeof(TranslationEngine), saved) ? (int)saved : 0;
            Grid.SetColumn(translationEngine, 1);
            heading.Children.Add(translationEngine);
            Grid.SetColumn(directionPill, 2);
            heading.Children.Add(directionPill);
            AddRow(layout, heading);

            Grid keyRow = new Grid { Margin = new Thickness(0, 6, 0, 0) };
            keyRow.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            keyRow.ColumnDefinitions.Add(new ColumnDefinition());
            TextBlock keyLabel = UiFactory.MutedText("API 密钥（仅本次）", 13);
            keyLabel.VerticalAlignment = VerticalAlignment.Center;
            keyRow.Children.Add(keyLabel);
            yandexKey = new PasswordBox { Padding = new Thickness(7, 4, 7, 4), BorderThickness = new Thickness(0) };
            AutomationProperties.SetName(yandexKey, "Yandex Cloud 服务账号 API 密钥");
            yandexKey.ToolTip = "Yandex Cloud 服务账号 API 密钥，不保存到磁盘";
            yandexKey.SetResourceReference(Control.ForegroundProperty, UiFactory.TextBrush);
            yandexKey.Background = System.Windows.Media.Brushes.Transparent;
            Border keyBorder = new GlassBorder
            {
                CornerRadius = new CornerRadius(9), BorderThickness = new Thickness(1),
                Margin = new Thickness(6, 0, 0, 0), Child = yandexKey
            };
            keyBorder.SetResourceReference(Border.BackgroundProperty, UiFactory.InputBrush);
            keyBorder.SetResourceReference(Border.BorderBrushProperty, UiFactory.InputBorderBrush);
            Grid.SetColumn(keyBorder, 1);
            keyRow.Children.Add(keyBorder);
            AddRow(layout, keyRow);

            Grid direction = new Grid();
            direction.Margin = new Thickness(0, 8, 0, 8);
            direction.ColumnDefinitions.Add(new ColumnDefinition());
            direction.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(36) });
            direction.ColumnDefinitions.Add(new ColumnDefinition());

            sourceLanguage = UiFactory.ComboBox();
            AutomationProperties.SetName(sourceLanguage, "原文语言");
            sourceLanguage.Items.Add(new LanguageOption("auto", "自动识别"));
            sourceLanguage.Items.Add(new LanguageOption("zh-CN", "中文"));
            sourceLanguage.Items.Add(new LanguageOption("ru", "俄语"));
            sourceLanguage.Items.Add(new LanguageOption("en", "英语"));
            sourceLanguage.Items.Add(new LanguageOption("ja", "日语"));
            sourceLanguage.SelectedIndex = 0;
            sourceLanguage.SelectionChanged += delegate { InvalidateTranslation(); UpdateTranslationDirection(); };
            direction.Children.Add(sourceLanguage);

            Button swap = UiFactory.IconButton("⇄", "交换翻译语言");
            swap.Width = swap.Height = 30;
            swap.MinWidth = swap.MinHeight = 30;
            swap.Margin = new Thickness(3, 0, 3, 0);
            swap.Click += SwapLanguages;
            Grid.SetColumn(swap, 1);
            direction.Children.Add(swap);

            targetLanguage = UiFactory.ComboBox();
            AutomationProperties.SetName(targetLanguage, "译文语言");
            targetLanguage.Items.Add(new LanguageOption("zh-CN", "中文"));
            targetLanguage.Items.Add(new LanguageOption("ru", "俄语"));
            targetLanguage.Items.Add(new LanguageOption("en", "英语"));
            targetLanguage.Items.Add(new LanguageOption("ja", "日语"));
            targetLanguage.SelectedIndex = 1;
            targetLanguage.SelectionChanged += delegate { InvalidateTranslation(); UpdateTranslationDirection(); };
            Grid.SetColumn(targetLanguage, 2);
            direction.Children.Add(targetLanguage);
            AddRow(layout, direction);

            AddRow(layout, UiFactory.Text("原文", 14, FontWeights.Medium));
            Grid sourceWrap = new Grid();
            sourceWrap.Margin = new Thickness(0, 4, 0, 0);
            translationSource = UiFactory.TextBox(string.Empty);
            AutomationProperties.SetName(translationSource, "待翻译文本");
            translationSource.AcceptsReturn = true;
            translationSource.FontWeight = FontWeights.Normal;
            translationSource.TextWrapping = TextWrapping.Wrap;
            translationSource.VerticalScrollBarVisibility = ScrollBarVisibility.Auto;
            translationSource.MinHeight = 58;
            translationSource.MaxLength = 2000;
            translationSource.Padding = new Thickness(10, 9, 10, 22);
            translationSource.TextChanged += delegate
            {
                translationCount.Text = translationSource.Text.Length + " / 2000";
                PrimeTranslationConnection();
                InvalidateTranslation();
                UpdateTranslationDirection();
            };
            translationSource.KeyDown += async delegate(object sender, KeyEventArgs args)
            {
                if (args.Key == Key.Enter && (Keyboard.Modifiers & ModifierKeys.Control) != 0)
                {
                    args.Handled = true;
                    await TranslateAsync();
                }
            };
            sourceWrap.Children.Add(translationSource);
            translationCount = UiFactory.MutedText("0 / 2000", 12);
            translationCount.HorizontalAlignment = HorizontalAlignment.Right;
            translationCount.VerticalAlignment = VerticalAlignment.Bottom;
            translationCount.Margin = new Thickness(0, 0, 9, 6);
            translationCount.IsHitTestVisible = false;
            sourceWrap.Children.Add(translationCount);
            double share = settings.TranslationSourceShare;
            if (!(share > 0 && share < 1)) share = 0.47;
            RowDefinition sourceRow = AddRow(layout, new EditorHost { Child = sourceWrap }, share, 62);
            translationGrip = BuildTranslationGrip();
            AddRow(layout, translationGrip);

            Grid actions = new Grid();
            actions.Margin = new Thickness(0, 0, 0, 6);
            actions.ColumnDefinitions.Add(new ColumnDefinition());
            actions.ColumnDefinitions.Add(new ColumnDefinition());
            translateButton = UiFactory.Button("立即翻译", true);
            translateButton.Margin = new Thickness(0, 0, 4, 0);
            translateButton.Click += async delegate
            {
                if (translationCancellation != null) translationCancellation.Cancel();
                else await TranslateAsync();
            };
            actions.Children.Add(translateButton);
            translationCopyButton = UiFactory.Button("复制译文", false);
            translationCopyButton.Margin = new Thickness(4, 0, 0, 0);
            translationCopyButton.IsEnabled = false;
            translationCopyButton.Click += CopyTranslation;
            Grid.SetColumn(translationCopyButton, 1);
            actions.Children.Add(translationCopyButton);
            AddRow(layout, actions);

            AddRow(layout, UiFactory.Text("译文", 14, FontWeights.Medium));
            translationResult = UiFactory.TextBox(string.Empty);
            AutomationProperties.SetName(translationResult, "翻译结果");
            translationResult.IsReadOnly = true;
            translationResult.FontWeight = FontWeights.Normal;
            translationResult.AcceptsReturn = true;
            translationResult.TextWrapping = TextWrapping.Wrap;
            translationResult.VerticalScrollBarVisibility = ScrollBarVisibility.Auto;
            translationResult.MinHeight = 56;
            translationResult.Margin = new Thickness(0, 4, 0, 0);
            RowDefinition resultRow = AddRow(layout, new EditorHost { Child = translationResult }, 1 - share, 60);
            ConnectTranslationGrip(sourceRow, resultRow);

            translationStatus = UiFactory.MutedText(string.Empty, 13);
            translationStatus.MinHeight = 18;
            translationStatus.Margin = new Thickness(1, 5, 1, 1);
            translationStatus.TextWrapping = TextWrapping.Wrap;
            AddRow(layout, translationStatus);
            Action updateEngine = delegate
            {
                keyRow.Visibility = SelectedEngine == TranslationEngine.Yandex ? Visibility.Visible : Visibility.Collapsed;
                InvalidateTranslation();
            };
            updateEngine();
            UpdateTranslationDirection();
            translationEngine.SelectionChanged += delegate
            {
                settings.TranslationEngine = SelectedEngine.ToString();
                updateEngine();
                PrimeTranslationConnection();
                SaveSettingsQuietly();
            };
            yandexKey.PasswordChanged += delegate { InvalidateTranslation(); };

            UniformGrid quantityPresets = new UniformGrid { Columns = 4 };
            quantityPresets.Margin = new Thickness(0, 2, 0, 2);
            AddTranslationPreset(quantityPresets, "1个", "1个", true);
            AddTranslationPreset(quantityPresets, "2个", "2个", true);
            AddTranslationPreset(quantityPresets, "3个", "3个", true);
            AddTranslationPreset(quantityPresets, "5个", "5个", true);
            AddRow(layout, quantityPresets);

            UniformGrid presets = new UniformGrid { Columns = 4 };
            AddTranslationPreset(presets, "客服模板", "亲爱的买家，您的包裹已发出，请耐心等待。");
            AddTranslationPreset(presets, "俄文示例", "Здравствуйте! Когда будет отправлен мой заказ?");
            AddTranslationPreset(presets, "英文示例", "Hello! When will my order be shipped?");
            AddTranslationPreset(presets, "日文示例", "こんにちは、注文はいつ発送されますか？");
            AddRow(layout, presets);

            card.Child = layout;
            card.Loaded += delegate { PrimeTranslationConnection(); };
            translationEditor = card;
            translationPage = WrapScroll(card);
            return translationPage;
        }

        private void OpenYandexWeb(string source, string target)
        {
            if (yandexWeb != null || closed) return;
            string url = TranslationService.YandexWebUrl(translationSource.Text, source, target);
            yandexWeb = new YandexWebPanel(url, settings.DarkTheme, CloseYandexWeb);
            translationPage.VerticalScrollBarVisibility = ScrollBarVisibility.Disabled;
            translationPage.Content = yandexWeb;
            Report(Footer);
        }

        private void CloseYandexWeb()
        {
            if (yandexWeb == null) return;
            yandexWeb.Dispose();
            yandexWeb = null;
            if (closed) return;
            translationPage.Content = translationEditor;
            translationPage.VerticalScrollBarVisibility = ScrollBarVisibility.Hidden;
            Report(Footer);
            translationSource.Focus();
        }

        // ScrollViewer measures at infinite height. Keep long text scrolling
        // inside the editor instead of growing the entire page.
        private sealed class EditorHost : Decorator
        {
            protected override Size MeasureOverride(Size available)
            {
                Child.Measure(new Size(available.Width, 0));
                return new Size(0, 0);
            }
        }

        private static Thumb BuildTranslationGrip()
        {
            var area = new FrameworkElementFactory(typeof(Grid));
            area.SetValue(Panel.BackgroundProperty, System.Windows.Media.Brushes.Transparent);
            var line = new FrameworkElementFactory(typeof(Border));
            line.SetValue(FrameworkElement.WidthProperty, 42.0);
            line.SetValue(FrameworkElement.HeightProperty, 3.0);
            line.SetValue(Border.CornerRadiusProperty, new CornerRadius(1.5));
            line.SetResourceReference(Border.BackgroundProperty, UiFactory.InputBorderBrush);
            area.AppendChild(line);
            Thumb grip = new Thumb
            {
                Height = 13, Cursor = Cursors.SizeNS, FocusVisualStyle = null,
                ToolTip = "上下拖动调整原文和译文的高度，双击恢复默认",
                Template = new ControlTemplate(typeof(Thumb)) { VisualTree = area }
            };
            AutomationProperties.SetName(grip, "调整翻译框高度");
            return grip;
        }

        private void ConnectTranslationGrip(RowDefinition source, RowDefinition result)
        {
            Action<double> apply = delegate(double share)
            {
                source.Height = new GridLength(share, GridUnitType.Star);
                result.Height = new GridLength(1 - share, GridUnitType.Star);
                settings.TranslationSourceShare = share;
            };
            Action<double> move = delegate(double delta)
            {
                double total = source.ActualHeight + result.ActualHeight;
                if (total <= source.MinHeight + result.MinHeight) return;
                double height = Math.Max(source.MinHeight, Math.Min(total - result.MinHeight, source.ActualHeight + delta));
                apply(height / total);
            };
            translationGrip.DragDelta += delegate(object sender, DragDeltaEventArgs e) { move(e.VerticalChange); };
            translationGrip.DragCompleted += delegate { SaveSettingsQuietly(); };
            translationGrip.MouseDoubleClick += delegate { apply(0.47); SaveSettingsQuietly(); };
            translationGrip.KeyDown += delegate(object sender, KeyEventArgs e)
            {
                if (e.Key != Key.Up && e.Key != Key.Down) return;
                move(e.Key == Key.Up ? -8 : 8);
                SaveSettingsQuietly();
                e.Handled = true;
            };
        }

        private string EngineHint()
        {
            if (SelectedEngine == TranslationEngine.YandexWeb) return "免密钥 · 个人非商业使用 · 原文随链接提交，可留空";
            if (SelectedEngine == TranslationEngine.Yandex) return "Yandex Cloud · 需服务账号密钥，可能产生费用";
            return SelectedEngine == TranslationEngine.Auto ? "自动 · Google / Bing / MyMemory" : "仅使用 " + SelectedEngine;
        }

        private string TranslateCaption
        {
            get { return SelectedEngine == TranslationEngine.YandexWeb ? "内嵌网页翻译" : "立即翻译"; }
        }

        private void AddTranslationPreset(Panel host, string caption, string text, bool quantity = false)
        {
            Button preset = UiFactory.Button(caption, false);
            preset.FontSize = quantity ? 14 : 13;
            preset.MinHeight = 30;
            preset.Padding = new Thickness(2, 3, 2, 3);
            preset.Margin = new Thickness(2, 0, 2, 4);
            preset.Click += async delegate
            {
                if (quantity) SelectLanguage(sourceLanguage, "auto");
                translationSource.Text = text;
                await TranslateAsync();
            };
            host.Children.Add(preset);
        }

        private void PrimeTranslationConnection()
        {
            if (closed || (SelectedEngine != TranslationEngine.Auto && SelectedEngine != TranslationEngine.Bing)) return;
            if (translationService == null) translationService = new TranslationService();
            TranslationService nativeService = translationService as TranslationService;
            if (nativeService != null) nativeService.WarmUp();
        }

        private async Task TranslateAsync()
        {
            LanguageOption source = sourceLanguage.SelectedItem as LanguageOption;
            LanguageOption target = targetLanguage.SelectedItem as LanguageOption;
            int requestVersion = ++translationRequestVersion;
            if (translationCancellation != null)
            {
                translationCancellation.Cancel();
                translationCancellation.Dispose();
                translationCancellation = null;
            }
            if (translateButton != null)
            {
                translateButton.IsEnabled = true;
                translateButton.Content = TranslateCaption;
            }
            if (source == null || target == null)
            {
                return;
            }
            if (SelectedEngine != TranslationEngine.YandexWeb && string.IsNullOrWhiteSpace(translationSource.Text))
            {
                SetTranslationStatus("请输入需要翻译的内容", true);
                return;
            }

            string sourceCode = source.Code;
            if (sourceCode != "auto" && sourceCode == target.Code)
            {
                SetTranslationStatus("源语言和目标语言不能相同", true);
                return;
            }

            if (SelectedEngine == TranslationEngine.YandexWeb)
            {
                OpenYandexWeb(sourceCode, target.Code);
                return;
            }

            CancellationTokenSource requestCancellation = new CancellationTokenSource();
            translationCancellation = requestCancellation;
            translateButton.Content = "取消翻译";
            translationResult.Clear();
            translationCopyButton.IsEnabled = false;
            SetTranslationStatus("正在翻译…", false);

            DispatcherTimer slowFeedback = new DispatcherTimer(DispatcherPriority.Background, Owner.Dispatcher);
            slowFeedback.Interval = TimeSpan.FromMilliseconds(1200);
            slowFeedback.Tick += delegate
            {
                slowFeedback.Stop();
                if (IsCurrentTranslationRequest(requestVersion, requestCancellation))
                    SetTranslationStatus(SelectedEngine == TranslationEngine.Auto ?
                        "网络较慢，正在等待备用译文…可点取消" : "正在等待 " + SelectedEngine + "…可点取消", false);
            };
            slowFeedback.Start();

            try
            {
                if (translationService == null)
                {
                    translationService = new TranslationService();
                }
                TranslationResult result = await translationService.TranslateAsync(
                    translationSource.Text,
                    sourceCode,
                    target.Code,
                    requestCancellation.Token, SelectedEngine,
                    SelectedEngine == TranslationEngine.Yandex ? yandexKey.Password : null);
                if (!IsCurrentTranslationRequest(requestVersion, requestCancellation))
                {
                    return;
                }
                requestCancellation.Token.ThrowIfCancellationRequested();
                translationResult.Text = result.Text;
                translationCopyButton.IsEnabled = !string.IsNullOrWhiteSpace(result.Text);
                SetTranslationStatus("翻译完成 · " + result.Provider, false);
                Motion.Pop(translationResult);
            }
            catch (OperationCanceledException)
            {
                if (IsCurrentTranslationRequest(requestVersion, requestCancellation))
                {
                    SetTranslationStatus("翻译已取消", true);
                }
            }
            catch (Exception error)
            {
                if (IsCurrentTranslationRequest(requestVersion, requestCancellation))
                {
                    TranslationUnavailableException unavailable = error as TranslationUnavailableException;
                    SetTranslationStatus(error.Message, true, unavailable == null ? error.Message : unavailable.Details);
                }
            }
            finally
            {
                slowFeedback.Stop();
                if (IsCurrentTranslationRequest(requestVersion, requestCancellation))
                {
                    translationCancellation = null;
                    requestCancellation.Dispose();
                    if (!closed && translateButton != null)
                    {
                        translateButton.IsEnabled = true;
                        translateButton.Content = TranslateCaption;
                    }
                }
            }
        }

        private bool IsCurrentTranslationRequest(
            int requestVersion,
            CancellationTokenSource requestCancellation)
        {
            return !closed &&
                requestVersion == translationRequestVersion &&
                ReferenceEquals(translationCancellation, requestCancellation);
        }

        private void InvalidateTranslation()
        {
            translationRequestVersion++;
            if (translationCancellation != null)
            {
                translationCancellation.Cancel();
                translationCancellation.Dispose();
                translationCancellation = null;
            }
            if (translationResult != null) translationResult.Clear();
            if (translationCopyButton != null) translationCopyButton.IsEnabled = false;
            if (translateButton != null)
            {
                translateButton.IsEnabled = true;
                translateButton.Content = TranslateCaption;
            }
            if (translationStatus != null) SetTranslationStatus(EngineHint(), false);
        }

        private void SetTranslationStatus(string text, bool warning, string details = null)
        {
            translationStatus.Text = text;
            translationStatus.ToolTip = details == null ? null : new TextBlock
            {
                Text = details,
                TextWrapping = TextWrapping.Wrap,
                MaxWidth = 340,
                FontSize = 12
            };
            translationStatus.SetResourceReference(
                TextBlock.ForegroundProperty,
                warning ? UiFactory.DangerBrush : UiFactory.MutedBrush);
        }

        private void UpdateTranslationDirection()
        {
            if (translationDirection == null || sourceLanguage == null || targetLanguage == null)
            {
                return;
            }
            LanguageOption source = sourceLanguage.SelectedItem as LanguageOption;
            LanguageOption target = targetLanguage.SelectedItem as LanguageOption;
            if (source == null || target == null)
            {
                return;
            }
            string from = source.Code == "auto"
                ? (string.IsNullOrWhiteSpace(translationSource.Text) ? "自动" : ShortLanguage(TranslationService.DetectLanguage(translationSource.Text)))
                : ShortLanguage(source.Code);
            translationDirection.Text = from + " → " + ShortLanguage(target.Code);
        }

        private static string ShortLanguage(string code)
        {
            if (code == "zh-CN") return "中";
            if (code == "ru") return "俄";
            if (code == "en") return "英";
            if (code == "ja") return "日";
            return "中";
        }

        private void SwapLanguages(object sender, RoutedEventArgs args)
        {
            LanguageOption source = sourceLanguage.SelectedItem as LanguageOption;
            LanguageOption target = targetLanguage.SelectedItem as LanguageOption;
            if (source == null || target == null)
            {
                return;
            }

            string resolvedSource = source.Code == "auto"
                ? TranslationService.DetectLanguage(translationSource.Text)
                : source.Code;
            string previousResult = translationResult.Text;
            string previousSource = translationSource.Text;
            SelectLanguage(sourceLanguage, target.Code);
            SelectLanguage(targetLanguage, resolvedSource);
            if (!string.IsNullOrWhiteSpace(previousResult))
            {
                translationSource.Text = previousResult;
                translationResult.Text = previousSource;
                translationCopyButton.IsEnabled = true;
            }
            UpdateTranslationDirection();
        }

        private void CopyTranslation(object sender, RoutedEventArgs args)
        {
            if (string.IsNullOrWhiteSpace(translationResult.Text))
            {
                SetTranslationStatus("当前没有可复制的译文", true);
                return;
            }
            try
            {
                Clipboard.SetText(translationResult.Text);
                SetTranslationStatus("译文已复制到剪贴板", false);
            }
            catch (Exception error)
            {
                SetTranslationStatus("复制失败 · " + error.Message, true);
            }
        }

        private static void SelectLanguage(ComboBox comboBox, string code)
        {
            foreach (object item in comboBox.Items)
            {
                LanguageOption option = item as LanguageOption;
                if (option != null && option.Code == code)
                {
                    comboBox.SelectedItem = option;
                    return;
                }
            }
        }

        internal override string Footer
        {
            get { return yandexWeb == null ? DefaultFooter : "Yandex 网页版 · 在网页内输入和复制"; }
        }

        internal override void OnThemeChanged()
        {
            if (yandexWeb != null) yandexWeb.SetDark(settings.DarkTheme);
        }

        protected override void Cleanup()
        {
            CloseYandexWeb();
            translationRequestVersion++;
            if (translationCancellation != null)
            {
                translationCancellation.Cancel();
                translationCancellation.Dispose();
                translationCancellation = null;
            }
            if (translationService != null)
            {
                translationService.Dispose();
                translationService = null;
            }
        }
    }
}
