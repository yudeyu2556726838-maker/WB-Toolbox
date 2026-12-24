using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.IO;
using System.Runtime.InteropServices;
using System.Threading;

namespace WBToolbox.Native.Services
{
    internal enum ImageOutput { Original, Jpeg, Png, Bmp, Tiff }
    internal enum ImageFit { Crop, Pad, Stretch }

    internal sealed class ImageOptions
    {
        public int Width;
        public int Height;
        public int Quality = 92;
        public ImageOutput Format;
        public ImageFit Fit;
    }

    internal static class ImageProcessor
    {
        private const int MaxEdge = 16384;
        private const long MaxPixels = 50000000;
        private const long MaxFileBytes = 128L * 1024 * 1024;

        private static ImageOutput InputFormat(string path)
        {
            if (string.IsNullOrWhiteSpace(path)) return ImageOutput.Original;
            switch (Path.GetExtension(path).ToLowerInvariant())
            {
                case ".jpg": case ".jpeg": return ImageOutput.Jpeg;
                case ".png": return ImageOutput.Png;
                case ".bmp": return ImageOutput.Bmp;
                case ".tif": case ".tiff": return ImageOutput.Tiff;
                default: return ImageOutput.Original;
            }
        }

        internal static bool Supports(string path)
        {
            return InputFormat(path) != ImageOutput.Original;
        }

        internal static string Extension(string path, ImageOutput format)
        {
            switch (format)
            {
                case ImageOutput.Original:
                    if (!Supports(path)) throw new InvalidDataException("仅支持 JPG、PNG、BMP 和 TIFF 图片");
                    return Path.GetExtension(path).ToLowerInvariant();
                case ImageOutput.Jpeg: return ".jpg";
                case ImageOutput.Png: return ".png";
                case ImageOutput.Bmp: return ".bmp";
                case ImageOutput.Tiff: return ".tiff";
                default: throw new ArgumentException("请选择有效的图片格式");
            }
        }

        private static void ValidateSize(int width, int height, string label)
        {
            if (width < 1 || height < 1 || width > MaxEdge || height > MaxEdge ||
                (long)width * height > MaxPixels)
                throw new ArgumentException(label + "每边须为 1–16384 像素，总像素不能超过 5000 万");
        }

        private static int RoundPixels(double value)
        {
            return Math.Max(1, (int)Math.Round(value, MidpointRounding.AwayFromZero));
        }

        internal static Size TargetSize(int sourceWidth, int sourceHeight, ImageOptions options)
        {
            if (options == null) throw new ArgumentNullException("options");
            ValidateSize(sourceWidth, sourceHeight, "原图");
            int width = options.Width;
            int height = options.Height;
            if (width < 0 || height < 0 || width > MaxEdge || height > MaxEdge)
                throw new ArgumentException("宽高请留空或填写 1–16384 的整数");
            if (width == 0 && height == 0) return new Size(sourceWidth, sourceHeight);
            if (width == 0) width = RoundPixels((double)height * sourceWidth / sourceHeight);
            if (height == 0) height = RoundPixels((double)width * sourceHeight / sourceWidth);
            ValidateSize(width, height, "导出图片");
            return new Size(width, height);
        }

        internal static void Write(string path, ImageOptions options, Stream destination, CancellationToken token)
        {
            ImageOutput output = ValidateOptions(path, options);
            Decode(path, token, delegate(Image image)
            {
                Size target = TargetSize(image.Width, image.Height, options);
                bool alpha = HasAlpha(output);
                using (var bitmap = new Bitmap(target.Width, target.Height,
                    alpha ? PixelFormat.Format32bppArgb : PixelFormat.Format24bppRgb))
                {
                    Draw(image, bitmap, target, EffectiveFit(options), alpha);
                    token.ThrowIfCancellationRequested();
                    if (output == ImageOutput.Jpeg) SaveJpeg(bitmap, destination, options.Quality);
                    else bitmap.Save(destination, NativeFormat(output));
                }
            });
        }

        // One worker per editor, one oriented thumbnail (at most 9 MiB), no open files.
        // Full-resolution exports always read the original, never the thumbnail.
        internal sealed class PreviewCache : IDisposable
        {
            private Bitmap thumbnail;
            private string filename;
            private long length;
            private DateTime modified;
            internal Size Source { get; private set; }
            internal int DecodeCount { get; private set; }

