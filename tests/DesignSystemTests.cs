using System;
using System.Drawing;
using DisplayShot;
using DisplayShot.Eccentric.Core;
using DisplayShot.Eccentric.Ui;

namespace DisplayShot.Tests
{
    /// <summary>
    /// Automated Design Engineering Guardrails (WCAG 2.1 AA contrast, changazo/page parity,
    /// PerMonitorV2 DPI responsive toolbar geometry across 100%-200% DPI & narrow portrait monitors).
    /// </summary>
    internal static class DesignSystemTests
    {
        static int passed = 0;
        static int failed = 0;

        static void Check(string name, bool cond, string detail)
        {
            if (cond)
            {
                passed++;
                Console.WriteLine("PASS: " + name);
            }
            else
            {
                failed++;
                Console.WriteLine("FAIL: " + name + " -- " + detail);
            }
        }

        public static int Main(string[] args)
        {
            TestCanonicalDarkParity();
            TestWcagContrastRatios();
            TestResponsiveToolbarDpiLayout();
            TestLiveThemeAuthority();

            Console.WriteLine("Design System Summary: " + passed + " passed, " + failed + " failed");
            return failed == 0 ? 0 : 1;
        }

        static void TestCanonicalDarkParity()
        {
            EccentricPalette d = EccentricPalette.ForMode(EccentricThemeMode.Dark);
            Check("DS-01 Dark Background matches Theme.Background (#2A313F)", d.Background == Theme.Background, d.Background.ToString());
            Check("DS-02 Dark Surface matches Theme.Surface (#353D4D)", d.Surface == Theme.Surface, d.Surface.ToString());
            Check("DS-03 Dark Charcoal matches Theme.Charcoal (#3A4454)", d.Charcoal == Theme.Charcoal, d.Charcoal.ToString());
            Check("DS-04 Dark Lavender matches Theme.Lavender (#EDE5FF)", d.Lavender == Theme.Lavender, d.Lavender.ToString());
            Check("DS-05 Dark Grape matches Theme.Grape (#6B4E71)", d.Grape == Theme.Grape, d.Grape.ToString());
        }

        static void TestWcagContrastRatios()
        {
            EccentricPalette[] modes = new[]
            {
                EccentricPalette.ForMode(EccentricThemeMode.Dark),
                EccentricPalette.ForMode(EccentricThemeMode.Light)
            };

            for (int i = 0; i < modes.Length; i++)
            {
                EccentricPalette p = modes[i];
                string tag = p.IsLight ? "Light" : "Dark";

                double rPrimaryBg = EccentricPalette.ContrastRatio(p.Lavender, p.Background);
                double rPrimarySurf = EccentricPalette.ContrastRatio(p.Lavender, p.Surface);
                double rMutedBg = EccentricPalette.ContrastRatio(p.Muted, p.Background);
                double rAccentBtn = EccentricPalette.ContrastRatio(p.AccentText, p.Grape);
                double rDangerBtn = EccentricPalette.ContrastRatio(p.AccentText, p.Danger);
                double rSuccessBtn = EccentricPalette.ContrastRatio(p.AccentText, p.Success);
                double rWarnBg = EccentricPalette.ContrastRatio(p.Warning, p.Background);
                double rFocusBg = EccentricPalette.ContrastRatio(p.FocusRing, p.Background);

                Check("DS-WCAG-" + tag + "-01 Primary text vs Background >= 7.0:1 (AAA)", rPrimaryBg >= 7.0, rPrimaryBg.ToString("0.00"));
                Check("DS-WCAG-" + tag + "-02 Primary text vs Surface >= 7.0:1 (AAA)", rPrimarySurf >= 7.0, rPrimarySurf.ToString("0.00"));
                Check("DS-WCAG-" + tag + "-03 Muted text vs Background >= 4.5:1 (AA)", rMutedBg >= 4.5, rMutedBg.ToString("0.00"));
                Check("DS-WCAG-" + tag + "-04 Accent button text vs Grape >= 4.5:1 (AA)", rAccentBtn >= 4.5, rAccentBtn.ToString("0.00"));
                Check("DS-WCAG-" + tag + "-05 Danger button text vs Danger >= 4.5:1 (AA)", rDangerBtn >= 4.5, rDangerBtn.ToString("0.00"));
                Check("DS-WCAG-" + tag + "-06 Success button text vs Success >= 4.5:1 (AA)", rSuccessBtn >= 4.5, rSuccessBtn.ToString("0.00"));
                Check("DS-WCAG-" + tag + "-07 Warning text vs Background >= 4.5:1 (AA)", rWarnBg >= 4.5, rWarnBg.ToString("0.00"));
                Check("DS-WCAG-" + tag + "-08 FocusRing vs Background >= 3.0:1 (UI AA)", rFocusBg >= 3.0, rFocusBg.ToString("0.00"));
            }
        }

        static void TestResponsiveToolbarDpiLayout()
        {
            // Verify responsive toolbar fits strictly within monitor width across 100%, 125%, 150%, 200% DPI
            // on both 1920px landscape and 1080px narrow portrait monitors (CFG-10)
            float[] scales = new[] { 1.0f, 1.25f, 1.5f, 2.0f };
            for (int i = 0; i < scales.Length; i++)
            {
                float sc = scales[i];
                int itemW = DpiLayout.S(32, sc);
                int itemH = DpiLayout.S(32, sc);
                int gap = DpiLayout.S(8, sc);
                int padX = DpiLayout.S(12, sc);
                int padY = DpiLayout.S(8, sc);

                int rows, cols;
                Size szPortrait = DpiLayout.ComputeResponsiveToolbarSize(18, itemW, itemH, gap, padX, padY, 1080 - DpiLayout.S(16, sc), out rows, out cols);
                Check("DS-DPI-Portrait-" + (int)(sc * 100) + "% fits within 1080px portrait monitor",
                    szPortrait.Width <= 1080 && rows >= 1 && cols >= 1 && rows * cols >= 18,
                    "w=" + szPortrait.Width + " h=" + szPortrait.Height + " rows=" + rows + " cols=" + cols);
            }

            // Specifically check 200% DPI portrait forces multi-row wrap rather than overflowing
            int r200, c200;
            Size sz200 = DpiLayout.ComputeResponsiveToolbarSize(18, 64, 64, 16, 24, 16, 1048, out r200, out c200);
            Check("DS-DPI-Wrap 200% portrait wraps cleanly into >= 2 balanced rows", r200 >= 2 && sz200.Width <= 1048,
                "w=" + sz200.Width + " rows=" + r200 + " cols=" + c200);
        }

        static void TestLiveThemeAuthority()
        {
            int fired = 0;
            EventHandler h = delegate { fired++; };
            EccentricUiTheme.ThemeChanged += h;
            try
            {
                EccentricUiTheme.SetMode(EccentricThemeMode.Light, true);
                bool lightActive = EccentricUiTheme.Current.IsLight && fired == 1;
                EccentricUiTheme.SetMode(EccentricThemeMode.Dark, true);
                bool darkActive = !EccentricUiTheme.Current.IsLight && fired == 2;
                Check("DS-THEME-01 EccentricUiTheme switches Dark<->Light live and notifies listeners", lightActive && darkActive, "fired=" + fired);
            }
            finally
            {
                EccentricUiTheme.ThemeChanged -= h;
            }
        }
    }
}
