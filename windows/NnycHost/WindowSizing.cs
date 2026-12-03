namespace NnycHost;

internal static class WindowSizing
{
    internal static void UseLogicalClientSize(Form form, Size initial, Size minimum)
    {
        form.ClientSize = initial;
        form.Load += (_, _) =>
        {
            int dpi = form.DeviceDpi;
            var frame = new Size(form.Width - form.ClientSize.Width, form.Height - form.ClientSize.Height);
            Size Scale(Size size) => new((int)Math.Round(size.Width * dpi / 96d), (int)Math.Round(size.Height * dpi / 96d));
            Size workArea = Screen.FromControl(form).WorkingArea.Size;
            Size minimumOuter = Scale(minimum) + frame;
            form.MinimumSize = new Size(Math.Min(minimumOuter.Width, workArea.Width), Math.Min(minimumOuter.Height, workArea.Height));
            Size initialOuter = Scale(initial) + frame;
            form.Size = new Size(Math.Min(initialOuter.Width, workArea.Width), Math.Min(initialOuter.Height, workArea.Height));
        };
    }
}
