using System;
using System.Collections.Generic;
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
            Size source, target;
            byte[] bytes = ImageProcessor.Preview(input, options, 32, out source, out target);
            Check(source == new Size(64, 32) && target == new Size(128, 128), "Incorrect preview size labels");
            using (var stream = new MemoryStream(bytes))
            using (var preview = new Bitmap(stream))
            {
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
