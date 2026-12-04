using System;
using System.IO;
using System.Security.Cryptography;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace DeskTodo
{
    // Images are private, immutable assets. Settings contain only the managed
    // filename, never the source path. No caller may remove the original file.
    internal static class BackgroundImages
    {
        internal const int MaximumFileBytes = 25 * 1024 * 1024;
        internal const int MaximumDimension = 2048;
        const long MaximumSourcePixels = 40000000;

        internal static string Import(string dataDir, string sourcePath)
        {
            if (Compat.IsNullOrWhiteSpace(sourcePath)) throw new ArgumentException("请选择背景图片。", "sourcePath");
            byte[] source = ReadBounded(sourcePath);
            BitmapSource bitmap = Decode(source, false);
            byte[] normalized;
            using (var stream = new MemoryStream())
            {
                var encoder = new PngBitmapEncoder();
                encoder.Frames.Add(BitmapFrame.Create(bitmap));
                encoder.Save(stream);
                normalized = stream.ToArray();
            }
            string name = "bg-" + Hash(normalized) + ".png";
            string directory = AssetDirectory(dataDir);
            Directory.CreateDirectory(directory);
            string destination = Path.Combine(directory, name);
            if (File.Exists(destination))
            {
                if (Hash(ReadBounded(destination)) != Hash(normalized))
                    throw new IOException("已保存的同名背景图片已损坏，请先恢复数据备份。");
                return name;
            }
            string temporary = Path.Combine(directory, "import-" + Guid.NewGuid().ToString("N") + ".tmp");
            try
            {
                using (var file = new FileStream(temporary, FileMode.CreateNew, FileAccess.Write, FileShare.None, 4096, FileOptions.WriteThrough))
                {
                    file.Write(normalized, 0, normalized.Length);
                    Compat.FlushToDisk(file);
                }
                // Move is atomic within the asset directory and never replaces
                // an existing asset belonging to an earlier selection/backup.
                File.Move(temporary, destination);
                return name;
            }
            finally { if (File.Exists(temporary)) File.Delete(temporary); }
        }

        internal static BitmapSource Load(string dataDir, string assetName)
        {
            if (String.IsNullOrEmpty(assetName) || !UserSettings.IsValidBackgroundImageName(assetName))
                throw new ArgumentException("背景图片文件名无效。", "assetName");
            byte[] bytes = ReadBounded(Path.Combine(AssetDirectory(dataDir), assetName));
            if (!String.Equals(assetName, "bg-" + Hash(bytes) + ".png", StringComparison.Ordinal))
                throw new IOException("背景图片内容已损坏，已改用背景颜色。");
            return Decode(bytes, true);
        }

        static string AssetDirectory(string dataDir)
        {
            if (Compat.IsNullOrWhiteSpace(dataDir)) throw new ArgumentException("数据目录不能为空。", "dataDir");
            return Path.Combine(Path.GetFullPath(dataDir), "assets");
        }

        static byte[] ReadBounded(string path)
        {
            using (var file = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read))
            {
                if (file.Length <= 0 || file.Length > MaximumFileBytes)
                    throw new IOException("背景图片不能为空，且大小不能超过 25 MB。");
                byte[] result = new byte[(int)file.Length];
                int offset = 0;
                while (offset < result.Length)
                {
                    int read = file.Read(result, offset, result.Length - offset);
                    if (read == 0) throw new EndOfStreamException("背景图片读取不完整。");
                    offset += read;
                }
                return result;
            }
        }

        static BitmapSource Decode(byte[] bytes, bool managed)
        {
            try
            {
                int width, height, orientation = 1;
                using (var metadataStream = new MemoryStream(bytes, false))
                {
                    var decoder = BitmapDecoder.Create(metadataStream, BitmapCreateOptions.PreservePixelFormat, BitmapCacheOption.OnDemand);
                    if (!(decoder is PngBitmapDecoder) && (managed || (!(decoder is JpegBitmapDecoder) && !(decoder is BmpBitmapDecoder))))
                        throw new IOException("请选择 PNG、JPG/JPEG 或 BMP 图片。");
                    if (decoder.Frames.Count != 1) throw new IOException("请选择单帧静态背景图片。");
                    width = decoder.Frames[0].PixelWidth;
                    height = decoder.Frames[0].PixelHeight;
                    if (!managed && decoder is JpegBitmapDecoder) orientation = ReadOrientation(decoder.Frames[0]);
                    ValidateDimensions(width, height);
                    if (managed && (width > MaximumDimension || height > MaximumDimension))
                        throw new IOException("保存的背景图片尺寸异常。");
                }
                BitmapImage image;
                using (var stream = new MemoryStream(bytes, false))
                {
                    image = new BitmapImage();
                    image.BeginInit();
                    image.CacheOption = BitmapCacheOption.OnLoad;
                    image.StreamSource = stream;
                    if (width > MaximumDimension || height > MaximumDimension)
                    {
                        if (width >= height) image.DecodePixelWidth = MaximumDimension;
                        else image.DecodePixelHeight = MaximumDimension;
                    }
                    image.EndInit();
                    image.Freeze();
                }
                // Materialize pixels at bounded dimensions and normalize DPI;
                // metadata such as camera location is not copied to the asset.
                if (image.PixelWidth > MaximumDimension || image.PixelHeight > MaximumDimension)
                    throw new IOException("无法将背景图片缩小到安全尺寸。");
                var converted = new FormatConvertedBitmap(image, PixelFormats.Bgra32, null, 0);
                int stride = checked(converted.PixelWidth * 4);
                byte[] pixels = new byte[checked(stride * converted.PixelHeight)];
                converted.CopyPixels(pixels, stride, 0);
                width = converted.PixelWidth; height = converted.PixelHeight;
                if (orientation != 1) pixels = Orient(pixels, ref width, ref height, orientation);
                var result = BitmapSource.Create(width, height, 96, 96, PixelFormats.Bgra32, null, pixels, width * 4);
                result.Freeze();
                return result;
            }
            catch (IOException) { throw; }
            catch (Exception error)
            {
                if (!(error is NotSupportedException) && !(error is FormatException) && !(error is ArgumentException) && !(error is System.Runtime.InteropServices.COMException)) throw;
                throw new IOException("无法读取这张图片，请确认它是完整的 PNG、JPG/JPEG 或 BMP 文件。", error);
            }
        }

        static int ReadOrientation(BitmapFrame frame)
        {
            try
            {
                var metadata = frame.Metadata as BitmapMetadata;
                object value = metadata == null ? null : metadata.GetQuery("/app1/ifd/{ushort=274}");
                if (value is ushort) { int orientation = (ushort)value; if (orientation >= 1 && orientation <= 8) return orientation; }
            }
            // Orientation metadata is optional. Invalid metadata must not stop
            // an otherwise usable image from being imported.
            catch (NotSupportedException) { }
            catch (System.Runtime.InteropServices.COMException) { }
            return 1;
        }

        internal static byte[] Orient(byte[] pixels, ref int width, ref int height, int orientation)
        {
            int originalWidth = width, originalHeight = height;
            if (orientation < 2 || orientation > 8) return pixels;
            if (orientation >= 5) { width = originalHeight; height = originalWidth; }
            byte[] oriented = new byte[pixels.Length];
            for (int y = 0; y < originalHeight; y++)
                for (int x = 0; x < originalWidth; x++)
                {
                    int dx = x, dy = y;
                    switch (orientation)
                    {
                        case 2: dx = originalWidth - 1 - x; break;
                        case 3: dx = originalWidth - 1 - x; dy = originalHeight - 1 - y; break;
                        case 4: dy = originalHeight - 1 - y; break;
                        case 5: dx = y; dy = x; break;
                        case 6: dx = originalHeight - 1 - y; dy = x; break;
                        case 7: dx = originalHeight - 1 - y; dy = originalWidth - 1 - x; break;
                        case 8: dx = y; dy = originalWidth - 1 - x; break;
                    }
                    Buffer.BlockCopy(pixels, (y * originalWidth + x) * 4, oriented, (dy * width + dx) * 4, 4);
                }
            return oriented;
        }

        internal static void ValidateDimensions(int width, int height)
        {
            if (width <= 0 || height <= 0 || width > 32768 || height > 32768 || (long)width * height > MaximumSourcePixels)
                throw new IOException("背景图片像素过大或尺寸无效，请先缩小图片后重试。");
        }

        static string Hash(byte[] bytes)
        {
            using (var sha = SHA256.Create()) return BitConverter.ToString(sha.ComputeHash(bytes)).Replace("-", "").ToLowerInvariant();
        }
    }
}
