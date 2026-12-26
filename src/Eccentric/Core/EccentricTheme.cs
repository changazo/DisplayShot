using System;
using System.Drawing;
using Microsoft.Win32;

namespace DisplayShot.Eccentric.Core
{
    /// <summary>
    /// Optional Eccentric-only visual appearance mode (P3-04).
    /// Completely isolated from DisplayShot Basic's fixed Theme.cs so Basic's palette is untouched.
    /// Default is Dark (preserving DisplayShot's original charcoal-blue/lavender/grape palette).
    /// </summary>
    public enum EccentricThemeMode
    {
        Dark = 0,
        Light = 1,
        System = 2
    }

    public sealed class EccentricPalette
    {
        public EccentricThemeMode RequestedMode;
        public EccentricThemeMode ResolvedMode;
        public Color Background;
        public Color Surface;
        public Color Charcoal;
        public Color Slate;
        public Color Muted;
        public Color Lavender;
        public Color Grape;
        public Color GrapeLight;
        public Color Blush;
        public Color AccentText;
        public Color Danger;
        public Color DangerHover;
        public Color Success;
        public Color Warning;
        public Color FocusRing;
        public Color CheckerA;
        public Color CheckerB;

        public bool IsLight { get { return ResolvedMode == EccentricThemeMode.Light; } }

        public static EccentricPalette ForMode(EccentricThemeMode mode)
        {
            EccentricThemeMode resolved = mode == EccentricThemeMode.System
                ? DetectSystemThemeOrDark()
                : mode;

            EccentricPalette p = new EccentricPalette();
            p.RequestedMode = mode;
            p.ResolvedMode = resolved;

            if (resolved == EccentricThemeMode.Light)
            {
                // WCAG 2.1 AA+ high-contrast daylight palette preserving DisplayShot's signature Grape & Lavender identity
                p.Background  = Color.FromArgb(0xF5, 0xF3, 0xF9);
                p.Surface     = Color.FromArgb(0xFF, 0xFF, 0xFF);
                p.Charcoal    = Color.FromArgb(0xE7, 0xE2, 0xF0);
                p.Slate       = Color.FromArgb(0xB9, 0xB0, 0xCC);
                p.Muted       = Color.FromArgb(0x53, 0x4A, 0x66);
                p.Lavender    = Color.FromArgb(0x22, 0x1D, 0x2E);
                p.Grape       = Color.FromArgb(0x6B, 0x4E, 0x71);
                p.GrapeLight  = Color.FromArgb(0x59, 0x3E, 0x5F);
                p.Blush       = Color.FromArgb(0x8B, 0x3A, 0x5E);
                p.AccentText  = Color.FromArgb(0xFF, 0xFF, 0xFF);
                p.Danger      = Color.FromArgb(0xAD, 0x2D, 0x49);
                p.DangerHover = Color.FromArgb(0x91, 0x23, 0x3B);
                p.Success     = Color.FromArgb(0x24, 0x6B, 0x4C);
                p.Warning     = Color.FromArgb(0x8A, 0x56, 0x00);
                p.FocusRing   = Color.FromArgb(0x6B, 0x4E, 0x71);
                p.CheckerA    = Color.FromArgb(0xEC, 0xE8, 0xF4);
                p.CheckerB    = Color.FromArgb(0xDC, 0xD6, 0xE8);
            }
            else
            {
                // Canonical DisplayShot / changazo/page dark palette (aligned bit-for-bit with SharedUi/Theme.cs)
                p.Background  = Color.FromArgb(0x2A, 0x31, 0x3F);
                p.Surface     = Color.FromArgb(0x35, 0x3D, 0x4D);
                p.Charcoal    = Color.FromArgb(0x3A, 0x44, 0x54);
                p.Slate       = Color.FromArgb(0x53, 0x68, 0x7E);
                p.Muted       = Color.FromArgb(0xCD, 0xC5, 0xDD);
                p.Lavender    = Color.FromArgb(0xED, 0xE5, 0xFF);
                p.Grape       = Color.FromArgb(0x6B, 0x4E, 0x71);
                p.GrapeLight  = Color.FromArgb(0x7D, 0x5F, 0x84);
                p.Blush       = Color.FromArgb(0xF5, 0xDD, 0xDD);
                p.AccentText  = Color.FromArgb(0xFF, 0xFF, 0xFF);
                p.Danger      = Color.FromArgb(0xB8, 0x40, 0x5E);
                p.DangerHover = Color.FromArgb(0x9E, 0x32, 0x4E);
                p.Success     = Color.FromArgb(0x2E, 0x7D, 0x5B);
                p.Warning     = Color.FromArgb(0xD9, 0xA1, 0x4A);
                p.FocusRing   = Color.FromArgb(0xC7, 0xB6, 0xF5);
                p.CheckerA    = Color.FromArgb(0x2E, 0x36, 0x46);
                p.CheckerB    = Color.FromArgb(0x24, 0x2B, 0x38);
            }
            return p;
        }

        /// <summary>WCAG 2.1 relative luminance in [0, 1].</summary>
        public static double RelativeLuminance(Color c)
        {
            double r = LinearizeChannel(c.R / 255.0);
            double g = LinearizeChannel(c.G / 255.0);
            double b = LinearizeChannel(c.B / 255.0);
            return 0.2126 * r + 0.7152 * g + 0.0722 * b;
        }

        /// <summary>WCAG 2.1 contrast ratio in [1, 21].</summary>
        public static double ContrastRatio(Color a, Color b)
        {
            double l1 = RelativeLuminance(a);
            double l2 = RelativeLuminance(b);
            double hi = l1 >= l2 ? l1 : l2;
            double lo = l1 >= l2 ? l2 : l1;
            return (hi + 0.05) / (lo + 0.05);
        }

        static double LinearizeChannel(double v)
        {
            return v <= 0.03928 ? (v / 12.92) : Math.Pow((v + 0.055) / 1.055, 2.4);
        }

        public static EccentricThemeMode ParseMode(string text)
        {
            if (string.IsNullOrEmpty(text)) return EccentricThemeMode.Dark;
            string n = text.Trim().ToLowerInvariant();
            if (n == "light") return EccentricThemeMode.Light;
            if (n == "system") return EccentricThemeMode.System;
            return EccentricThemeMode.Dark;
        }

        public static string FormatMode(EccentricThemeMode mode)
        {
            if (mode == EccentricThemeMode.Light) return "light";
            if (mode == EccentricThemeMode.System) return "system";
            return "dark";
        }

        public static EccentricThemeMode DetectSystemThemeOrDark()
        {
            if (Environment.OSVersion.Platform != PlatformID.Win32NT)
                return EccentricThemeMode.Dark;
            try
            {
                using (RegistryKey key = Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Themes\Personalize", false))
                {
                    if (key != null)
                    {
                        object v = key.GetValue("AppsUseLightTheme");
                        if (v is int && ((int)v) == 1)
                            return EccentricThemeMode.Light;
                    }
                }
            }
            catch { }
            return EccentricThemeMode.Dark;
        }
    }
}
