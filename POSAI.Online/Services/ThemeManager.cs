using System;
using System.IO;
using System.Windows;
using System.Windows.Media;

namespace POSAI.App.Services
{
    public static class ThemeManager
    {
        private static readonly string ConfigPath = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
            "POSAI", "theme_preference.txt");

        public static string CurrentTheme { get; private set; } = "Light";

        public static void InitializeTheme()
        {
            try
            {
                if (File.Exists(ConfigPath))
                {
                    var saved = File.ReadAllText(ConfigPath).Trim();
                    if (saved.Equals("Dark", StringComparison.OrdinalIgnoreCase))
                    {
                        ApplyTheme("Dark");
                        return;
                    }
                }
            }
            catch { }

            ApplyTheme("Light");
        }

        public static void ApplyTheme(string themeName)
        {
            if (Application.Current == null) return;

            CurrentTheme = themeName.Equals("Dark", StringComparison.OrdinalIgnoreCase) ? "Dark" : "Light";
            bool isDark = CurrentTheme == "Dark";

            // Modern Dark Obsidian vs Light Slate Palette
            Color bg        = isDark ? Color.FromRgb(15, 23, 42)    : Color.FromRgb(248, 250, 252); // Midnight Navy Slate / Soft Light Slate
            Color surface   = isDark ? Color.FromRgb(30, 41, 59)    : Color.FromRgb(255, 255, 255); // Elevated Dark Slate / Pure White
            Color surfAlt   = isDark ? Color.FromRgb(51, 65, 85)    : Color.FromRgb(241, 245, 249); // Subtle Slate Container / Light Container
            Color text      = isDark ? Color.FromRgb(248, 250, 252) : Color.FromRgb(15, 23, 42); // Crisp White / Deep Charcoal Text
            Color textMuted = isDark ? Color.FromRgb(148, 163, 184) : Color.FromRgb(100, 116, 139); // Muted Light Slate / Muted Dark Slate
            Color border    = isDark ? Color.FromRgb(71, 85, 105)   : Color.FromRgb(203, 213, 225); // Slate Border / Soft Border
            Color accent    = isDark ? Color.FromRgb(99, 102, 241)  : Color.FromRgb(79, 70, 229); // Electric Indigo
            Color neonBlue  = isDark ? Color.FromRgb(56, 189, 248)  : Color.FromRgb(2, 132, 199); // Cyan Blue
            Color hover     = isDark ? Color.FromRgb(51, 65, 85)    : Color.FromRgb(226, 232, 240); // Hover Highlight
            Color success   = isDark ? Color.FromRgb(16, 185, 129)  : Color.FromRgb(16, 185, 129); // Emerald Green
            Color warning   = isDark ? Color.FromRgb(245, 158, 11)  : Color.FromRgb(245, 158, 11); // Amber
            Color danger    = isDark ? Color.FromRgb(239, 68, 68)   : Color.FromRgb(239, 68, 68); // Rose Red

            SetBrush("Brush.Background", bg);
            SetBrush("Brush.Surface",    surface);
            SetBrush("Brush.SurfaceAlt", surfAlt);
            SetBrush("Brush.Text",       text);
            SetBrush("Brush.TextMuted",  textMuted);
            SetBrush("Brush.Border",     border);
            SetBrush("Brush.Accent",     accent);
            SetBrush("Brush.NeonBlue",   neonBlue);
            SetBrush("Brush.Hover",      hover);
            SetBrush("Brush.Success",    success);
            SetBrush("Brush.Warning",    warning);
            SetBrush("Brush.Danger",     danger);

            SetBrush(SystemColors.WindowBrushKey, surface);
            SetBrush(SystemColors.WindowTextBrushKey, text);
            SetBrush(SystemColors.ControlBrushKey, surfAlt);
            SetBrush(SystemColors.ControlTextBrushKey, text);

            try
            {
                Directory.CreateDirectory(Path.GetDirectoryName(ConfigPath)!);
                File.WriteAllText(ConfigPath, CurrentTheme);
            }
            catch { }
        }

        private static void SetBrush(object key, Color color)
        {
            var brush = new SolidColorBrush(color);
            brush.Freeze();
            Application.Current.Resources[key] = brush;
        }
    }
}
