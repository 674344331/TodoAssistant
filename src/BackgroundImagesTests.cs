using System;
using System.IO;
using System.Linq;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace DeskTodo
{
    internal static class BackgroundImagesTests
    {
        internal static void Run(string root)
        {
            string test = Path.Combine(root, "backgrounds-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(test);
            string dataDir = Path.Combine(test, "data");
            string png = Path.Combine(test, "original.png");
            SaveImage(png, 120, 80, new PngBitmapEncoder());
            byte[] original = File.ReadAllBytes(png);
            string name = BackgroundImages.Import(dataDir, png);
            Check(UserSettings.IsValidBackgroundImageName(name), "Import did not return a managed filename.");
            Check(original.SequenceEqual(File.ReadAllBytes(png)), "Import modified the source image.");
            Check(BackgroundImages.Import(dataDir, png) == name, "Repeated import did not deduplicate normalized pixels.");
            string asset = Path.Combine(Path.Combine(dataDir, "assets"), name);
            BitmapSource loaded = BackgroundImages.Load(dataDir, name);
            Check(loaded.IsFrozen && loaded.PixelWidth == 120 && loaded.PixelHeight == 80 && loaded.DpiX == 96 && loaded.DpiY == 96, "Imported image geometry/cache is wrong.");
            // Both the source and managed asset must be closed after loading.
            using (var exclusive = new FileStream(png, FileMode.Open, FileAccess.ReadWrite, FileShare.None)) { }
            using (var exclusive = new FileStream(asset, FileMode.Open, FileAccess.ReadWrite, FileShare.None)) { }
            File.Delete(png);
            Check(BackgroundImages.Load(dataDir, name).PixelWidth == 120, "Deleting original broke managed background.");
            byte[] pixels = new byte[120 * 80 * 4]; loaded.CopyPixels(pixels, 120 * 4, 0);
            Check(pixels[3] == 200, "PNG alpha was not retained.");

            foreach (bool portrait in new[] { false, true })
            {
                string large = Path.Combine(test, portrait ? "portrait.jpg" : "landscape.jpg");
                SaveImage(large, portrait ? 300 : 3000, portrait ? 3000 : 300, new JpegBitmapEncoder());
                BitmapSource smaller = BackgroundImages.Load(dataDir, BackgroundImages.Import(dataDir, large));
                Check(Math.Max(smaller.PixelWidth, smaller.PixelHeight) == 2048 && Math.Abs((double)smaller.PixelWidth / smaller.PixelHeight - (portrait ? 0.1 : 10)) < 0.05, "Large image downsampling distorted its dimensions.");
            }
            string bmp = Path.Combine(test, "sample.bmp"); SaveImage(bmp, 16, 20, new BmpBitmapEncoder());
            Check(BackgroundImages.Load(dataDir, BackgroundImages.Import(dataDir, bmp)).PixelHeight == 20, "BMP import failed.");
            TestOrientations(test, dataDir);

            int count = Directory.GetFiles(Path.Combine(dataDir, "assets")).Length;
            string bad = Path.Combine(test, "bad.png"); File.WriteAllText(bad, "not an image");
            Fails(delegate { BackgroundImages.Import(dataDir, bad); }, "Invalid bytes were accepted.");
            string unsupported = Path.Combine(test, "sample.gif"); SaveImage(unsupported, 10, 10, new GifBitmapEncoder());
            Fails(delegate { BackgroundImages.Import(dataDir, unsupported); }, "Unsupported format was accepted.");
            string oversized = Path.Combine(test, "oversized.bin");
            using (var stream = File.Create(oversized)) stream.SetLength(BackgroundImages.MaximumFileBytes + 1L);
            Fails(delegate { BackgroundImages.Import(dataDir, oversized); }, "Oversized file was accepted.");
            Check(Directory.GetFiles(Path.Combine(dataDir, "assets")).Length == count, "Failed import changed existing assets.");
            Check(BackgroundImages.Load(dataDir, name).PixelHeight == 80, "Failed import damaged earlier background.");
            foreach (string invalid in new[] { "../outside.png", "..\\outside.png", "C:\\outside.png", "", "bg-nohash.png" })
                Fails(delegate { BackgroundImages.Load(dataDir, invalid); }, "Unsafe asset name was accepted: " + invalid);
            Fails(delegate { BackgroundImages.Load(dataDir, "bg-" + new string('0', 64) + ".png"); }, "Missing image was accepted.");
            Fails(delegate { BackgroundImages.ValidateDimensions(0, 50); }, "Zero image dimension was accepted.");
            Fails(delegate { BackgroundImages.ValidateDimensions(10000, 10000); }, "Image pixel budget was not enforced.");
            Fails(delegate { BackgroundImages.ValidateDimensions(Int32.MaxValue, Int32.MaxValue); }, "Image dimension arithmetic overflowed.");
            byte[] keep = File.ReadAllBytes(asset); File.WriteAllText(asset, "tampered");
            Fails(delegate { BackgroundImages.Load(dataDir, name); }, "Hash-mismatched asset was accepted.");
            File.WriteAllBytes(asset, keep);
            Check(Directory.GetFiles(Path.Combine(dataDir, "assets"), "*.tmp").Length == 0, "Import left temporary files behind.");
            Console.WriteLine("PASS backgrounds: PNG/JPEG/BMP, bounded decode, EXIF orientation, alpha, source independence, no file locks, malformed inputs and owned asset paths.");
        }

        static void TestOrientations(string test, string dataDir)
        {
            // An asymmetric grid proves mirrored as well as rotated layouts.
            int[][] expected = {
                new[] { 1, 2, 3, 4, 5, 6 }, new[] { 3, 2, 1, 6, 5, 4 }, new[] { 6, 5, 4, 3, 2, 1 }, new[] { 4, 5, 6, 1, 2, 3 },
                new[] { 1, 4, 2, 5, 3, 6 }, new[] { 4, 1, 5, 2, 6, 3 }, new[] { 6, 3, 5, 2, 4, 1 }, new[] { 3, 6, 2, 5, 1, 4 }
            };
            for (int orientation = 1; orientation <= 8; orientation++)
            {
                byte[] original = new byte[24]; for (int i = 0; i < 6; i++) { original[i * 4] = (byte)(i + 1); original[i * 4 + 3] = 255; }
                int width = 3, height = 2;
                byte[] oriented = BackgroundImages.Orient(original, ref width, ref height, orientation);
                Check(width == (orientation >= 5 ? 2 : 3) && height == (orientation >= 5 ? 3 : 2), "Orientation did not update dimensions.");
                for (int i = 0; i < 6; i++) Check(oriented[i * 4] == expected[orientation - 1][i], "Orientation mapping failed: " + orientation);
            }

            byte[] pixels = new byte[60 * 40 * 4];
            for (int y = 0; y < 40; y++) for (int x = 0; x < 60; x++)
            {
                int i = (y * 60 + x) * 4; pixels[i] = (byte)(y < 20 ? 0 : 255); pixels[i + 2] = (byte)(y < 20 ? 255 : 0); pixels[i + 3] = 255;
            }
            var source = BitmapSource.Create(60, 40, 96, 96, PixelFormats.Bgra32, null, pixels, 60 * 4);
            var metadata = new BitmapMetadata("jpg"); metadata.SetQuery("/app1/ifd/{ushort=274}", (ushort)6);
            var encoder = new JpegBitmapEncoder { QualityLevel = 95 };
            encoder.Frames.Add(BitmapFrame.Create(source, null, metadata, null));
            string path = Path.Combine(test, "camera-rotated.jpg");
            using (var stream = File.Create(path)) encoder.Save(stream);
            var image = BackgroundImages.Load(dataDir, BackgroundImages.Import(dataDir, path));
            Check(image.PixelWidth == 40 && image.PixelHeight == 60, "JPEG EXIF rotation was lost during normalization.");
            byte[] actual = new byte[40 * 60 * 4]; image.CopyPixels(actual, 40 * 4, 0);
            Check(actual[0] > actual[2] && actual[39 * 4 + 2] > actual[39 * 4], "JPEG EXIF orientation rotated in the wrong direction.");
        }

        static void SaveImage(string path, int width, int height, BitmapEncoder encoder)
        {
            byte[] pixels = new byte[width * height * 4];
            for (int i = 0; i < pixels.Length; i += 4) { pixels[i] = 40; pixels[i + 1] = 90; pixels[i + 2] = 150; pixels[i + 3] = 200; }
            var source = BitmapSource.Create(width, height, 120, 120, PixelFormats.Bgra32, null, pixels, width * 4);
            encoder.Frames.Add(BitmapFrame.Create(source));
            using (var stream = File.Create(path)) encoder.Save(stream);
        }
        static void Check(bool condition, string message) { if (!condition) throw new Exception(message); }
        static void Fails(Action action, string message)
        {
            try { action(); }
            catch (IOException) { return; }
            catch (ArgumentException) { return; }
            throw new Exception(message);
        }
    }
}
