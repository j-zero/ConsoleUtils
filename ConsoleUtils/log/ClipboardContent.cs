using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading.Tasks;

namespace lognote
{
    /// <param name="Extension">With the dot.</param>
    internal sealed record ImageData(byte[] Data, string Extension)
    {
        public static readonly string[] Extensions = { ".png", ".jpg", ".jpeg", ".gif", ".bmp", ".webp", ".tif", ".tiff", ".svg" };

        public static bool IsImageFile(string path) => Extensions.Contains(Path.GetExtension(path).ToLowerInvariant());

        public static ImageData Load(string path) => IsImageFile(path) ? new ImageData(File.ReadAllBytes(path), Path.GetExtension(path).ToLowerInvariant())
            : throw new ArgumentException($"{path} is no image. Supported are {string.Join(", ", Extensions.Select(e => e.Substring(1)))}.");

        /// <summary>For the preview, null if only other programs can show it.</summary>
        public PixelImage Pixels()
        {
            try { return PixelImage.IsPng(Data) ? PixelImage.FromPng(Data) : null; }
            catch (Exception ex) when (ex is InvalidDataException or OverflowException) { return null; }
        }
    }

    /// <summary>Images and text on the clipboard. Copied image files count as images.</summary>
    internal sealed record ClipboardContent(List<ImageData> Images, string Text)
    {
        const int TimeoutMs = 5000, MaxSize = 200 << 20;

        public static ClipboardContent Read() =>
            OperatingSystem.IsWindows() ? ReadWindows()
            : Environment.GetEnvironmentVariable("WAYLAND_DISPLAY") is { Length: > 0 } ? ReadWith("wl-paste", "wl-clipboard", new[] { "--list-types" }, type => new[] { "--no-newline", "--type", type })
            : Environment.GetEnvironmentVariable("DISPLAY") is { Length: > 0 } ? ReadWith("xclip", "xclip", new[] { "-selection", "clipboard", "-o", "-t", "TARGETS" }, type => new[] { "-selection", "clipboard", "-o", "-t", type })
            : throw new IOException("There is no clipboard here. Use an image file: image <file>");

        // ---- Windows ------------------------------------------------------------------------------

        static ClipboardContent ReadWindows()
        {
            const uint Dib = 8, UnicodeText = 13, Files = 15;
            var formats = klemmbrett.NativeClipboard.List(false);
            byte[] Bytes(uint? id) => id is { } number && formats.Any(f => f.Id == number) ? klemmbrett.NativeClipboard.GetBytes(number) : null;
            var images = new List<ImageData>();
            if (Bytes(formats.FirstOrDefault(f => f.Name == "PNG")?.Id) is { } png && PixelImage.IsPng(png)) images.Add(new ImageData(png, ".png"));
            else if (Bytes(Files) is { } files) images.AddRange(LoadFiles(ReadFileList(files)));
            else if (Bytes(Dib) is { } dib) images.Add(new ImageData(PixelImage.FromDib(dib).ToPng(), ".png"));
            string text = Bytes(UnicodeText) is { } unicode ? Encoding.Unicode.GetString(unicode).Split('\0')[0] : "";
            return new ClipboardContent(images, text);
        }

        /// <summary>The structure DROPFILES: the offset of the names, then their encoding at 16.</summary>
        internal static string[] ReadFileList(byte[] data)
        {
            if (data.Length < 20 || BitConverter.ToInt32(data, 0) is var start && (start < 20 || start > data.Length))
                return Array.Empty<string>();
            string names = (BitConverter.ToInt32(data, 16) != 0 ? Encoding.Unicode : Encoding.Latin1).GetString(data, start, data.Length - start);
            int end = names.IndexOf("\0\0", StringComparison.Ordinal);
            return (end < 0 ? names : names.Substring(0, end)).Split('\0', StringSplitOptions.RemoveEmptyEntries);
        }

        static IEnumerable<ImageData> LoadFiles(IEnumerable<string> paths) => paths.Where(p => ImageData.IsImageFile(p) && File.Exists(p)).Select(ImageData.Load);

        // ---- Linux --------------------------------------------------------------------------------

        static ClipboardContent ReadWith(string program, string package, string[] list, Func<string, string[]> read)
        {
            string[] types = Encoding.UTF8.GetString(Run(program, package, list) ?? Array.Empty<byte>()).Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
            var images = new List<ImageData>();
            foreach (var (type, extension) in new[] { ("image/png", ".png"), ("image/jpeg", ".jpg"), ("image/webp", ".webp"), ("image/gif", ".gif"), ("image/bmp", ".bmp") })
                if (images.Count == 0 && types.Contains(type) && Run(program, package, read(type)) is { Length: > 0 } data)
                    images.Add(new ImageData(data, extension));
            if (images.Count == 0 && types.Contains("text/uri-list") && Run(program, package, read("text/uri-list")) is { } uris)
                images.AddRange(LoadFiles(Encoding.UTF8.GetString(uris).Split('\n', StringSplitOptions.TrimEntries).Select(u => Uri.TryCreate(u, UriKind.Absolute, out var uri) && uri.IsFile ? uri.LocalPath : "")));
            string textType = types.FirstOrDefault(t => t is "text/plain;charset=utf-8" or "UTF8_STRING") ?? types.FirstOrDefault(t => t == "text/plain");
            string text = textType != null && Run(program, package, read(textType)) is { } bytes ? Encoding.UTF8.GetString(bytes) : "";
            return new ClipboardContent(images, text);
        }

        /// <returns>null if the program has an error, for example because the clipboard is empty.</returns>
        static byte[] Run(string program, string package, string[] arguments)
        {
            try
            {
                using var process = Process.Start(new ProcessStartInfo(program, arguments) { RedirectStandardOutput = true, RedirectStandardError = true });
                var error = process.StandardError.ReadToEndAsync();
                var output = new MemoryStream();
                var copy = Task.Run(() =>
                {
                    byte[] buffer = new byte[81920];
                    for (int n; output.Length < MaxSize && (n = process.StandardOutput.BaseStream.Read(buffer)) > 0;)
                        output.Write(buffer, 0, n);
                });
                if (!copy.Wait(TimeoutMs) || !process.WaitForExit(1000))
                {
                    process.Kill();
                    throw new IOException($"{program} does not answer.");
                }
                return process.ExitCode == 0 ? output.ToArray() : null;
            }
            catch (Win32Exception)
            {
                throw new IOException($"{program} is missing, install the package {package}. An image file works without it: image <file>");
            }
        }
    }
}
