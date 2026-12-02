using System.Diagnostics;
using System.Net;
using System.Net.Sockets;
using QRCoder;

namespace NnycHost;

internal static class Program
{
    [STAThread]
    private static int Main(string[] args)
    {
        if (args.Length == 3 && args[0] == "--export-qr" &&
            IPAddress.TryParse(args[1], out IPAddress? address))
        {
            File.WriteAllBytes(args[2], HostCode.Render(address));
            return 0;
        }

        if (args.Length != 0)
        {
            return 2;
        }

        ApplicationConfiguration.Initialize();
        using var window = new HostWindow();
        Application.Run(window);
        return 0;
    }
}

internal static class HostCode
{
    internal static string Format(IPAddress address) =>
        $"nnyc://{(address.AddressFamily == AddressFamily.InterNetworkV6 ? $"[{address}]" : address.ToString())}:47989/v1";

    internal static byte[] Render(IPAddress address)
    {
        using var data = QRCodeGenerator.GenerateQrCode(Format(address), QRCodeGenerator.ECCLevel.M);
        using var qr = new PngByteQRCode(data);
        return qr.GetGraphic(9);
    }
}

internal sealed class HostWindow : Form
{
    private readonly Icon? windowIcon;
    private readonly ComboBox addresses = new() { DropDownStyle = ComboBoxStyle.DropDownList, Dock = DockStyle.Fill };
    private readonly PictureBox picture = new() { Dock = DockStyle.Fill, SizeMode = PictureBoxSizeMode.Zoom, BackColor = Color.White };
    private readonly TextBox code = new() { Dock = DockStyle.Fill, ReadOnly = true };
    private readonly Label hostStatus = new() { Dock = DockStyle.Fill, Text = "正在检查 Sunshine…" };
    private readonly Button copy = new() { Text = "复制连接码", AutoSize = true, Enabled = false };

    private AddressOption? manualSelection;

    internal HostWindow()
    {
        Text = "nnyc 主机";
        windowIcon = System.Drawing.Icon.ExtractAssociatedIcon(Application.ExecutablePath);
        Icon = windowIcon;
        ClientSize = new Size(494, 536);
        MinimumSize = new Size(420, 460);
        StartPosition = FormStartPosition.CenterScreen;

        var layout = new TableLayoutPanel
        {
            Dock = DockStyle.Fill, ColumnCount = 1, RowCount = 6, Padding = new Padding(20)
        };
        layout.RowStyles.Add(new RowStyle(SizeType.Absolute, 31));
        layout.RowStyles.Add(new RowStyle(SizeType.Absolute, 35));
        layout.RowStyles.Add(new RowStyle(SizeType.Absolute, 30));
        layout.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
        layout.RowStyles.Add(new RowStyle(SizeType.Absolute, 30));
        layout.RowStyles.Add(new RowStyle(SizeType.Absolute, 39));

        layout.Controls.Add(new Label { Text = "添加设备", Font = new Font(Font, FontStyle.Bold), AutoSize = true }, 0, 0);
        layout.Controls.Add(addresses, 0, 1);
        layout.Controls.Add(hostStatus, 0, 2);
        layout.Controls.Add(picture, 0, 3);
        layout.Controls.Add(code, 0, 4);

        var actions = new FlowLayoutPanel { Dock = DockStyle.Fill, WrapContents = false };
        var pairing = new Button { Text = "打开 Sunshine 配对", AutoSize = true };
        var refresh = new Button { Text = "刷新地址", AutoSize = true };
        actions.Controls.AddRange([copy, pairing, refresh]);
        layout.Controls.Add(actions, 0, 5);
        Controls.Add(layout);

        addresses.AccessibleName = "主机连接地址";
        code.AccessibleName = "nnyc 连接码";
        addresses.SelectedIndexChanged += (_, _) => UpdateCode();
        addresses.SelectionChangeCommitted += (_, _) => manualSelection = addresses.SelectedItem as AddressOption;
        refresh.Click += async (_, _) => await RefreshAddressesAsync();
        copy.Click += (_, _) => Clipboard.SetText(code.Text);
        pairing.Click += (_, _) => Process.Start(new ProcessStartInfo("https://localhost:47990/") { UseShellExecute = true });
        Shown += async (_, _) => await RefreshAddressesAsync();
    }

    private async Task RefreshAddressesAsync()
    {
        var options = HostAddresses.Read();
        addresses.Items.Clear();
        addresses.Items.AddRange(options);
        addresses.SelectedIndex = HostAddresses.SelectedIndex(options, manualSelection);
        if (!Equals(manualSelection?.Address, (addresses.SelectedItem as AddressOption)?.Address) ||
            manualSelection?.InterfaceId != (addresses.SelectedItem as AddressOption)?.InterfaceId)
            manualSelection = null;
        UpdateCode();

        try
        {
            using var client = new TcpClient();
            using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(1));
            await client.ConnectAsync("localhost", 47989, timeout.Token);
            hostStatus.Text = "本机串流端口已监听，平板可达性待连接确认。";
        }
        catch (Exception e) when (e is SocketException or OperationCanceledException)
        {
            hostStatus.Text = "本机 Sunshine 串流端口暂不可用。请先启动 Sunshine。";
        }
    }

    private void UpdateCode()
    {
        var oldImage = picture.Image;
        picture.Image = null;
        oldImage?.Dispose();

        var option = addresses.SelectedItem as AddressOption;
        copy.Enabled = option != null;
        code.Text = option == null ? string.Empty : HostCode.Format(option.Address);
        if (option != null)
        {
            using var png = new MemoryStream(HostCode.Render(option.Address));
            using var image = Image.FromStream(png);
            picture.Image = new Bitmap(image);
        }
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            picture.Image?.Dispose();
        }
        base.Dispose(disposing);
        if (disposing)
        {
            windowIcon?.Dispose();
        }
    }

}
