using System.ComponentModel;
using System.Diagnostics;

namespace NnycHost;

internal sealed class SetupWindow : Form
{
    private readonly TextBox folder = new() { Dock = DockStyle.Fill, AccessibleName = "nnyc 安装目录" };
    private readonly Label status = new() { Dock = DockStyle.Fill };
    private readonly CheckBox installHost = new() { AutoSize = true, Text = "安装 Sunshine，允许控制本机" };
    private readonly CheckBox privateLan = new() { AutoSize = true, Text = "允许同一专用网络上的设备连接" };
    private readonly Button choose = new() { Text = "浏览…", AutoSize = true };
    private readonly Button action = new() { Text = "安装", MinimumSize = new Size(110, 42), AutoSize = true };
    private string? installed;
    private bool working;
    private bool restartRequired;

    internal SetupWindow()
    {
        Text = "安装 nnyc";
        Font = new Font("Segoe UI", 11);
        BackColor = Color.FromArgb(246, 249, 252);
        AutoScaleDimensions = new SizeF(96f, 96f);
        AutoScaleMode = AutoScaleMode.Dpi;
        ClientSize = new Size(600, 420);
        MinimumSize = new Size(575, 448);
        StartPosition = FormStartPosition.CenterScreen;

        folder.Text = Directory.Exists(@"F:\") ? @"F:\nnyc" : Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Programs", "nnyc");
        bool existing = SetupInstall.ServicePresent;
        installHost.Checked = existing;
        installHost.Enabled = !existing;
        privateLan.Visible = !existing;
        privateLan.Enabled = installHost.Checked;
        installHost.CheckedChanged += (_, _) => privateLan.Enabled = installHost.Checked;
        status.Text = existing ? "已检测到 Sunshine。安装向导将添加 nnyc 助手，并保留 Sunshine 服务、账号和配对。"
            : "可先安装 PC 控制端。要让其他设备控制本机，请勾选 Sunshine。";

        var layout = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 2, RowCount = 6, Padding = new Padding(26) };
        layout.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        layout.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        foreach (int height in new[] { 72, 62, 35, 50, 56, 55 })
            layout.RowStyles.Add(new RowStyle(SizeType.Absolute, height));
        var heading = new Label { Text = "安装 nnyc", Font = new Font(Font.FontFamily, 20, FontStyle.Bold), Dock = DockStyle.Fill };
        var location = new Label { Text = "nnyc 安装目录", Dock = DockStyle.Fill };
        var buttons = new FlowLayoutPanel { Dock = DockStyle.Fill, FlowDirection = FlowDirection.RightToLeft, WrapContents = false };
        buttons.Controls.Add(action);
        layout.Controls.Add(heading, 0, 0);
        layout.SetColumnSpan(heading, 2);
        layout.Controls.Add(status, 0, 1);
        layout.SetColumnSpan(status, 2);
        layout.Controls.Add(location, 0, 2);
        layout.Controls.Add(folder, 0, 3);
        layout.Controls.Add(choose, 1, 3);
        var roles = new FlowLayoutPanel { Dock = DockStyle.Fill };
        roles.Controls.AddRange([installHost, privateLan]);
        layout.Controls.Add(roles, 0, 4);
        layout.SetColumnSpan(roles, 2);
        layout.Controls.Add(buttons, 0, 5);
        layout.SetColumnSpan(buttons, 2);
        Controls.Add(layout);
        WindowActions.StyleButtons(this, action);

        choose.Click += (_, _) =>
        {
            using var dialog = new FolderBrowserDialog { SelectedPath = folder.Text, Description = "选择 nnyc 助手目录" };
            if (dialog.ShowDialog(this) == DialogResult.OK) folder.Text = dialog.SelectedPath;
        };
        action.Click += async (_, _) => await InstallAsync();
        FormClosing += (_, args) => { if (working) args.Cancel = true; };
    }

    private async Task InstallAsync()
    {
        if (installed != null)
        {
            try
            {
                if (!restartRequired)
                    Process.Start(new ProcessStartInfo(installed) { UseShellExecute = true });
                Close();
            }
            catch (Win32Exception e) { status.Text = e.Message; }
            return;
        }

        working = true;
        installHost.Enabled = action.Enabled = choose.Enabled = folder.Enabled = privateLan.Enabled = false;
        try
        {
            status.Text = "正在检查并准备 Sunshine…";
            int code = installHost.Checked ? await SetupInstall.EnsureServiceAsync(privateLan.Checked) : 0;
            if (code is not (0 or 3010))
                throw new IOException($"Sunshine 安装未完成。Windows 安装程序返回 {code}。");

            string helper = SetupInstall.InstallHelper(folder.Text.Trim());
            restartRequired = code == 3010;
            bool initialized = false;
            if (!restartRequired && installHost.Checked)
            {
                status.Text = "正在检查首次 Sunshine 登录…";
                initialized = await SetupInstall.FinishFirstLoginAsync();
            }
            installed = helper;
            action.Text = restartRequired ? "关闭" : "打开 nnyc";
            status.Text = restartRequired ? "已安装。请先重启 Windows，再运行安装向导完成首次登录。"
                : initialized ? "已安装，管理登录已保存在当前 Windows 用户中。"
                : installHost.Checked ? "已安装。可从首页选择控制端或被控端。" : "PC 控制端已安装。以后可从首页启用被控端。";
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or Win32Exception or InvalidOperationException
            or HttpRequestException or OperationCanceledException or System.Security.Cryptography.CryptographicException
            or System.Text.Json.JsonException or ArgumentException)
        {
            status.Text = e.Message;
        }
        finally
        {
            working = false;
            action.Enabled = true;
            if (installed == null) {
                choose.Enabled = folder.Enabled = true;
                installHost.Enabled = !SetupInstall.ServicePresent;
                privateLan.Enabled = installHost.Checked;
            }
        }
    }
}
