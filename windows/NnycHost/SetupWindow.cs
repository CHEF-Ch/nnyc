using System.ComponentModel;
using System.Diagnostics;

namespace NnycHost;

internal sealed class SetupWindow : Form
{
    private readonly TextBox folder = new() { Dock = DockStyle.Fill, AccessibleName = "nnyc 安装目录" };
    private readonly StatusLabel status = new();
    private readonly ProgressBar progress = new() { Dock = DockStyle.Top, Style = ProgressBarStyle.Marquee, Height = 12, Visible = false, AccessibleName = "安装进度" };
    private readonly CheckBox installHost = new() { AutoSize = true, Text = "安装 Sunshine，允许控制本机" };
    private readonly CheckBox privateLan = new() { AutoSize = true, Text = "允许同一专用网络上的设备连接" };
    private readonly Button choose = new() { Text = "浏览…", AutoSize = true };
    private readonly Button action = new() { Text = "安装", MinimumSize = new Size(110, 42), AutoSize = true };
    private readonly Button cancel = new() { Text = "关闭", MinimumSize = new Size(84, 42), AutoSize = true };
    private string? installed;
    private bool working;
    private bool restartRequired;

    internal SetupWindow()
    {
        Text = "安装 nnyc";
        Font = new Font("Segoe UI", 11);
        AutoScaleDimensions = new SizeF(96f, 96f);
        AutoScaleMode = AutoScaleMode.Dpi;
        WindowSizing.UseLogicalClientSize(this, new Size(600, 425), new Size(540, 385));
        StartPosition = FormStartPosition.CenterScreen;

        folder.Text = SetupInstall.SuggestedFolder();
        bool existing = SetupInstall.ServicePresent;
        installHost.Checked = existing;
        installHost.Enabled = !existing;
        privateLan.Visible = !existing;
        privateLan.Enabled = installHost.Checked;
        installHost.CheckedChanged += (_, _) => privateLan.Enabled = installHost.Checked;
        status.Text = existing ? "已检测到 Sunshine。安装向导将添加 nnyc 助手，并保留 Sunshine 服务、账号和配对。"
            : "可先安装 PC 控制端。要让其他设备控制本机，请勾选 Sunshine。";

        var layout = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 2, RowCount = 8, Padding = new Padding(26), AutoScroll = true };
        layout.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        layout.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        for (int row = 0; row < layout.RowCount; row++)
            layout.RowStyles.Add(row == 6 ? new RowStyle(SizeType.Percent, 100) : new RowStyle(SizeType.AutoSize));
        var heading = new Label { Text = "安装 nnyc", Font = new Font(Font.FontFamily, 20, FontStyle.Bold), AutoSize = true };
        var location = new Label { Text = "nnyc 安装目录", AutoSize = true, Margin = new Padding(3, 14, 3, 3) };
        var buttons = new FlowLayoutPanel { Dock = DockStyle.Top, FlowDirection = FlowDirection.RightToLeft, AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink };
        buttons.Controls.AddRange([action, cancel]);
        layout.Controls.Add(heading, 0, 0);
        layout.SetColumnSpan(heading, 2);
        layout.Controls.Add(status, 0, 1);
        layout.SetColumnSpan(status, 2);
        layout.Controls.Add(location, 0, 2);
        layout.Controls.Add(folder, 0, 3);
        layout.Controls.Add(choose, 1, 3);
        var roles = new FlowLayoutPanel { Dock = DockStyle.Top, FlowDirection = FlowDirection.TopDown, WrapContents = false, AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink };
        roles.Controls.AddRange([installHost, privateLan]);
        layout.Controls.Add(roles, 0, 4);
        layout.SetColumnSpan(roles, 2);
        layout.Controls.Add(progress, 0, 5);
        layout.SetColumnSpan(progress, 2);
        layout.Controls.Add(buttons, 0, 7);
        layout.SetColumnSpan(buttons, 2);
        Controls.Add(layout);
        WindowTheme.Apply(this, action);
        AcceptButton = action;
        CancelButton = cancel;
        cancel.Click += (_, _) => Close();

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
        progress.Visible = true;
        installHost.Enabled = action.Enabled = choose.Enabled = folder.Enabled = privateLan.Enabled = false;
        cancel.Enabled = false;
        try
        {
            string destination = SetupInstall.ResolveInstallFolder(folder.Text.Trim());
            status.Text = installHost.Checked ? "正在检查并准备 Sunshine…" : "正在安装控制端…";
            int code = installHost.Checked ? await SetupInstall.EnsureServiceAsync(privateLan.Checked, () => {
                status.Text = "请在 Windows 权限窗口确认。选择「否」可取消。授权后请等待 Sunshine 安装完成。";
                Update();
            }) : 0;
            if (code is SetupInstall.ElevationCancelled or SetupInstall.MsiCancelled)
            {
                status.Text = code == SetupInstall.ElevationCancelled ? "已取消管理员授权。可重试，或只安装控制端。"
                    : "已取消 Sunshine 安装。可重新运行安装。";
                return;
            }
            if (code is not (0 or 3010))
                throw new IOException($"Sunshine 安装未完成。Windows 安装程序返回 {code}。");

            status.Text = "正在写入 nnyc 程序和开始菜单快捷方式…";
            string helper = await SetupInstall.InstallHelperAsync(destination);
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
            or System.Text.Json.JsonException or ArgumentException or System.Runtime.InteropServices.COMException)
        {
            status.Text = e.Message;
        }
        finally
        {
            working = false;
            progress.Visible = false;
            action.Enabled = cancel.Enabled = true;
            cancel.Visible = !restartRequired;
            if (installed == null) {
                choose.Enabled = folder.Enabled = true;
                installHost.Enabled = !SetupInstall.ServicePresent;
                privateLan.Enabled = installHost.Checked;
            }
        }
    }
}
