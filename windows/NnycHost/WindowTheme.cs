using System.Runtime.InteropServices;
using Microsoft.Win32;

namespace NnycHost;

internal static class WindowTheme
{
    private const int UseImmersiveDarkMode = 20;

    internal static void Apply(Form window, Button primary)
    {
        bool contrast = SystemInformation.HighContrast;
        bool dark = !contrast && AppsUseDarkTheme();
        window.BackColor = contrast ? SystemColors.Window : Rgb(dark ? 0x182327 : 0xF2F7F8);
        window.ForeColor = contrast ? SystemColors.WindowText : Rgb(dark ? 0xE9F2F3 : 0x18343B);
        ApplyControls(window, primary, contrast, dark);
        if (dark && OperatingSystem.IsWindowsVersionAtLeast(10, 0, 22000))
        {
            window.HandleCreated += (_, _) => SetDarkTitleBar(window);
            if (window.IsHandleCreated) SetDarkTitleBar(window);
        }
    }

    private static void ApplyControls(Control parent, Button primary, bool contrast, bool dark)
    {
        foreach (Control child in parent.Controls)
        {
            if (child is PictureBox or ProgressBar) continue;
            if (child is Button button)
            {
                button.Padding = new Padding(5, 2, 5, 2);
                if (contrast)
                {
                    button.FlatStyle = FlatStyle.System;
                    button.UseVisualStyleBackColor = true;
                    continue;
                }
                bool emphasized = button == primary;
                button.FlatStyle = FlatStyle.Flat;
                button.UseVisualStyleBackColor = false;
                button.FlatAppearance.BorderColor = Rgb(dark ? 0x64949B : 0x246E79);
                button.BackColor = Rgb(dark
                    ? emphasized ? 0x8DD4D8 : 0x26373D
                    : emphasized ? 0x145969 : 0xFFFFFF);
                button.ForeColor = Rgb(emphasized && !dark ? 0xFFFFFF
                    : emphasized && dark ? 0x11282D : dark ? 0xE9F2F3 : 0x18404C);
                continue;
            }
            if (child is TextBoxBase or ComboBox)
            {
                child.BackColor = contrast ? SystemColors.Window : Rgb(dark ? 0x26373D : 0xFFFFFF);
                child.ForeColor = contrast ? SystemColors.WindowText : parent.ForeColor;
            }
            else if (child is CheckBox check && dark)
            {
                check.FlatStyle = FlatStyle.Flat;
                check.BackColor = parent.BackColor;
                check.ForeColor = parent.ForeColor;
                check.FlatAppearance.BorderColor = Rgb(0x8DD4D8);
                check.FlatAppearance.CheckedBackColor = Rgb(0x26373D);
                check.FlatAppearance.MouseOverBackColor = Rgb(0x26373D);
                check.FlatAppearance.MouseDownBackColor = Rgb(0x344950);
            }
            else if (child is Panel && child.BackColor == Color.White)
                child.BackColor = contrast ? SystemColors.Window : Rgb(dark ? 0x26373D : 0xFFFFFF);

            if (child.HasChildren) ApplyControls(child, primary, contrast, dark);
        }
    }

    private static Color Rgb(int rgb) => Color.FromArgb(unchecked((int)0xFF000000) | rgb);

    private static bool AppsUseDarkTheme()
    {
        try {
            return Registry.GetValue(@"HKEY_CURRENT_USER\Software\Microsoft\Windows\CurrentVersion\Themes\Personalize",
                "AppsUseLightTheme", 1) is 0;
        }
        catch (Exception e) when (e is UnauthorizedAccessException or System.Security.SecurityException or IOException)
        { return false; }
    }

    private static void SetDarkTitleBar(Form window)
    {
        int enabled = 1;
        _ = DwmSetWindowAttribute(window.Handle, UseImmersiveDarkMode, ref enabled, sizeof(int));
    }

    [DllImport("dwmapi.dll", ExactSpelling = true)]
    private static extern int DwmSetWindowAttribute(IntPtr hwnd, int attribute, ref int value, int size);
}
