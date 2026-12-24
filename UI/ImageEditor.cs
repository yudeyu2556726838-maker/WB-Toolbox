using System;
using System.Collections.Generic;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using Microsoft.Win32;
using WBToolbox.Native.Services;
using Forms = System.Windows.Forms;
using PixelSize = System.Drawing.Size;

namespace WBToolbox.Native.UI
{
    internal sealed class ImageEditor : Grid
    {
        private readonly Window owner;
        private readonly List<string> paths = new List<string>();
        private readonly ComboBox selection = Choice("预览图片");
        private readonly ComboBox fit = Choice("适配方式", "居中裁剪", "等比补边", "拉伸填满");
        private readonly ComboBox format = Choice("导出格式", "原格式", "JPG", "PNG", "BMP", "TIFF");
        private readonly TextBox quality = Field("JPG 品质", "92");
        private readonly TextBlock dimensions = UiFactory.MutedText("", 12);
        private readonly TextBlock status = UiFactory.MutedText("", 12);
        private readonly Button add = UiFactory.Button("＋ 添加图片", false);
        private readonly Button remove = UiFactory.Button("移除", false);
        private readonly Button clear = UiFactory.Button("清空", false);
        private readonly Button save = UiFactory.Button("导出图片", true);
        private readonly Button zip = UiFactory.Button("导出 ZIP", false);
        private readonly Button cancel = UiFactory.Button("取消导出", false);
        private readonly StackPanel empty = new StackPanel();
        private readonly DispatcherTimer previewTimer = new DispatcherTimer();
        private readonly StackPanel options = new StackPanel();
        private readonly Grid fileBar;
        private readonly Grid actions;
        private CancellationTokenSource export;
        private readonly ImageProcessor.PreviewCache previewCache = new ImageProcessor.PreviewCache();
        private CancellationTokenSource preview;
        private string previewPath;
        private bool syncing, closed, closeAfterExport;
        internal bool IsExporting { get { return export != null; } }
        internal Func<bool> ConfirmCancelExport { get; set; }
        private int previewVersion;

        internal readonly Image PreviewImage = new Image { Stretch = Stretch.Uniform };
        internal readonly TextBox PixelWidth = Field("宽度");
        internal readonly TextBox PixelHeight = Field("高度");
        internal readonly ComboBox Aspect = Choice("宽高比例", "自由尺寸", "3:4", "1:1", "4:5", "2:3", "4:3", "16:9", "9:16");
        internal int FileCount { get { return paths.Count; } }

