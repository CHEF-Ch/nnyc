using System.Net;
namespace NnycHost;

internal sealed class NetworkWindow : Form
{
    private readonly ManagedNetwork network = ManagedNetwork.Current;
    private readonly CancellationTokenSource closed = new();
    private readonly TextBox seed = new() { Dock = DockStyle.Fill, Text = ManagedNetwork.Discovery };
    private readonly ListBox devices = new() { Dock = DockStyle.Fill, IntegralHeight = false };
    private readonly Label status = new() { Dock = DockStyle.Fill, AutoEllipsis = true };
    private readonly FlowLayoutPanel actions = new() { Dock = DockStyle.Fill, AutoSize = true };
    internal NetworkWindow(Func<Task> invite)
    {
        Text = "内嵌 EasyTier";
        Font = new Font("Microsoft YaHei UI", 10);
        StartPosition = FormStartPosition.CenterParent;
        WindowSizing.UseLogicalClientSize(this, new Size(600, 400), new Size(510, 360));
        var panel = new TableLayoutPanel { Dock = DockStyle.Fill, Padding = new Padding(18), RowCount = 5, ColumnCount = 1 };
        panel.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        panel.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        panel.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
        panel.RowStyles.Add(new RowStyle(SizeType.Absolute, 62));
        panel.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        panel.Controls.Add(new Label { Text = "引导节点（首次启动后固定）\n跨网连接将使用此节点。请先确认节点可信。\n保持主机窗口打开，已授权设备可自动重连。", AutoSize = true }, 0, 0);
        panel.Controls.Add(seed, 0, 1);
        panel.Controls.Add(devices, 0, 2);
        panel.Controls.Add(status, 0, 3);
        panel.Controls.Add(actions, 0, 4);
        Controls.Add(panel);
        void ActionButton(string title, Func<Task> operation)
        {
            var button = new Button { Text = title, AutoSize = true };
            button.Click += async (_, _) => await RunAsync(operation);
            actions.Controls.Add(button);
        }
        ActionButton("扫码组网", async () =>
        {
            await network.StartAsync(seed.Text.Trim(), closed.Token);
            if (!IsDisposed) await invite();
        });
        ActionButton("刷新连接", async () =>
        {
            if (network.Enabled) await network.StartAsync(seed.Text.Trim(), closed.Token);
        });
        ActionButton("移除所选设备", async () =>
        {
            if (devices.SelectedItem is not Entry selected) return;
            var member = selected.Member;
            if (MessageBox.Show(this, "撤销此设备的组网资格并重启内嵌网络？其他设备会短暂断开。", "移除设备", MessageBoxButtons.YesNo) == DialogResult.Yes)
                await network.RemoveAsync(member, closed.Token);
        });
        WindowTheme.Apply(this, (Button)actions.Controls[0]);
        Shown += async (_, _) => await RunAsync(() => Task.CompletedTask);
        FormClosing += (_, _) => closed.Cancel();
        FormClosed += (_, _) => closed.Cancel();
    }

    private sealed record Entry(ManagedNetwork.Member Member)
    {
        public override string ToString() => $"10.138.239.{Member.Slot}    证书 {Member.Client[..12]}    到期 {Member.Until.LocalDateTime:d}";
    }

    private async Task RunAsync(Func<Task> operation)
    {
        actions.Enabled = false;
        status.Text = "正在检查内嵌网络…";
        try
        {
            await operation();
            if (IsDisposed) return;
            seed.ReadOnly = network.Enabled;
            if (network.Peer.Length != 0) seed.Text = network.Peer;
            devices.Items.Clear();
            foreach (var m in network.Members)
                devices.Items.Add(new Entry(m));
            var routes = await network.StatusAsync(closed.Token);
            if (!IsDisposed) status.Text = routes.Length == 0 ? "等待已配对设备加入。扫码后请在电脑确认，再点刷新连接。" : routes;
        }
        catch (Exception e)
        {
            if (!IsDisposed) status.Text = e is ArgumentException ? "请检查引导地址和端口。" :
                "组网失败。请检查安装包是否包含核心、设备工具是否运行及引导节点是否可达。";
        }
        finally { if (!IsDisposed) actions.Enabled = true; }
    }
}
