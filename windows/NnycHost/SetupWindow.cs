using System.ComponentModel;
using System.Diagnostics;

namespace NnycHost;

internal sealed class SetupWindow : Form
{
    private readonly TextBox folder = new() { Dock = DockStyle.Fill, AccessibleName = HostText.Get("InstallFolder") };
    private readonly StatusLabel status = new();
    private readonly ProgressBar progress = new() { Dock = DockStyle.Top, Style = ProgressBarStyle.Marquee, Height = 12, Visible = false, AccessibleName = HostText.Get("SetupProgress") };
    private readonly CheckBox installHost = new() { AutoSize = true, Text = HostText.Get("InstallSunshine") };
    private readonly CheckBox installEasyTier = new() { AutoSize = true, Text = HostText.Get("EasyTierInstallOption") };
    private readonly CheckBox privateLan = new() { AutoSize = true, Checked = true, Text = HostText.Get("AllowPrivateLan") };
    private readonly Button choose = new() { Text = HostText.Get("Browse"), AutoSize = true };
    private readonly Button action = new() { Text = HostText.Get("Install"), MinimumSize = new Size(110, 42), AutoSize = true };
    private readonly Button cancel = new() { Text = HostText.Get("Close"), MinimumSize = new Size(84, 42), AutoSize = true };
    private string? installed;
    private bool working;
    private bool restartRequired;

    internal SetupWindow()
    {
        Text = HostText.Get("SetupTitle");
        Font = new Font("Segoe UI", 11);
        AutoScaleDimensions = new SizeF(96f, 96f);
        AutoScaleMode = AutoScaleMode.Dpi;
        WindowSizing.UseLogicalClientSize(this, new Size(600, 425), new Size(540, 385));
        StartPosition = FormStartPosition.CenterScreen;

        folder.Text = SetupInstall.SuggestedFolder();
        bool existing = SetupInstall.ServicePresent;
        installHost.Checked = existing;
        installHost.Enabled = !existing;
        privateLan.Enabled = installHost.Checked;
        installHost.CheckedChanged += (_, _) => privateLan.Enabled = installHost.Checked;
        status.Text = existing ? HostText.Get("ExistingSunshine")
            : HostText.Get("SetupClientHint");

        var layout = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 2, RowCount = 8, Padding = new Padding(26), AutoScroll = true };
        layout.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        layout.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        for (int row = 0; row < layout.RowCount; row++)
            layout.RowStyles.Add(row == 6 ? new RowStyle(SizeType.Percent, 100) : new RowStyle(SizeType.AutoSize));
        var heading = new Label { Text = HostText.Get("SetupTitle"), Font = new Font(Font.FontFamily, 20, FontStyle.Bold), AutoSize = true };
        var location = new Label { Text = HostText.Get("InstallFolder"), AutoSize = true, Margin = new Padding(3, 14, 3, 3) };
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
        installEasyTier.Visible = EasyTierSetup.BundlePresent;
        roles.Controls.AddRange([installHost, privateLan, installEasyTier]);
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
            using var dialog = new FolderBrowserDialog { SelectedPath = folder.Text, Description = HostText.Get("ChooseInstallFolder") };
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
        installHost.Enabled = action.Enabled = choose.Enabled = folder.Enabled = privateLan.Enabled = installEasyTier.Enabled = false;
        cancel.Enabled = false;
        try
        {
            string destination = SetupInstall.ResolveInstallFolder(folder.Text.Trim());
            status.Text = installHost.Checked ? HostText.Get("PreparingSunshine") : HostText.Get("InstallingClient");
            string? privateLanHelper = privateLan.Checked ? Path.Combine(destination, "nnyc-host.exe") : null;
            int code = installHost.Checked ? await SetupInstall.EnsureServiceAsync(privateLanHelper, () => {
                status.Text = HostText.Get("SunshineSetupElevation");
                Update();
            }) : 0;
            if (code is SetupInstall.ElevationCancelled or SetupInstall.MsiCancelled)
            {
                status.Text = code == SetupInstall.ElevationCancelled ? HostText.Get("SetupElevationCancelled")
                    : HostText.Get("SetupSunshineCancelled");
                return;
            }
            if (code is not (0 or 3010))
                throw new IOException(HostText.Format("MsiExitCode", code));

            status.Text = HostText.Get("WritingApplication");
            string helper = await SetupInstall.InstallHelperAsync(destination);
            installed = helper;
            restartRequired = code == 3010;
            action.Text = restartRequired ? HostText.Get("Close") : HostText.Get("OpenNnyc");
            var login = FirstLoginOutcome.NoPending;
            if (!restartRequired && installHost.Checked)
            {
                status.Text = HostText.Get("CheckingFirstSunshineLogin");
                login = await SetupInstall.FinishFirstLoginAsync();
            }
            status.Text = restartRequired ? HostText.Get("SetupRestartRequired")
                : login == FirstLoginOutcome.Ready ? HostText.Get("SetupWithLogin")
                : login == FirstLoginOutcome.ExistingLogin ? HostText.Get("SetupWithExistingLogin")
                : installHost.Checked ? HostText.Get("SetupReady") : HostText.Get("SetupClientOnly");
            if (installHost.Checked && privateLan.Checked) status.Text += "\r\n" + HostText.Get("FirewallReady");
            if (installEasyTier.Checked && !restartRequired)
            {
                string setupFinished = status.Text;
                status.Text = HostText.Get("EasyTierInstalling");
                int easytierResult = await EasyTierSetup.EnsureInstalledAsync(destination);
                if (easytierResult == 3010)
                {
                    restartRequired = true;
                    action.Text = HostText.Get("Close");
                }
                status.Text = setupFinished + "\r\n" + (easytierResult == 0
                    ? HostText.Get("EasyTierInstalled")
                    : easytierResult == 3010 ? HostText.Get("SetupRestartRequired")
                    : HostText.Format("EasyTierInstallFailed", easytierResult));
            }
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
                installEasyTier.Enabled = true;
            }
        }
    }
}