        internal ImageEditor(Window owner)
        {
            this.owner = owner;
            Grid header = Columns(UiFactory.Text("图片编辑", 20, FontWeights.Bold), add, clear);
            Row(header);
            Row(BuildPreview(), 1, 128);
            fileBar = Columns(selection, remove);
            Row(fileBar);
            dimensions.HorizontalAlignment = HorizontalAlignment.Center;
            dimensions.TextAlignment = TextAlignment.Center;
            Row(dimensions);
            options.Children.Add(Pair("宽度 (px)", PixelWidth, "高度 (px)", PixelHeight));
            options.Children.Add(Pair("宽高比例", Aspect, "适配方式", fit));
            options.Children.Add(Pair("导出格式", format, "JPG 品质 (1–100)", quality));
            Row(options);
            status.TextTrimming = TextTrimming.CharacterEllipsis;
            status.MaxHeight = 39;
            Row(status);
            actions = Columns(save, zip);
            actions.ColumnDefinitions[1].Width = new GridLength(1, GridUnitType.Star);
            Row(actions);
            cancel.Visibility = Visibility.Collapsed;
            SetRow(cancel, GetRow(actions));
            cancel.Margin = actions.Margin;
            Children.Add(cancel);

            AllowDrop = true;
            PreviewDragOver += delegate(object sender, DragEventArgs e)
            {
                e.Effects = export == null && e.Data.GetDataPresent(DataFormats.FileDrop)
                    ? DragDropEffects.Copy : DragDropEffects.None;
                e.Handled = true;
            };
            PreviewDrop += delegate(object sender, DragEventArgs e)
            {
                string[] files = e.Data.GetData(DataFormats.FileDrop) as string[];
                if (files != null) AddFiles(files);
                e.Handled = true;
            };
            add.Click += delegate { Browse(); };
            clear.Click += delegate { paths.Clear(); UpdateSelection(-1); };
            remove.Click += delegate
            {
                int i = selection.SelectedIndex;
                if (i < 0) return;
                paths.RemoveAt(i);
                UpdateSelection(Math.Min(i, paths.Count - 1));
            };
            selection.SelectionChanged += delegate { if (!syncing) Refresh(); };
            Aspect.SelectionChanged += delegate { ApplyAspect(); };
            PixelWidth.TextChanged += delegate { AdjustDimension(true); };
            PixelHeight.TextChanged += delegate { AdjustDimension(false); };
            fit.SelectionChanged += delegate { Refresh(); };
            format.SelectionChanged += delegate { Refresh(); };
            quality.TextChanged += delegate { Refresh(); };
            save.Click += delegate { BeginExport(false); };
            zip.Click += delegate { BeginExport(true); };
            cancel.Click += delegate { CancelExport(); };
            previewTimer.Interval = TimeSpan.FromMilliseconds(160);
            previewTimer.Tick += delegate { RenderPreview(); };
            UpdateSelection(-1);
        }

        private Border BuildPreview()
        {
            var panel = new GlassBorder
            {
                CornerRadius = new CornerRadius(14), BorderThickness = new Thickness(1),
                Padding = new Thickness(7), Cursor = Cursors.Hand,
                ToolTip = "单击添加图片，或将图片拖到这里"
            };
            panel.SetResourceReference(Border.BackgroundProperty, UiFactory.InputBrush);
            panel.SetResourceReference(Border.BorderBrushProperty, UiFactory.InputBorderBrush);
            var holder = new Grid();
            // Keep full-size source pixels out of the layout measurement.
            var canvas = new Canvas { ClipToBounds = true };
            canvas.SizeChanged += delegate
            {
                PreviewImage.Width = canvas.ActualWidth;
                PreviewImage.Height = canvas.ActualHeight;
            };
            RenderOptions.SetBitmapScalingMode(PreviewImage, BitmapScalingMode.HighQuality);
            canvas.Children.Add(PreviewImage);
            holder.Children.Add(canvas);
            empty.VerticalAlignment = VerticalAlignment.Center;
            empty.HorizontalAlignment = HorizontalAlignment.Center;
            FrameworkElement icon = UiFactory.VectorIcon(AppIcon.Picture);
            icon.Width = icon.Height = 31;
            icon.Margin = new Thickness(0, 0, 0, 6);
            empty.Children.Add(icon);
            var label = UiFactory.Text("点击或拖入一张或多张图片", 14, FontWeights.SemiBold);
            label.TextAlignment = TextAlignment.Center;
            empty.Children.Add(label);
            var types = UiFactory.MutedText("JPG  /  PNG  /  BMP  /  TIFF", 12);
            types.TextAlignment = TextAlignment.Center;
            types.Margin = new Thickness(0, 4, 0, 0);
            empty.Children.Add(types);
            holder.Children.Add(empty);
            panel.Child = holder;
            panel.MouseLeftButtonUp += delegate { if (add.IsEnabled) Browse(); };
            return panel;
        }

        private void Browse()
        {
            var picker = new OpenFileDialog
            {
                Title = "选择一张或多张图片", Multiselect = true,
                Filter = "静态图片|*.jpg;*.jpeg;*.png;*.bmp;*.tif;*.tiff"
            };
            if (picker.ShowDialog(owner) == true) AddFiles(picker.FileNames);
        }

