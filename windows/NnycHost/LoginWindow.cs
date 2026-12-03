namespace NnycHost;

internal sealed class LoginWindow : Form
{
    private readonly TextBox user = new() { AccessibleName = "用户名", Anchor = AnchorStyles.Left | AnchorStyles.Right };
    private readonly TextBox password = new()
    {
        AccessibleName = "密码",
        Anchor = AnchorStyles.Left | AnchorStyles.Right,
        UseSystemPasswordChar = true
    };
    private readonly Button proceed = new() { Text = "继续", AutoSize = true, MinimumSize = new Size(96, 38) };

    private readonly CheckBox remember = new() { Text = "在此电脑记住登录", AutoSize = true };

    public string Username => user.Text.Trim();
    public bool RememberLogin => remember.Checked;

    public LoginWindow()
    {
        Text = "Sunshine 管理登录";
        Font = new Font("Segoe UI", 11);
        AutoScaleDimensions = new SizeF(96f, 96f);
        AutoScaleMode = AutoScaleMode.Dpi;
        ClientSize = new Size(510, 432);
        MinimumSize = new Size(465, 450);
        StartPosition = FormStartPosition.CenterParent;
        MinimizeBox = false;
        MaximizeBox = false;
        BackColor = Color.FromArgb(246, 249, 252);

        var layout = new TableLayoutPanel
        {
            Dock = DockStyle.Fill, ColumnCount = 2, RowCount = 6, Padding = new Padding(26, 20, 26, 18)
        };
        layout.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 80));
        layout.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        layout.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        layout.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        layout.RowStyles.Add(new RowStyle(SizeType.Absolute, 54));
        layout.RowStyles.Add(new RowStyle(SizeType.Absolute, 54));
        layout.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        layout.RowStyles.Add(new RowStyle(SizeType.Percent, 100));

        var title = new Label { Text = "连接 Sunshine", Font = new Font(Font.FontFamily, 19, FontStyle.Bold), AutoSize = true };
        var hint = new Label { Text = "登录信息只在这台电脑使用。", AutoSize = true, Margin = new Padding(3, 6, 3, 14) };
        var usernameLabel = new Label { Text = "用户名", Anchor = AnchorStyles.Left, AutoSize = true };
        var passwordLabel = new Label { Text = "密码", Anchor = AnchorStyles.Left, AutoSize = true };
        var actions = new FlowLayoutPanel
        {
            Dock = DockStyle.Fill, FlowDirection = FlowDirection.RightToLeft, WrapContents = false,
            Padding = new Padding(0, 10, 0, 0)
        };
        var cancel = new Button { Text = "取消", DialogResult = DialogResult.Cancel, AutoSize = true, MinimumSize = new Size(84, 38) };
        proceed.Click += (_, _) =>
        {
            if (string.IsNullOrWhiteSpace(user.Text))
            {
                user.Focus();
            }
            else if (string.IsNullOrEmpty(password.Text))
            {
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
        layout.Controls.Add(remember, 1, 4);
        layout.Controls.Add(actions, 0, 5);
        layout.SetColumnSpan(actions, 2);
        Controls.Add(layout);
        WindowActions.StyleButtons(this, proceed);

        Shown += (_, _) => user.Focus();
    }

    public string TakePassword()
    {
        string value = password.Text;
        password.Clear();
        return value;
    }
}
