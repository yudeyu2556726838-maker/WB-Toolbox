using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Imaging;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Threading;
using WBToolbox.Native.Services;

namespace WBToolbox.Native.Tests
{
    internal static class ImageTests
    {
        private static void Check(bool condition, string message)
        {
            if (!condition) throw new InvalidOperationException(message);
        }

        private static void ExpectFailure<T>(Action action, string message) where T : Exception
        {
            try { action(); }
            catch (T) { return; }
            throw new InvalidOperationException(message);
        }

        private static int Main()
        {
            string root = Path.Combine(Path.GetTempPath(), "WBToolbox-ImageTests-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(root);
            try
            {
                string first = Path.Combine(root, "商品.png");
                string second = Path.Combine(root, "商品.bmp");
                // A square centre crop keeps only the blue band; stretch keeps both side bands.
                using (var sample = new Bitmap(64, 32))
                {
                    using (var g = Graphics.FromImage(sample))
                    {
                        g.Clear(Color.Blue);
                        g.FillRectangle(Brushes.Red, 0, 0, 16, 32);
                        g.FillRectangle(Brushes.Lime, 48, 0, 16, 32);
                    }
                    sample.Save(first, ImageFormat.Png);
                }
                using (var portrait = new Bitmap(32, 64)) portrait.Save(second, ImageFormat.Bmp);
                byte[] original = File.ReadAllBytes(first);
                byte[] other = File.ReadAllBytes(second);
                TestSizing(first);
                TestSingle(first, root);
                TestBatch(new[] { first, second }, root);
                BenchmarkPreview(root);
                TestManyImages(root);
                Check(original.SequenceEqual(File.ReadAllBytes(first)) && other.SequenceEqual(File.ReadAllBytes(second)),
                    "Source file was changed");
                Console.WriteLine("PASS: image inputs preserved");
                return 0;
            }
            catch (Exception error)
            {
                Console.Error.WriteLine(error);
                return 1;
            }
            finally
            {
                Directory.Delete(root, true);
            }
        }

        private static void BenchmarkPreview(string root)
        {
            string path = Path.Combine(root, "preview.jpg");
            using (var image = new Bitmap(4096, 3072))
            using (var g = Graphics.FromImage(image))
            {
                g.Clear(Color.SteelBlue);
                for (int x = 0; x < image.Width; x += 35)
                    g.FillEllipse(Brushes.PaleGoldenrod, x, x % 1100, 340, 1400);
                image.Save(path, ImageFormat.Jpeg);
            }
            var options = new ImageOptions { Height = 1200 };
            var watch = Stopwatch.StartNew();
            using (var cache = new ImageProcessor.PreviewCache())
            {
                Size target;
                for (int i = 0; i < 12; i++)
                {
                    options.Width = 840 + i * 10;
                    using (var bitmap = cache.Render(path, options, 960, CancellationToken.None, out target))
                        Check(bitmap.Height == 960 && cache.Source.Width == 4096 && target.Width == options.Width,
                            "Repeated preview size");
                }
                Check(cache.DecodeCount == 1, "Preview must reuse the source thumbnail");
                Console.WriteLine("PASS: 12 preview renders on 4096x3072 JPG, one decode: {0}ms", watch.ElapsedMilliseconds);
                File.SetLastWriteTimeUtc(path, File.GetLastWriteTimeUtc(path).AddSeconds(2));
                using (cache.Render(path, options, 960, CancellationToken.None, out target))
                    Check(cache.DecodeCount == 2, "Modified input must invalidate thumbnail");
            }
        }

        private static void TestManyImages(string root)
        {
            string folder = Directory.CreateDirectory(Path.Combine(root, "many")).FullName;
            string[] files = new string[120];
            for (int i = 0; i < files.Length; i++)
            {
                files[i] = Path.Combine(folder, "item" + i + ".jpg");
                using (var image = new Bitmap(1024, 768))
                    image.Save(files[i], ImageFormat.Jpeg);
            }
            string zip = Path.Combine(root, "many.zip");
            var options = new ImageOptions { Width = 360, Height = 480, Format = ImageOutput.Jpeg };
            int processed = 0;
            var watch = Stopwatch.StartNew();
            var result = ImageExporter.Export(files, options, zip, true,
                (count, name) => Check(count == ++processed, "Skipped progress"), CancellationToken.None);
            watch.Stop();
            Check(result.Succeeded == files.Length && result.Errors.Count == 0 && processed == files.Length, "Batch incomplete");
            using (var archive = new ZipArchive(File.OpenRead(zip), ZipArchiveMode.Read))
                Check(archive.Entries.Count == files.Length && archive.Entries.All(item => item.Length > 0),
                    "Batch missing entries");
            Console.WriteLine("PASS: {0} JPGs 1024x768 to 360x480 ZIP: {1}ms", files.Length, watch.ElapsedMilliseconds);
        }

        private static void TestSizing(string input)
        {
            Check(ImageProcessor.TargetSize(64, 32, new ImageOptions()) == new Size(64, 32), "Original dimensions");
            Check(ImageProcessor.TargetSize(64, 32, new ImageOptions { Width = 48 }) == new Size(48, 24), "Auto height");
            Check(ImageProcessor.TargetSize(64, 32, new ImageOptions { Height = 8 }) == new Size(16, 8), "Auto width");
            ExpectFailure<ArgumentException>(() => ImageProcessor.TargetSize(64, 32,
                new ImageOptions { Width = -1 }), "Negative width accepted");
            ExpectFailure<ArgumentException>(() => ImageProcessor.TargetSize(64, 32,
                new ImageOptions { Width = 16000, Height = 16000 }), "Unsafe pixel count accepted");

            var options = new ImageOptions { Width = 128, Height = 128, Fit = ImageFit.Crop, Format = ImageOutput.Png };
            Size target;
            using (var cache = new ImageProcessor.PreviewCache())
            using (var preview = cache.Render(input, options, 32, CancellationToken.None, out target))
            {
                Check(cache.Source == new Size(64, 32) && target == new Size(128, 128), "Incorrect preview size labels");
                Check(preview.Size == new Size(32, 32) && preview.GetPixel(3, 16).B > 235,
                    "Preview does not reflect crop or preview bound");
            }
            Console.WriteLine("PASS: image sizing, limits and preview");
        }

        private static void TestSingle(string input, string root)
        {
            var options = new ImageOptions { Width = 32, Height = 32 };
            foreach (ImageOutput output in Enum.GetValues(typeof(ImageOutput)))
            {
                options.Format = output;
                options.Fit = output == ImageOutput.Jpeg || output == ImageOutput.Png
                    ? ImageFit.Pad : output == ImageOutput.Bmp ? ImageFit.Stretch : ImageFit.Crop;
                string path = Path.Combine(root, output + ImageProcessor.Extension(input, output));
                var result = ImageExporter.Export(new[] { input }, options, path, false, null, CancellationToken.None);
                Check(result.Succeeded == 1 && result.Errors.Count == 0, "Single export: " + output);
                using (var image = new Bitmap(path))
                {
                    var expected = output == ImageOutput.Jpeg ? ImageFormat.Jpeg :
                        output == ImageOutput.Bmp ? ImageFormat.Bmp : output == ImageOutput.Tiff ? ImageFormat.Tiff : ImageFormat.Png;
                    Check(image.Size == new Size(32, 32) && image.RawFormat.Guid == expected.Guid, "File format: " + output);
                    Color left = image.GetPixel(3, 16), right = image.GetPixel(28, 16), top = image.GetPixel(16, 2);
                    if (options.Fit == ImageFit.Crop)
                        Check(left.B > 235 && right.B > 235, "Crop must be centred");
                    else
                        Check(left.R > 220 && right.G > 220, "Horizontal content lost");
                    if (output == ImageOutput.Png) Check(top.A == 0, "PNG padding is not transparent");
                    if (output == ImageOutput.Jpeg) Check(top.R > 230 && top.G > 230 && top.B > 230, "JPEG padding is not white");
                    if (output == ImageOutput.Bmp) Check(top.B > 235 && top.R < 20, "Stretch introduced padding");
                }
            }
            ExpectFailure<IOException>(() => ImageExporter.Export(new[] { input }, new ImageOptions(), input,
                false, null, CancellationToken.None), "Existing image was overwritten");
            Console.WriteLine("PASS: image formats and crop, pad, stretch");
        }

        private static void TestBatch(string[] inputs, string root)
        {
            var options = new ImageOptions { Format = ImageOutput.Png, Width = 16 };
            string folder = Directory.CreateDirectory(Path.Combine(root, "output")).FullName;
            string existing = Path.Combine(folder, "商品_edited.png");
            File.WriteAllText(existing, "keep");
            string broken = Path.Combine(root, "broken.png");
            File.WriteAllText(broken, "not an image");
            var result = ImageExporter.Export(new[] { inputs[0], broken, inputs[1] }, options, folder,
                false, null, CancellationToken.None);
            Check(result.Succeeded == 2 && result.Errors.Count == 1, "Batch stopped on corrupt input");
            Check(File.ReadAllText(existing) == "keep" && Directory.GetFiles(folder).Length == 3, "Folder naming collision");
            foreach (string output in Directory.GetFiles(folder).Where(path => path != existing))
            {
                using (var image = new Bitmap(output))
                    Check(image.Width == 16 && image.RawFormat.Guid == ImageFormat.Png.Guid, "Folder output unreadable");
            }

            string zip = Path.Combine(root, "batch.zip");
            result = ImageExporter.Export(inputs, options, zip, true, null, CancellationToken.None);
            Check(result.Succeeded == 2 && result.Errors.Count == 0, "Batch ZIP failed");
            using (var archive = new ZipArchive(File.OpenRead(zip), ZipArchiveMode.Read))
            {
                var names = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                var sizes = new HashSet<Size>();
                foreach (ZipArchiveEntry entry in archive.Entries)
                {
                    Check(entry.FullName == entry.Name && names.Add(entry.Name), "Nested or duplicate ZIP entry");
                    using (var data = new MemoryStream())
                    {
                        using (var stream = entry.Open()) stream.CopyTo(data);
                        data.Position = 0;
                        using (var image = new Bitmap(data)) sizes.Add(image.Size);
                    }
                }
                Check(names.Count == 2 && sizes.SetEquals(new[] { new Size(16, 8), new Size(16, 32) }),
                    "ZIP entries did not preserve per-image proportions");
            }
            byte[] previous = File.ReadAllBytes(zip);
            ExpectFailure<IOException>(() => ImageExporter.Export(inputs, options, zip, true, null, CancellationToken.None),
                "Existing ZIP was overwritten");
            Check(previous.SequenceEqual(File.ReadAllBytes(zip)), "Existing ZIP changed");
            using (var cancellation = new CancellationTokenSource())
            {
                string cancelled = Path.Combine(root, "cancelled.zip");
                result = ImageExporter.Export(inputs, options, cancelled, true,
                    (count, name) => { if (count == 1) cancellation.Cancel(); }, cancellation.Token);
                Check(result.Cancelled && result.Succeeded == 0 && !File.Exists(cancelled), "Partial ZIP kept after cancellation");
            }
            Console.WriteLine("PASS: folder and ZIP batches, duplicate names, corrupt input and cancellation");
        }
    }
}