        internal void AddFiles(string[] files)
        {
            if (closed || export != null) return;
            var known = new HashSet<string>(paths, StringComparer.OrdinalIgnoreCase);
            int first = paths.Count;
            foreach (string path in files)
                if (ImageProcessor.Supports(path) && File.Exists(path) && known.Add(path))
                    paths.Add(path);
            if (paths.Count > first) UpdateSelection(first);
            if (paths.Count - first < files.Length)
                Report("已跳过重复、无效或不支持的文件。");
        }

        private void UpdateSelection(int index)
        {
            syncing = true;
            var names = new string[paths.Count];
            for (int i = 0; i < paths.Count; i++)
                names[i] = (i + 1) + " / " + paths.Count + "   " + Path.GetFileName(paths[i]);
            selection.ItemsSource = names;
            selection.SelectedIndex = index;
            syncing = false;
            bool any = paths.Count > 0;
            empty.Visibility = any ? Visibility.Collapsed : Visibility.Visible;
            fileBar.Visibility = any ? Visibility.Visible : Visibility.Collapsed;
            clear.IsEnabled = any;
            save.Content = paths.Count > 1 ? "导出 " + paths.Count + " 张" : "导出图片";
            Refresh();
        }

        private void ApplyAspect()
        {
            syncing = true;
            // Common portrait and landscape sizes; both dimensions stay editable.
            int[] widths = { 0, 900, 1200, 1080, 1000, 1200, 1920, 1080 };
            PixelWidth.Text = Aspect.SelectedIndex == 0 ? "" : widths[Aspect.SelectedIndex].ToString();
            syncing = false;
            if (Aspect.SelectedIndex == 0) PixelHeight.Clear();
            AdjustDimension(true);
        }

        private void AdjustDimension(bool widthChanged)
        {
            if (syncing) return;
            if (Aspect.SelectedIndex > 0)
            {
                string[] ratio = ((string)Aspect.SelectedItem).Split(':');
                int numerator = int.Parse(ratio[widthChanged ? 1 : 0]);
                int denominator = int.Parse(ratio[widthChanged ? 0 : 1]);
                TextBox other = widthChanged ? PixelHeight : PixelWidth;
                int value;
                syncing = true;
                other.Text = int.TryParse((widthChanged ? PixelWidth : PixelHeight).Text, out value) && value > 0
                    ? Math.Max(1, Math.Round((double)value * numerator / denominator, MidpointRounding.AwayFromZero)).ToString()
                    : "";
                syncing = false;
            }
            Refresh();
        }

        private static int Dimension(TextBox field)
        {
            if (string.IsNullOrWhiteSpace(field.Text)) return 0;
            int value;
            if (!int.TryParse(field.Text, out value) || value < 1 || value > 16384)
                throw new ArgumentException("宽高请留空或填写 1–16384 的整数。");
            return value;
        }

        private ImageOptions ReadOptions()
        {
            int w = Dimension(PixelWidth);
            int h = Dimension(PixelHeight);
            if (Aspect.SelectedIndex > 0 && (w == 0 || h == 0))
                throw new ArgumentException("请填写宽度或高度，另一边会按比例计算。");
            if ((long)w * h > 50000000) throw new ArgumentException("导出尺寸不能超过 5000 万像素。");
            int q = 92;
            if (quality.IsEnabled && (!int.TryParse(quality.Text, out q) || q < 1 || q > 100))
                throw new ArgumentException("JPG 品质请填写 1–100 的整数。");
            return new ImageOptions { Width = w, Height = h, Quality = q,
                Format = (ImageOutput)format.SelectedIndex, Fit = (ImageFit)fit.SelectedIndex };
        }

        private void Report(string message, bool error = false)
        {
            status.Text = message;
            status.ToolTip = message;
            status.SetResourceReference(TextBlock.ForegroundProperty, error ? UiFactory.DangerBrush : UiFactory.MutedBrush);
        }

