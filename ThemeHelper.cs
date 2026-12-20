using Microsoft.Win32;

namespace Blinder;

/// <summary>Aplica el tema claro u oscuro de Windows a las ventanas propias de Blinder.</summary>
internal static class ThemeHelper
{
    private static readonly Color DarkBack = Color.FromArgb(32, 32, 32);
    private static readonly Color DarkFore = Color.FromArgb(240, 240, 240);
    private static readonly Color DarkField = Color.FromArgb(45, 45, 45);
    private static readonly Color DarkBorder = Color.FromArgb(110, 110, 110);

    /// <summary>true si las aplicaciones de Windows usan el tema oscuro (Configuración > Personalización > Colores).</summary>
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

    /// <summary>Aplica el tema actual al formulario, a sus controles y a su barra de título. Se puede llamar varias veces.</summary>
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

            // Etiquetas, casillas, deslizadores y paneles heredan el color del formulario.
            if (control.HasChildren)
                ApplyToChildren(control.Controls, dark);
        }
    }

    private static void SetDarkTitleBar(Form form, bool dark)
    {
        if (!form.IsHandleCreated)
            return;

        int value = dark ? 1 : 0;
        // El atributo 20 existe desde Windows 10 20H1 y en Windows 11; el 19 es el de las compilaciones antiguas de Windows 10.
        if (NativeMethods.DwmSetWindowAttribute(form.Handle, NativeMethods.DWMWA_USE_IMMERSIVE_DARK_MODE, ref value, sizeof(int)) != 0)
            NativeMethods.DwmSetWindowAttribute(form.Handle, NativeMethods.DWMWA_USE_IMMERSIVE_DARK_MODE_OLD, ref value, sizeof(int));

        // Obliga a Windows a repintar la barra de título con el nuevo tema.
        NativeMethods.SetWindowPos(form.Handle, IntPtr.Zero, 0, 0, 0, 0,
            NativeMethods.SWP_NOMOVE | NativeMethods.SWP_NOSIZE | NativeMethods.SWP_NOZORDER
            | NativeMethods.SWP_NOACTIVATE | NativeMethods.SWP_FRAMECHANGED);
    }
}
