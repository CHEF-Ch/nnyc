using System.Drawing.Drawing2D;

namespace NnycHost;

// Input bitmaps contain one pixel per QR module, including the quiet zone.
internal sealed class QrPicture : PictureBox
{
    protected override void OnPaint(PaintEventArgs e)
    {
        e.Graphics.Clear(Color.White);
        if (Image is not { } qr) return;
        int scale = Math.Min(ClientSize.Width / qr.Width, ClientSize.Height / qr.Height);
        if (scale < 1) return;
        int width = qr.Width * scale, height = qr.Height * scale;
        e.Graphics.InterpolationMode = InterpolationMode.NearestNeighbor;
        e.Graphics.PixelOffsetMode = PixelOffsetMode.Half;
        e.Graphics.DrawImage(qr, new Rectangle((ClientSize.Width - width) / 2,
                (ClientSize.Height - height) / 2, width, height), 0, 0, qr.Width, qr.Height, GraphicsUnit.Pixel);
    }
}
