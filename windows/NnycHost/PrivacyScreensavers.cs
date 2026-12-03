using System.Drawing.Imaging;
using System.Drawing.Drawing2D;

namespace NnycHost;

internal sealed class PrivacyScreensavers(string folder)
{
    internal const long MaxImageBytes = 16 * 1024 * 1024;
    internal static readonly Color Background = Color.FromArgb(28, 32, 38);
    internal const string DefaultTitle = "nnyc 隐私屏保";
    private const string StarterPrefix = "Nnyc.Privacy.Starter.";
    private static readonly System.Reflection.Assembly HostAssembly = typeof(PrivacyScreensavers).Assembly;
    private static readonly Dictionary<string, string> StarterImages = HostAssembly.GetManifestResourceNames()
        .Where(name => name.StartsWith(StarterPrefix, StringComparison.Ordinal))
        .ToDictionary(name => name[StarterPrefix.Length..], StringComparer.OrdinalIgnoreCase);
    private readonly string selection = Path.Combine(folder, "selected.txt");

    internal string Selected
    {
        get
        {
            if (!File.Exists(selection)) return "";
            string name = File.ReadAllText(selection);
            return IsImageName(name) && (File.Exists(Path.Combine(folder, name)) || StarterImages.ContainsKey(name)) ? name : "";
        }
    }

    internal string[] List()
    {
        IEnumerable<string> custom = Directory.Exists(folder)
            ? Directory.EnumerateFiles(folder).Select(Path.GetFileName).OfType<string>().Where(IsImageName)
            : [];
        return StarterImages.Keys.Order(StringComparer.CurrentCultureIgnoreCase)
            .Concat(custom.Order(StringComparer.CurrentCultureIgnoreCase))
            .Distinct(StringComparer.OrdinalIgnoreCase).Take(120).ToArray();
    }

    internal void Select(string name)
    {
        if (name.Length != 0)
        {
            ValidateImageName(name);
            using var image = Load(name);
        }
        Directory.CreateDirectory(folder);
        string pending = Path.Combine(folder, Guid.NewGuid().ToString("N") + ".tmp");
        try
        {
            File.WriteAllText(pending, name);
            File.Move(pending, selection, overwrite: true);
        }
        finally { File.Delete(pending); }
    }

    internal Bitmap? LoadSelected()
    {
        string name = Selected;
        return name.Length == 0 ? null : Load(name);
    }

    internal byte[] Thumbnail(string name)
    {
        const int width = 320, height = 180;
        using var thumbnail = new Bitmap(width, height, PixelFormat.Format24bppRgb);
        using (var canvas = Graphics.FromImage(thumbnail))
        {
            canvas.Clear(Background);
            if (name.Length == 0)
            {
                using var font = new Font("Segoe UI", 15, GraphicsUnit.Pixel);
                using var align = new StringFormat { Alignment = StringAlignment.Center, LineAlignment = StringAlignment.Center };
                canvas.DrawString(DefaultTitle, font, Brushes.White, new RectangleF(0, 0, width, height), align);
            }
            else
            {
                ValidateImageName(name);
                using var image = Load(name);
                float scale = Math.Min((float)width / image.Width, (float)height / image.Height);
                float scaledWidth = image.Width * scale;
                float scaledHeight = image.Height * scale;
                canvas.InterpolationMode = InterpolationMode.HighQualityBicubic;
                canvas.DrawImage(image, (width - scaledWidth) / 2, (height - scaledHeight) / 2, scaledWidth, scaledHeight);
            }
        }
        using var encoded = new MemoryStream();
        thumbnail.Save(encoded, ImageFormat.Jpeg);
        return encoded.ToArray();
    }

    internal void ValidateNew(string name, long size)
    {
        ValidateImageName(name);
        if (size is <= 0 or > MaxImageBytes)
            throw new InvalidDataException("图片大小须在 16 MiB 以内。");
        if (File.Exists(Path.Combine(folder, name)) || StarterImages.ContainsKey(name))
            throw new InvalidDataException("屏保图库里已有同名文件。");
    }

    internal async Task ImportAsync(string name, long size, byte[] hash, Stream source, CancellationToken token)
    {
        Directory.CreateDirectory(folder);
        var stage = Directory.CreateDirectory(Path.Combine(folder, ".import-" + Guid.NewGuid().ToString("N")));
        string file = Path.Combine(stage.FullName, name);
        try
        {
            await TransferInbox.ReceiveAsync(stage.FullName, name, size, hash, source, token, requireEndOfStream: false);
            using var validated = Decode(file);
            token.ThrowIfCancellationRequested();
            File.Move(file, Path.Combine(folder, name), overwrite: false);
        }
        finally
        {
            File.Delete(file);
            stage.Delete();
        }
    }

    private static bool IsImageName(string name) =>
        Path.GetFileName(name) == name &&
        Path.GetExtension(name).ToLowerInvariant() is ".png" or ".jpg" or ".jpeg";

    private static void ValidateImageName(string name)
    {
        TransferInbox.ValidateName(name);
        if (!IsImageName(name)) throw new InvalidDataException("请选择 PNG 或 JPEG 图片。");
    }

    private Bitmap Load(string name)
    {
        string path = Path.Combine(folder, name);
        if (File.Exists(path)) return Decode(path);
        if (StarterImages.TryGetValue(name, out string? resource))
        {
            using var stream = HostAssembly.GetManifestResourceStream(resource);
            if (stream != null) return Decode(stream);
        }
        throw new InvalidDataException("这个屏保已不在图库中。");
    }

    private static Bitmap Decode(string path)
    {
        using var stream = File.OpenRead(path);
        return Decode(stream);
    }

    private static Bitmap Decode(Stream stream)
    {
        if (stream.Length is <= 0 or > MaxImageBytes)
            throw new InvalidDataException("图片大小须在 16 MiB 以内。");
        try
        {
            using var image = Image.FromStream(stream, useEmbeddedColorManagement: false, validateImageData: true);
            if (!image.RawFormat.Equals(ImageFormat.Png) && !image.RawFormat.Equals(ImageFormat.Jpeg))
                throw new InvalidDataException("请选择 PNG 或 JPEG 图片。");
            if ((long)image.Width * image.Height > 24_000_000)
                throw new InvalidDataException("屏保图片不能超过 2400 万像素。");
            return new Bitmap(image);
        }
        catch (ArgumentException) { throw new InvalidDataException("无法读取图片，请换一张 PNG 或 JPEG。"); }
    }
}
