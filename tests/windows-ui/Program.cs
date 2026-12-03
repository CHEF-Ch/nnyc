using System.Net;
using NnycHost;

internal static class Program
{
    [STAThread]
    private static void Main()
    {
        Application.SetHighDpiMode(HighDpiMode.PerMonitorV2);
        Application.EnableVisualStyles();
        string sample = HostCode.Pairing(IPAddress.IPv6Loopback, "1234", new string('a', 24), new string('b', 64), 2000000000);
        using var input = new MemoryStream(HostCode.Render(sample, 1));
        using var modules = new Bitmap(input);
        foreach (int width in new[] { 251, 397, 566 }) {
            using var view = new QrPicture { Width = width, Height = width + 25, Image = modules };
            using var rendered = new Bitmap(view.Width, view.Height);
            view.DrawToBitmap(rendered, view.ClientRectangle);
            int scale = width / modules.Width;
            int left = (width - modules.Width * scale) / 2;
            int top = (view.Height - modules.Height * scale) / 2;
            for (int x = 0; x < rendered.Width; x++) {
                for (int y = 0; y < rendered.Height; y++) {
                    int expected = Color.White.ToArgb();
                    if (x >= left && x < left + modules.Width * scale && y >= top && y < top + modules.Height * scale)
                        expected = modules.GetPixel((x - left) / scale, (y - top) / scale).ToArgb();
                    if (rendered.GetPixel(x, y).ToArgb() != expected)
                        throw new Exception($"Unexpected QR pixel at {x},{y} on {width}px rendering");
                }
            }
            view.Image = null;
        }
        using var api = new SunshinePairingApi(new NetworkCredential("fixture", "fixture"), new string('a', 64));
        using var pin = new PinWindow(api);
        if (pin.AcceptButton == null) throw new Exception("No keyboard action for PIN submission");
        using var controller = new ControllerWindow("unused");
        if (controller.AcceptButton == null) throw new Exception("No keyboard action for the desktop");
        for (int i = 0; i < 20; i++) {
            using var invite = new PairingWindow(IPAddress.Loopback, api);
            invite.Dispose();
        }
        Console.WriteLine("PASS QR pixel alignment at 251/397/566px, both Enter actions, repeated invitation disposal.");
    }
}
