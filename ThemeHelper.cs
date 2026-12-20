using Microsoft.Win32;

namespace Blinder;

/// <summary>Applies the Windows light or dark theme to Blinder's own windows.</summary>
internal static class ThemeHelper
{
    private static readonly Color DarkBack = Color.FromArgb(32, 32, 32);
    private static readonly Color DarkFore = Color.FromArgb(240, 240, 240);
    private static readonly Color DarkField = Color.FromArgb(45, 45, 45);
    private static readonly Color DarkBorder = Color.FromArgb(110, 110, 110);

    /// <summary>true if Windows apps use the dark theme (Settings > Personalization > Colors).</summary>
    public static bool IsDark()
    {
        try
        {
            using var key = Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Themes\Personalize");
            return key?.GetValue("AppsUseLightTheme") is int value && value == 0;
        }
        catch
        {
            return false;
        }
    }

    /// <summary>Applies the current theme to the form, its controls and its title bar. Can be called repeatedly.</summary>
    public static void Apply(Form form)
    {
        bool dark = IsDark();

        if (dark)
        {
            form.BackColor = DarkBack;
            form.ForeColor = DarkFore;
        }
        else
        {
            form.ResetBackColor();
            form.ResetForeColor();
        }

        ApplyToChildren(form.Controls, dark);
        SetDarkTitleBar(form, dark);
        form.Invalidate(true);
    }

    private static void ApplyToChildren(Control.ControlCollection controls, bool dark)
    {
        foreach (Control control in controls)
        {
            switch (control)
            {
                case TextBox box:
                    if (dark)
                    {
                        box.BackColor = DarkField;
                        box.ForeColor = DarkFore;
                        box.BorderStyle = BorderStyle.FixedSingle;
                    }
                    else
                    {
                        box.ResetBackColor();
                        box.ResetForeColor();
                        box.BorderStyle = BorderStyle.Fixed3D;
                    }
                    if (box.IsHandleCreated)
                        NativeMethods.SetWindowTheme(box.Handle, dark ? "DarkMode_Explorer" : null, null);
                    break;

                case Button button:
                    if (dark)
                    {
                        button.FlatStyle = FlatStyle.Flat;
                        button.BackColor = DarkField;
                        button.ForeColor = DarkFore;
                        button.FlatAppearance.BorderColor = DarkBorder;
                    }
                    else
                    {
                        button.FlatStyle = FlatStyle.Standard;
                        button.ResetBackColor();
                        button.ResetForeColor();
                        button.UseVisualStyleBackColor = true;
                    }
                    break;
            }

            // Labels, checkboxes, sliders and panels inherit the form's color.
            if (control.HasChildren)
                ApplyToChildren(control.Controls, dark);
        }
    }

    private static void SetDarkTitleBar(Form form, bool dark)
    {
        if (!form.IsHandleCreated)
            return;

        int value = dark ? 1 : 0;
        // Attribute 20 exists since Windows 10 20H1 and in Windows 11; 19 is the one in older Windows 10 builds.
        if (NativeMethods.DwmSetWindowAttribute(form.Handle, NativeMethods.DWMWA_USE_IMMERSIVE_DARK_MODE, ref value, sizeof(int)) != 0)
            NativeMethods.DwmSetWindowAttribute(form.Handle, NativeMethods.DWMWA_USE_IMMERSIVE_DARK_MODE_OLD, ref value, sizeof(int));

        // Forces Windows to repaint the title bar with the new theme.
        NativeMethods.SetWindowPos(form.Handle, IntPtr.Zero, 0, 0, 0, 0,
            NativeMethods.SWP_NOMOVE | NativeMethods.SWP_NOSIZE | NativeMethods.SWP_NOZORDER
            | NativeMethods.SWP_NOACTIVATE | NativeMethods.SWP_FRAMECHANGED);
    }
}