        private void Refresh()
        {
            if (syncing || closed || export != null) return;
            StopPreview();
            bool any = selection.SelectedIndex >= 0;
            if (!any || previewPath != paths[selection.SelectedIndex]) PreviewImage.Source = null;
            if (!any && preview == null) previewCache.Clear();
            selection.ToolTip = any ? paths[selection.SelectedIndex] : null;
            fit.IsEnabled = PixelWidth.Text.Trim() != "" && PixelHeight.Text.Trim() != "";
            quality.IsEnabled = format.SelectedIndex == (int)ImageOutput.Jpeg ||
                (format.SelectedIndex == 0 && (!any || paths.Exists(p =>
                    p.EndsWith(".jpg", StringComparison.OrdinalIgnoreCase) ||
                    p.EndsWith(".jpeg", StringComparison.OrdinalIgnoreCase))));
            dimensions.Text = any ? "正在生成预览…" : "选择图片后，可在这里预览导出效果";
            try
            {
                ImageOptions settings = ReadOptions();
                if (!fit.IsEnabled)
                    Report("宽高留空保留原尺寸；只填一边时等比缩放。");
                else if (settings.Fit == ImageFit.Pad)
                    Report("补边颜色：JPG、BMP 为白色，PNG、TIFF 为透明。");
                else if (settings.Fit == ImageFit.Crop)
                    Report("居中裁剪会去掉画面边缘，保留原有物体比例。");
                else Report("拉伸填满画布，画面可能变形。");
                save.IsEnabled = zip.IsEnabled = any;
                if (any) previewTimer.Start();
            }
            catch (ArgumentException error)
            {
                PreviewImage.Source = null;
                dimensions.Text = "请检查导出设置";
                Report(error.Message, true);
                save.IsEnabled = zip.IsEnabled = false;
            }
        }

        private async void RenderPreview()
        {
            // Coalesce edits and decode at most one input at a time per editor.
            if (preview != null) return;
            previewTimer.Stop();
            if (closed || selection.SelectedIndex < 0 || export != null) return;
            int version = previewVersion;
            string path = paths[selection.SelectedIndex];
            preview = new CancellationTokenSource();
            var token = preview.Token;
            try
            {
                ImageOptions settings = ReadOptions();
                PixelSize target = new PixelSize();
                BitmapSource image = await Task.Run(() =>
                {
                    using (var bitmap = previewCache.Render(path, settings, 960, token, out target))
                    {
                        token.ThrowIfCancellationRequested();
                        return CopyPixels(bitmap);
                    }
                }, token);
                if (version != previewVersion || closed) return;
                PixelSize source = previewCache.Source;
                previewPath = path;
                PreviewImage.Source = image;
                dimensions.Text = string.Format("{0} × {1}  →  {2} × {3} px", source.Width, source.Height,
                    target.Width, target.Height);
            }
            catch (Exception error)
            {
                if (version != previewVersion || closed) return;
                PreviewImage.Source = null;
                dimensions.Text = "当前图片无法预览";
                Report(error.Message, true);
                if (paths.Count == 1) save.IsEnabled = zip.IsEnabled = false;
            }
            finally
            {
                preview.Dispose();
                preview = null;
                if (closed || paths.Count == 0) previewCache.Clear();
            }
        }

        private void StopPreview()
        {
            previewTimer.Stop();
            previewVersion++;
            if (preview != null) preview.Cancel();
        }

        // Copy the pixels once on the worker, without encoding and decoding a PNG.
        private static BitmapSource CopyPixels(System.Drawing.Bitmap bitmap)
        {
            var rect = new System.Drawing.Rectangle(0, 0, bitmap.Width, bitmap.Height);
            var data = bitmap.LockBits(rect, System.Drawing.Imaging.ImageLockMode.ReadOnly,
                System.Drawing.Imaging.PixelFormat.Format32bppArgb);
            try
            {
                var source = BitmapSource.Create(rect.Width, rect.Height, 96, 96, PixelFormats.Bgra32,
                    null, data.Scan0, data.Stride * rect.Height, data.Stride);
                source.Freeze();
                return source;
            }
            finally { bitmap.UnlockBits(data); }
        }