            internal Bitmap Render(string path, ImageOptions options, int maxEdge, CancellationToken token, out Size target)
            {
                token.ThrowIfCancellationRequested();
                if (maxEdge < 1 || maxEdge > 1536) throw new ArgumentOutOfRangeException("maxEdge");
                ImageOutput output = ValidateOptions(path, options);
                EnsureThumbnail(path, token);
                token.ThrowIfCancellationRequested();
                target = TargetSize(Source.Width, Source.Height, options);
                return RenderBitmap(thumbnail, target, maxEdge, EffectiveFit(options), HasAlpha(output));
            }

            private void EnsureThumbnail(string path, CancellationToken token)
            {
                var file = new FileInfo(path);
                if (thumbnail != null && string.Equals(filename, file.FullName, StringComparison.OrdinalIgnoreCase)
                    && file.Length == length && file.LastWriteTimeUtc == modified) return;
                Clear();
                length = file.Length;
                modified = file.LastWriteTimeUtc;
                filename = file.FullName;
                Decode(path, token, delegate(Image image)
                {
                    Source = image.Size;
                    thumbnail = RenderBitmap(image, Source, 1536, ImageFit.Stretch, true);
                    DecodeCount++;
                });
            }

            private static Bitmap RenderBitmap(Image image, Size target, int edge, ImageFit fit, bool alpha)
            {
                double scale = Math.Min(1, (double)edge / Math.Max(target.Width, target.Height));
                var canvas = new Bitmap(RoundPixels(target.Width * scale), RoundPixels(target.Height * scale),
                    PixelFormat.Format32bppArgb);
                try
                {
                    Draw(image, canvas, target, fit, alpha);
                    return canvas;
                }
                catch
                {
                    canvas.Dispose();
                    throw;
                }
            }

            internal void Clear()
            {
                if (thumbnail != null) thumbnail.Dispose();
                thumbnail = null;
            }

            public void Dispose() { Clear(); }
        }

        private static bool HasAlpha(ImageOutput output)
        {
            return output == ImageOutput.Png || output == ImageOutput.Tiff;
        }

        private static ImageFit EffectiveFit(ImageOptions options)
        {
            return options.Width == 0 || options.Height == 0 ? ImageFit.Stretch : options.Fit;
        }

        private static ImageOutput ValidateOptions(string path, ImageOptions options)
        {
            if (options == null) throw new ArgumentNullException("options");
            if (options.Quality < 1 || options.Quality > 100)
                throw new ArgumentException("JPEG 品质须为 1–100");
            if (!Enum.IsDefined(typeof(ImageFit), options.Fit))
                throw new ArgumentException("请选择有效的适配方式");
            ImageOutput input = InputFormat(path);
            if (input == ImageOutput.Original)
                throw new InvalidDataException("仅支持 JPG、PNG、BMP 和 TIFF 图片");
            if (!Enum.IsDefined(typeof(ImageOutput), options.Format))
                throw new ArgumentException("请选择有效的图片格式");
            return options.Format == ImageOutput.Original ? input : options.Format;
        }

        private static void Decode(string path, CancellationToken token, Action<Image> process)
        {
            token.ThrowIfCancellationRequested();
            ImageOutput input = InputFormat(path);
            using (var file = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read))
            {
                if (file.Length > MaxFileBytes) throw new InvalidDataException("单张原图不能超过 128 MB");
                if (input == ImageOutput.Png && IsAnimatedPng(file))
                    throw new InvalidDataException("不支持动态 PNG，请先导出静态图片");
                using (Image image = OpenImage(file))
                {
                    if (image.RawFormat.Guid != NativeFormat(input).Guid)
                        throw new InvalidDataException("文件内容与图片扩展名不符");
                    ValidateSize(image.Width, image.Height, "原图");
                    if (input == ImageOutput.Tiff && image.GetFrameCount(FrameDimension.Page) > 1)
                        throw new InvalidDataException("不支持多页 TIFF，请先拆分成单张图片");
                    token.ThrowIfCancellationRequested();
                    ApplyOrientation(image);
                    token.ThrowIfCancellationRequested();
                    process(image);
                }
            }
        }

        private static Image OpenImage(Stream stream)
        {
            try
            {
                // Delay full pixel decoding until the dimensions have been checked.
                return Image.FromStream(stream, false, false);
            }
            catch (Exception error)
            {
                if (!(error is ArgumentException || error is OutOfMemoryException || error is ExternalException))
                    throw;
                throw new InvalidDataException("无法读取图片，文件可能损坏或格式不受支持", error);
            }
        }

