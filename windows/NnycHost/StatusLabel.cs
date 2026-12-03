namespace NnycHost;

internal sealed class StatusLabel : Label
{
    private Control? layout;

    internal StatusLabel()
    {
        AutoSize = true;
        Dock = DockStyle.Top;
        AccessibleRole = AccessibleRole.StatusBar;
    }

    protected override void OnParentChanged(EventArgs e)
    {
        if (layout != null) layout.ClientSizeChanged -= WrapToLayout;
        base.OnParentChanged(e);
        layout = Parent;
        if (layout != null) layout.ClientSizeChanged += WrapToLayout;
        WrapToLayout(null, EventArgs.Empty);
    }

    private void WrapToLayout(object? sender, EventArgs e)
    {
        if (layout != null)
            MaximumSize = new Size(Math.Max(1, layout.ClientSize.Width - layout.Padding.Horizontal - Margin.Horizontal), 0);
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing && layout != null) layout.ClientSizeChanged -= WrapToLayout;
        base.Dispose(disposing);
    }
}