        private sealed class DialogOwner : Forms.IWin32Window
        {
            public IntPtr Handle { get; private set; }
            internal DialogOwner(Window window) { Handle = new WindowInteropHelper(window).Handle; }
        }

        private string Destination(bool archive, ImageOptions settings)
        {
            if (!archive && paths.Count > 1)
            {
                using (var picker = new Forms.FolderBrowserDialog { Description = "选择保存图片的文件夹（不会覆盖已有文件）" })
                    return picker.ShowDialog(new DialogOwner(owner)) == Forms.DialogResult.OK ? picker.SelectedPath : null;
            }
            string ext = archive ? ".zip" : ImageProcessor.Extension(paths[0], settings.Format);
            string name = paths.Count > 1 ? "图片批量导出" : Path.GetFileNameWithoutExtension(paths[0]) + "_edited";
            var dialog = new SaveFileDialog
            {
                Title = archive ? "导出 ZIP 压缩包" : "另存为图片",
                Filter = (archive ? "ZIP 压缩包" : "图片") + "|*" + ext,
                FileName = name + ext, DefaultExt = ext, AddExtension = true, OverwritePrompt = false
            };
            dialog.FileOk += delegate(object sender, System.ComponentModel.CancelEventArgs args)
            {
                string error = null;
                if (!string.Equals(Path.GetExtension(dialog.FileName), ext, StringComparison.OrdinalIgnoreCase))
                    error = "请使用 " + ext + " 扩展名，或返回编辑器更改导出格式。";
                else if (File.Exists(dialog.FileName)) error = "文件已存在，请换一个名称。";
                if (error == null) return;
                args.Cancel = true;
                MessageBox.Show(error, "请选择新文件名", MessageBoxButton.OK, MessageBoxImage.Information);
            };
            return dialog.ShowDialog(owner) == true ? dialog.FileName : null;
        }

        private async void BeginExport(bool archive)
        {
            if (export != null || closed || paths.Count == 0) return;
            try
            {
                ImageOptions settings = ReadOptions();
                string destination = Destination(archive, settings);
                if (destination == null) return;
                await ExportAsync(archive, destination);
            }
            catch (Exception error) { Report(error.Message, true); }
        }

        internal async Task ExportAsync(bool archive, string destination)
        {
            if (export != null || closed || paths.Count == 0) return;
            ImageOptions settings = ReadOptions();
            string[] files = paths.ToArray();
            var current = new CancellationTokenSource();
            export = current;
            if (preview != null || previewTimer.IsEnabled) PreviewImage.Source = null;
            StopPreview();
            options.IsEnabled = fileBar.IsEnabled = clear.IsEnabled = add.IsEnabled = false;
            actions.Visibility = Visibility.Collapsed;
            cancel.Visibility = Visibility.Visible;
            cancel.IsEnabled = true;
            Report("正在处理 0 / " + files.Length);
            try
            {
                Action<int, string> progress = (count, file) => Dispatcher.BeginInvoke(new Action(delegate
                {
                    if (export == current && !current.IsCancellationRequested)
                        Report("正在处理 " + count + " / " + files.Length + " · " + file);
                }));
                ImageExportResult result = await Task.Run(() =>
                    ImageExporter.Export(files, settings, destination, archive, progress, current.Token));
                string message = (result.Cancelled ? "已取消 · " : "") + "已导出 " + result.Succeeded + " / " + files.Length + " 张";
                if (result.Errors.Count > 0)
                {
                    Report(message + " · 失败 " + result.Errors.Count + " 张：" + result.Errors[0], true);
                    status.ToolTip = string.Join(Environment.NewLine, result.Errors);
                }
                else
                {
                    Report(message + (result.Succeeded > 0 ? " · " + Path.GetFileName(destination) : ""));
                    if (result.Succeeded > 0) status.ToolTip = destination;
                }
            }
            finally
            {
                export = null;
                current.Dispose();
                options.IsEnabled = fileBar.IsEnabled = clear.IsEnabled = add.IsEnabled = true;
                cancel.Visibility = Visibility.Collapsed;
                actions.Visibility = Visibility.Visible;
                if (!closed && closeAfterExport) owner.Close();
                else if (!closed && PreviewImage.Source == null) previewTimer.Start();
            }
        }