        // GDI+ silently flattens APNG to frame one. Check for acTL before the first IDAT.
        private static bool IsAnimatedPng(Stream file)
        {
            byte[] header = new byte[8];
            file.Position = 8;
            while (file.Read(header, 0, header.Length) == header.Length)
            {
                if (header[4] == 'I' && header[5] == 'D' && header[6] == 'A' && header[7] == 'T') break;
                if (header[4] == 'a' && header[5] == 'c' && header[6] == 'T' && header[7] == 'L') return true;
                long size = ((long)header[0] << 24) + (header[1] << 16) + (header[2] << 8) + header[3];
                file.Position += size + 4;
            }
            file.Position = 0;
            return false;
        }

        private static void ApplyOrientation(Image image)
        {
            const int orientationId = 0x0112;
            if (Array.IndexOf(image.PropertyIdList, orientationId) < 0) return;
            byte[] value = image.GetPropertyItem(orientationId).Value;
            if (value == null || value.Length < 2) return;
            switch (value[0] == 0 ? value[1] : value[0])
            {
                case 2: image.RotateFlip(RotateFlipType.RotateNoneFlipX); break;
                case 3: image.RotateFlip(RotateFlipType.Rotate180FlipNone); break;
                case 4: image.RotateFlip(RotateFlipType.RotateNoneFlipY); break;
                case 5: image.RotateFlip(RotateFlipType.Rotate90FlipX); break;
                case 6: image.RotateFlip(RotateFlipType.Rotate90FlipNone); break;
                case 7: image.RotateFlip(RotateFlipType.Rotate270FlipX); break;
                case 8: image.RotateFlip(RotateFlipType.Rotate270FlipNone); break;
            }
        }

        private static void Draw(Image image, Bitmap bitmap, Size target, ImageFit fit, bool alpha)
        {
            var src = new RectangleF(0, 0, image.Width, image.Height);
            var dst = new Rectangle(0, 0, bitmap.Width, bitmap.Height);
            if (fit == ImageFit.Crop)
            {
                double scale = Math.Min((double)image.Width / target.Width, (double)image.Height / target.Height);
                src.Width = (float)(scale * target.Width);
                src.Height = (float)(scale * target.Height);
                src.X = (image.Width - src.Width) / 2;
                src.Y = (image.Height - src.Height) / 2;
            }
            else if (fit == ImageFit.Pad)
            {
                double scale = Math.Min((double)dst.Width / image.Width, (double)dst.Height / image.Height);
                dst.Width = RoundPixels(scale * image.Width);
                dst.Height = RoundPixels(scale * image.Height);
                dst.X = (bitmap.Width - dst.Width) / 2;
                dst.Y = (bitmap.Height - dst.Height) / 2;
            }
            using (Graphics graphics = Graphics.FromImage(bitmap))
            using (var attributes = new ImageAttributes())
            {
                graphics.Clear(alpha ? Color.Transparent : Color.White);
                graphics.CompositingMode = alpha ? CompositingMode.SourceCopy : CompositingMode.SourceOver;
                graphics.InterpolationMode = InterpolationMode.HighQualityBicubic;
                graphics.PixelOffsetMode = PixelOffsetMode.Half;
                attributes.SetWrapMode(WrapMode.TileFlipXY);
                graphics.DrawImage(image, dst, src.X, src.Y, src.Width, src.Height, GraphicsUnit.Pixel, attributes);
            }
        }

        private static ImageFormat NativeFormat(ImageOutput format)
        {
            switch (format)
            {
                case ImageOutput.Jpeg: return ImageFormat.Jpeg;
                case ImageOutput.Png: return ImageFormat.Png;
                case ImageOutput.Bmp: return ImageFormat.Bmp;
                case ImageOutput.Tiff: return ImageFormat.Tiff;
                default: throw new ArgumentException("请选择有效的图片格式");
            }
        }

        private static void SaveJpeg(Bitmap bitmap, Stream destination, int quality)
        {
            ImageCodecInfo codec = Array.Find(ImageCodecInfo.GetImageEncoders(),
                item => item.FormatID == ImageFormat.Jpeg.Guid);
            if (codec == null) throw new InvalidOperationException("此系统未提供 JPEG 编码器");
            using (var parameters = new EncoderParameters(1))
            {
                parameters.Param[0] = new EncoderParameter(Encoder.Quality, (long)quality);
                bitmap.Save(destination, codec, parameters);
            }
        }
    }
}
