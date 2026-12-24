using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Text;
using System.Threading;

namespace WBToolbox.Native.Services
{
    internal sealed class ImageExportResult
    {
        public int Succeeded;
        public readonly List<string> Errors = new List<string>();
        public bool Cancelled;
    }

    internal static class ImageExporter
    {
        internal static ImageExportResult Export(string[] files, ImageOptions options,
            string destination, bool zip, Action<int, string> progress, CancellationToken token)
        {
            if (files == null || files.Length == 0) throw new ArgumentException("请先选择图片");
            if (options == null) throw new ArgumentNullException("options");
            if (string.IsNullOrWhiteSpace(destination)) throw new ArgumentException("请选择导出位置");

            destination = Path.GetFullPath(destination);
            bool folder = !zip && files.Length > 1;
            string directory = folder ? destination : Path.GetDirectoryName(destination);
            if (!folder && Exists(destination)) throw new IOException("目标已存在，请换一个文件名");
            if (!Directory.Exists(directory)) throw new DirectoryNotFoundException("导出文件夹不存在");

            var result = new ImageExportResult();
            try
            {
                token.ThrowIfCancellationRequested();
                using (var package = zip ? new PendingFile(directory) : null)
                {
                    using (var archive = zip
                        ? new ZipArchive(package.Stream, ZipArchiveMode.Create, true, Encoding.UTF8) : null)
                    {
                        var names = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                        for (int i = 0; i < files.Length; i++)
                        {
                            token.ThrowIfCancellationRequested();
                            string path = files[i];
                            string fileName = Path.GetFileName(path);
                            if (ExportOne(path, options, directory, folder ? null : destination,
                                archive, names, result.Errors, token))
                                result.Succeeded++;
                            if (progress != null) progress(i + 1, fileName);
                        }
                    }
                    if (zip && result.Succeeded > 0)
                    {
                        token.ThrowIfCancellationRequested();
                        package.Publish(destination);
                    }
                }
            }
            catch (OperationCanceledException)
            {
                if (!token.IsCancellationRequested) throw;
                result.Cancelled = true;
                // Only individual image files are committed before the whole run completes.
                if (zip) result.Succeeded = 0;
            }
            return result;
        }

        private static bool ExportOne(string path, ImageOptions options, string directory,
            string destination, ZipArchive archive, HashSet<string> names, List<string> errors,
            CancellationToken token)
        {
            // Encoders need a seekable stream. Stage one image at a time, so a corrupt
            // source never creates an empty archive entry or a partial output image.
            using (var image = new PendingFile(directory))
            {
                string name;
                try
                {
                    ImageProcessor.Write(path, options, image.Stream, token);
                    token.ThrowIfCancellationRequested();
                    if (archive == null && destination != null)
                    {
                        image.Publish(destination);
                        return true;
                    }
                    name = UniqueName(path, options, archive == null ? directory : null, names);
                    if (archive == null)
                    {
                        image.Publish(Path.Combine(directory, name));
                        return true;
                    }
                }
                catch (OperationCanceledException) { throw; }
                catch (Exception error)
                {
                    errors.Add(Path.GetFileName(path) + "：" + error.Message);
                    return false;
                }

                // Once an entry is open, a write error invalidates the entire ZIP.
                image.Stream.Position = 0;
                using (Stream entry = archive.CreateEntry(name, CompressionLevel.Fastest).Open())
                {
                    byte[] buffer = new byte[81920];
                    int count;
                    while ((count = image.Stream.Read(buffer, 0, buffer.Length)) > 0)
                    {
                        token.ThrowIfCancellationRequested();
                        entry.Write(buffer, 0, count);
                    }
                }
                return true;
            }
        }

        private static string UniqueName(string path, ImageOptions options, string directory,
            HashSet<string> names)
        {
            string stem = Path.GetFileNameWithoutExtension(path) + "_edited";
            string extension = ImageProcessor.Extension(path, options.Format);
            for (int i = 1; ; i++)
            {
                string candidate = stem + (i == 1 ? "" : "_" + i) + extension;
                if (directory != null && Exists(Path.Combine(directory, candidate))) continue;
                if (names.Add(candidate)) return candidate;
            }
        }

        private static bool Exists(string path)
        {
            return File.Exists(path) || Directory.Exists(path);
        }

        // CreateNew owns the temporary file; same-directory Move never overwrites
        // a destination that appeared after the initial existence check.
        private sealed class PendingFile : IDisposable
        {
            private string path;
            internal readonly FileStream Stream;

            internal PendingFile(string directory)
            {
                path = Path.Combine(directory, Path.GetRandomFileName());
                Stream = new FileStream(path, FileMode.CreateNew, FileAccess.ReadWrite, FileShare.None);
            }

            internal void Publish(string destination)
            {
                Stream.Dispose();
                File.Move(path, destination);
                path = null;
            }

            public void Dispose()
            {
                try { Stream.Dispose(); }
                finally
                {
                    if (path != null) File.Delete(path);
                }
            }
        }
    }
}
