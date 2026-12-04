namespace NnycHost;

internal sealed class LoginWindow : Form
{
    private readonly TextBox user = new() { AccessibleName = HostText.Get("Username"), Anchor = AnchorStyles.Left | AnchorStyles.Right };
    private readonly TextBox password = new()
    {
        AccessibleName = HostText.Get("Password"),
        Anchor = AnchorStyles.Left | AnchorStyles.Right,
        UseSystemPasswordChar = true
    };
    private readonly Button proceed = new() { Text = HostText.Get("Continue"), AutoSize = true, MinimumSize = new Size(96, 38) };

    private readonly CheckBox remember = new() { Text = HostText.Get("RememberLogin"), AutoSize = true };
    private readonly StatusLabel validation = new();

    public string Username => user.Text.Trim();
    public bool RememberLogin => remember.Checked;

    public LoginWindow()
    {
        Text = HostText.Get("SunshineAdminLogin");
        Font = new Font("Segoe UI", 11);
        AutoScaleDimensions = new SizeF(96f, 96f);
        AutoScaleMode = AutoScaleMode.Dpi;
        WindowSizing.UseLogicalClientSize(this, new Size(510, 432), new Size(465, 390));
        StartPosition = FormStartPosition.CenterParent;
        MinimizeBox = false;
        MaximizeBox = false;

        var layout = new TableLayoutPanel
        {
            Dock = DockStyle.Fill, ColumnCount = 2, RowCount = 8, Padding = new Padding(26, 20, 26, 18)
        };
        layout.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 80));
        layout.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        layout.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        layout.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        layout.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        layout.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        layout.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        layout.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        layout.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        layout.RowStyles.Add(new RowStyle(SizeType.Percent, 100));

        var title = new Label { Text = HostText.Get("ConnectSunshine"), Font = new Font(Font.FontFamily, 19, FontStyle.Bold), AutoSize = true };
        var hint = new Label { Text = HostText.Get("SunshineLoginLocal"), AutoSize = true, Margin = new Padding(3, 6, 3, 14) };
        var usernameLabel = new Label { Text = HostText.Get("Username"), Anchor = AnchorStyles.Left, AutoSize = true };
        var passwordLabel = new Label { Text = HostText.Get("Password"), Anchor = AnchorStyles.Left, AutoSize = true };
        var showPassword = new CheckBox { Text = HostText.Get("ShowPassword"), AutoSize = true };
        showPassword.CheckedChanged += (_, _) => password.UseSystemPasswordChar = !showPassword.Checked;
        user.TextChanged += (_, _) => validation.Text = "";
        password.TextChanged += (_, _) => validation.Text = "";
        var actions = new FlowLayoutPanel
        {
            Dock = DockStyle.Fill, FlowDirection = FlowDirection.RightToLeft, WrapContents = false,
            Padding = new Padding(0, 10, 0, 0)
        };
        var cancel = new Button { Text = HostText.Get("Cancel"), DialogResult = DialogResult.Cancel, AutoSize = true, MinimumSize = new Size(84, 38) };
        proceed.Click += (_, _) =>
        {
            if (string.IsNullOrWhiteSpace(user.Text))
            {
                validation.Text = HostText.Get("EnterSunshineUsername");
                user.Focus();
            }
            else if (string.IsNullOrEmpty(password.Text))
            {
                validation.Text = HostText.Get("EnterSunshinePassword");
                password.Focus();
            }
            else
            {
                DialogResult = DialogResult.OK;
            }
        };
        AcceptButton = proceed;
        CancelButton = cancel;
        actions.Controls.AddRange([proceed, cancel]);

        layout.Controls.Add(title, 0, 0);
        layout.SetColumnSpan(title, 2);
        layout.Controls.Add(hint, 0, 1);
        layout.SetColumnSpan(hint, 2);
        layout.Controls.Add(usernameLabel, 0, 2);
        layout.Controls.Add(user, 1, 2);
        layout.Controls.Add(passwordLabel, 0, 3);
        layout.Controls.Add(password, 1, 3);
        layout.Controls.Add(showPassword, 1, 4);
        layout.Controls.Add(remember, 1, 5);
        layout.Controls.Add(validation, 0, 6);
        layout.SetColumnSpan(validation, 2);
        layout.Controls.Add(actions, 0, 7);
        layout.SetColumnSpan(actions, 2);
        Controls.Add(layout);
        WindowTheme.Apply(this, proceed);

        Shown += (_, _) => user.Focus();
    }

    public string TakePassword()
    {
        string value = password.Text;
        password.Clear();
        return value;
    }
}
