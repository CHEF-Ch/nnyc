using System.Drawing.Imaging;

namespace NnycHost;

internal sealed class PrivacyScreensavers(string folder)
{
    internal const long MaxImageBytes = 16 * 1024 * 1024;
    private readonly string selection = Path.Combine(folder, "selected.txt");

    internal string Selected
    {
        get
        {
            if (!File.Exists(selection)) return "";
            string name = File.ReadAllText(selection);
            return IsImageName(name) && File.Exists(Path.Combine(folder, name)) ? name : "";
        }
    }

    internal string[] List() => Directory.Exists(folder)
        ? Directory.EnumerateFiles(folder).Select(Path.GetFileName).OfType<string>()
            .Where(IsImageName).Order(StringComparer.CurrentCultureIgnoreCase).Take(120).ToArray()
        : [];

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

    internal void ValidateNew(string name, long size)
    {
        ValidateImageName(name);
        if (size is <= 0 or > MaxImageBytes)
            throw new InvalidDataException("图片大小须在 16 MiB 以内。");
        if (File.Exists(Path.Combine(folder, name)))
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
        if (!File.Exists(path)) throw new InvalidDataException("这个屏保已不在图库中。");
        return Decode(path);
    }

    private static Bitmap Decode(string path)
    {
        using var stream = File.OpenRead(path);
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