        private void CancelExport()
        {
            if (export == null) return;
            cancel.IsEnabled = false;
            Report("正在取消，已保存的单张图片将保留。");
            export.Cancel();
        }

        internal bool TryClose()
        {
            if (export != null)
            {
                if (closeAfterExport) return false;
                bool cancel = ConfirmCancelExport != null ? ConfirmCancelExport() :
                    MessageBox.Show(owner, "图片仍在导出，取消导出并关闭窗口？",
                        "图片编辑", MessageBoxButton.YesNo, MessageBoxImage.Question, MessageBoxResult.No) == MessageBoxResult.Yes;
                if (!cancel) return false;
                if (export != null)
                {
                    closeAfterExport = true;
                    CancelExport();
                    return false;
                }
            }
            return true;
        }

        internal void Shutdown()
        {
            closed = true;
            StopPreview();
            if (preview == null) previewCache.Dispose();
            if (export != null) export.Cancel();
        }

        private static ComboBox Choice(string name, params string[] values)
        {
            ComboBox box = UiFactory.ComboBox();
            AutomationProperties.SetName(box, name);
            box.MinHeight = 33;
            box.FontSize = 13;
            if (values.Length != 0)
            {
                box.ItemsSource = values;
                box.SelectedIndex = 0;
            }
            return box;
        }

        private static TextBox Field(string name, string value = "")
        {
            TextBox box = UiFactory.TextBox(value);
            AutomationProperties.SetName(box, name);
            box.Padding = new Thickness(9, 5, 9, 5);
            box.FontSize = 15;
            box.MinHeight = 33;
            return box;
        }

        private static Grid Columns(params FrameworkElement[] items)
        {
            var grid = new Grid();
            for (int i = 0; i < items.Length; ++i)
            {
                grid.ColumnDefinitions.Add(new ColumnDefinition { Width = i == 0
                    ? new GridLength(1, GridUnitType.Star) : GridLength.Auto });
                FrameworkElement item = items[i];
                item.VerticalAlignment = VerticalAlignment.Center;
                if (i > 0) item.Margin = new Thickness(8, 0, 0, 0);
                SetColumn(item, i);
                grid.Children.Add(item);
            }
            return grid;
        }

        private static Grid Pair(string name, Control first, string otherName, Control second)
        {
            var a = new StackPanel();
            var b = new StackPanel();
            a.Children.Add(UiFactory.Text(name, 13, FontWeights.SemiBold));
            b.Children.Add(UiFactory.Text(otherName, 13, FontWeights.SemiBold));
            first.Margin = second.Margin = new Thickness(0, 4, 0, 0);
            a.Children.Add(first);
            b.Children.Add(second);
            Grid pair = Columns(a, b);
            pair.ColumnDefinitions[1].Width = new GridLength(1, GridUnitType.Star);
            pair.Margin = new Thickness(0, 0, 0, 8);
            return pair;
        }

        private void Row(FrameworkElement item, int weight = 0, int minimum = 0)
        {
            SetRow(item, RowDefinitions.Count);
            if (RowDefinitions.Count > 0 && item != status) item.Margin = new Thickness(0, 8, 0, 0);
            RowDefinitions.Add(new RowDefinition { Height = weight > 0
                ? new GridLength(weight, GridUnitType.Star) : GridLength.Auto, MinHeight = minimum });
            Children.Add(item);
        }
    }
}
