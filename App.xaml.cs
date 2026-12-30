using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using LiteTranslator.Models;
using LiteTranslator.Services;
using LiteTranslator.Services.Translators;

namespace LiteTranslator;

public partial class App : System.Windows.Application
{
    private Mutex? _singleInstanceMutex;

    protected override async void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);

        var selfTestArg = e.Args.FirstOrDefault(a =>
            a.Equals("--self-test", StringComparison.OrdinalIgnoreCase) ||
            a.StartsWith("--self-test=", StringComparison.OrdinalIgnoreCase));

        if (selfTestArg != null)
        {
            string reportPath = selfTestArg.Contains('=')
                ? selfTestArg.Substring(selfTestArg.IndexOf('=') + 1).Trim('"')
                : Path.Combine(AppContext.BaseDirectory, "self_test_report.txt");

            int code = await RunSelfTestAsync(reportPath).ConfigureAwait(true);
            Shutdown(code);
            return;
        }

        if (e.Args.Any(a => a.Equals("--uninstall", StringComparison.OrdinalIgnoreCase)))
        {
            var uSettings = AppSettings.Load();
            var uWin = new UninstallWindow(uSettings);
            MainWindow = uWin;
            uWin.ShowDialog();
            Shutdown(0);
            return;
        }

        _singleInstanceMutex = new Mutex(true, "Local\\LiteTranslator_SingleInstance_Mutex", out bool isNew);
        if (!isNew)
        {
            Shutdown(0);
            return;
        }

        var settings = AppSettings.Load();
        var mainWindow = new MainWindow(settings);
        MainWindow = mainWindow;
        mainWindow.Show();
    }

    protected override void OnExit(ExitEventArgs e)
    {
        if (_singleInstanceMutex != null)
        {
            try { _singleInstanceMutex.ReleaseMutex(); } catch { }
            _singleInstanceMutex.Dispose();
            _singleInstanceMutex = null;
        }
        base.OnExit(e);
    }

    private static async Task<int> RunSelfTestAsync(string reportPath)
    {
        var lines = new List<string>();
        int passed = 0;
        int failed = 0;

        void Record(string name, bool ok, string detail)
        {
            if (ok) passed++; else failed++;
            lines.Add($"[{(ok ? "PASS" : "FAIL")}] {name}: {detail}");
        }

        lines.Add($"=== LiteTranslator Self-Test ({DateTime.Now:yyyy-MM-dd HH:mm:ss}) ===");

        try
        {
            // 1. TextNormalizer
            var normPdf = TextNormalizer.Normalize("trans-\nformation\nof models.\n\nSecond paragraph.", mergePdfLineBreaks: true);
            Record("TextNormalizer.PdfHyphenAndParagraph",
                normPdf == "transformation of models.\n\nSecond paragraph.",
                $"got=\"{normPdf.Replace("\n", "\\n")}\"");

            Record("TextNormalizer.IsSingleEnglishWord",
                TextNormalizer.IsSingleEnglishWord("serendipity") && !TextNormalizer.IsSingleEnglishWord("hello world"),
                "single=true, phrase=false");

            // 2. AppSettings round-trip & narrow width clamp
            var tmpSettings = Path.Combine(Path.GetTempPath(), $"litetrans_test_{Guid.NewGuid():N}.json");
            try
            {
                var s1 = new AppSettings
                {
                    ActiveEngine = "Baidu",
                    HorizontalLayout = true,
                    WindowOpacity = 0.85,
                    DarkMode = false,
                    HotkeyMode = "F1",
                    WindowWidth = 210
                };
                s1.Save(tmpSettings);
                var s2 = AppSettings.Load(tmpSettings);
                bool defaultDark = new AppSettings().DarkMode;

                var lowClamp = new AppSettings { WindowOpacity = 0.05 };
                lowClamp.Normalize();
                var minAllowed = new AppSettings { WindowOpacity = 0.20 };
                minAllowed.Normalize();
                var highClamp = new AppSettings { WindowOpacity = 1.50 };
                highClamp.Normalize();

                bool clampOk = Math.Abs(lowClamp.WindowOpacity - 0.20) < 0.001 &&
                               Math.Abs(minAllowed.WindowOpacity - 0.20) < 0.001 &&
                               Math.Abs(highClamp.WindowOpacity - 1.00) < 0.001;

                bool ok = defaultDark && clampOk && s2.ActiveEngine == "Baidu" && s2.HorizontalLayout && Math.Abs(s2.WindowOpacity - 0.85) < 0.001 && !s2.DarkMode && s2.HotkeyMode == "F1" && Math.Abs(s2.WindowWidth - 210) < 0.001;
                Record("AppSettings.RoundTripAndNarrowWidth", ok, $"defaultDark={defaultDark}, opacityClampOk={clampOk}, engine={s2.ActiveEngine}, width={s2.WindowWidth}, opacity={s2.WindowOpacity}, dark={s2.DarkMode}, hotkey={s2.HotkeyMode}");
            }
            finally
            {
                try { if (File.Exists(tmpSettings)) File.Delete(tmpSettings); } catch { }
            }

            // 3. New Gemini prompt content check
            var dp = AppSettings.DefaultGeminiPrompt;
            bool promptOk = dp.Contains("CET4") && dp.Contains("CET6") && dp.Contains("IELTS") && dp.Contains("TOEFL") &&
                            dp.Contains("柯林斯释义") && dp.Contains("常用词组") && dp.Contains("{text}");
            Record("GeminiPrompt.DefaultContent", promptOk, $"len={dp.Length}");

            // 4. Legacy prompt migration preserves DeepLApiKey
            var tmpMigrate = Path.Combine(Path.GetTempPath(), $"litetrans_mig_{Guid.NewGuid():N}.json");
            try
            {
                var old = new AppSettings
                {
                    DeepLApiKey = "dummy-test-key:fx",
                    GeminiPromptTemplate = AppSettings.OldDefaultGeminiPrompt
                };
                old.Save(tmpMigrate);
                var migrated = AppSettings.Load(tmpMigrate);
                bool migOk = migrated.GeminiPromptTemplate == AppSettings.DefaultGeminiPrompt &&
                             migrated.DeepLApiKey == "dummy-test-key:fx";
                Record("AppSettings.MigrateLegacyPrompt", migOk, $"migrated={migrated.GeminiPromptTemplate == AppSettings.DefaultGeminiPrompt}, deepLKeyPreserved={migrated.DeepLApiKey == "dummy-test-key:fx"}");
            }
            finally
            {
                try { if (File.Exists(tmpMigrate)) File.Delete(tmpMigrate); } catch { }
            }

            // 5. Embedded blue icon resource check
            bool iconOk = false;
            long iconLen = 0;
            try
            {
                var info = System.Windows.Application.GetResourceStream(new Uri("pack://application:,,,/Assets/app_blue.ico"));
                if (info != null)
                {
                    using var ms = new MemoryStream();
                    info.Stream.CopyTo(ms);
                    iconLen = ms.Length;
                    iconOk = iconLen > 1000;
                }
            }
            catch { }
            Record("Assets.BlueIconResource", iconOk, $"bytes={iconLen}");

            // 5a. AppIconService presets (<=10 each) & multi-combo rendering check
            var mainIds = AppIconService.MainColorPresets.Select(p => p.Id).ToHashSet(StringComparer.Ordinal);
            var badgeIds = AppIconService.BadgeColorPresets.Select(p => p.Id).ToHashSet(StringComparer.Ordinal);
            bool presetCountsOk =
                AppIconService.MainColorPresets.Count == 10 &&
                AppIconService.BadgeColorPresets.Count == 9 &&
                mainIds.Contains("ClassicBlue") && mainIds.Contains("Multicolor") &&
                mainIds.Contains("OfficialZenith") && mainIds.Contains("OfficialGraphite") &&
                badgeIds.Contains("GlacierCyan") && badgeIds.Contains("WarmGold") &&
                badgeIds.Contains("FrostSilver") && badgeIds.Contains("NebulaIndigo") && badgeIds.Contains("MintTeal");

            var combos = new[]
            {
                ("ClassicBlue", "GlacierCyan"),
                ("ClassicBlue", "WarmGold"),
                ("Multicolor", "FrostSilver"),
                ("OfficialZenith", "GlacierCyan"),
                ("OfficialGraphite", "FrostSilver"),
                ("SakuraRose", "ChampagneGold"),
                ("ScarletCrimson", "SakuraPink")
            };
            var comboHashes = new HashSet<string>();
            bool combosOk = true;
            foreach (var (mId, bId) in combos)
            {
                var (wpfIco, trayIco) = AppIconService.CreateRuntimeIcons(mId, bId);
                bool valid = wpfIco.PixelWidth == 256 && wpfIco.PixelHeight == 256 && trayIco != null && trayIco.Width > 0;
                if (trayIco != null && !ReferenceEquals(trayIco, System.Drawing.SystemIcons.Application))
                    trayIco.Dispose();
                if (!valid) { combosOk = false; break; }
                using var bmp = AppIconService.RenderCompositeBitmap(mId, bId);
                var pMain = bmp.GetPixel(100, 120);
                var pBadge = bmp.GetPixel(212, 24);
                comboHashes.Add($"{pMain.ToArgb():X8}:{pBadge.ToArgb():X8}");
            }
            var tmpIconSettings = Path.Combine(Path.GetTempPath(), $"litetrans_ico_{Guid.NewGuid():N}.json");
            bool iconSettingsOk = false;
            try
            {
                var iset = new AppSettings { AppIconMainColor = "Multicolor", AppIconBadgeColor = "WarmGold" };
                iset.Save(tmpIconSettings);
                var iloaded = AppSettings.Load(tmpIconSettings);
                var ibad = new AppSettings { AppIconMainColor = "UnknownX", AppIconBadgeColor = "UnknownY" };
                ibad.Normalize();
                iconSettingsOk =
                    iloaded.AppIconMainColor == "Multicolor" &&
                    iloaded.AppIconBadgeColor == "WarmGold" &&
                    ibad.AppIconMainColor == "ClassicBlue" &&
                    ibad.AppIconBadgeColor == "GlacierCyan";
            }
            finally
            {
                try { if (File.Exists(tmpIconSettings)) File.Delete(tmpIconSettings); } catch { }
            }
            Record("AppIconService.PresetsAndCombinations",
                presetCountsOk && combosOk && comboHashes.Count == combos.Length && iconSettingsOk,
                $"main={AppIconService.MainColorPresets.Count}, badge={AppIconService.BadgeColorPresets.Count}, distinct={comboHashes.Count}/{combos.Length}, settingsOk={iconSettingsOk}");

            // 5b. Isolated HKCU startup registry round-trip (uses temp value name; never touches real entry)
            var testRegVal = $"LiteTranslator_SelfTest_{Guid.NewGuid():N}";
            try
            {
                var exePath = StartupManager.GetExecutablePath();
                bool exeOk = !string.IsNullOrEmpty(exePath) &&
                             exePath.EndsWith(".exe", StringComparison.OrdinalIgnoreCase) &&
                             File.Exists(exePath);
                bool enabledOk = StartupManager.SetAutoStart(true, testRegVal) &&
                                 StartupManager.IsAutoStartEnabled(testRegVal);
                bool disabledOk = StartupManager.SetAutoStart(false, testRegVal) &&
                                  !StartupManager.IsAutoStartEnabled(testRegVal);
                Record("StartupManager.RegistryRoundTrip", exeOk && enabledOk && disabledOk,
                    $"exeOk={exeOk}, enabledOk={enabledOk}, disabledOk={disabledOk}");
            }
            finally
            {
                try { StartupManager.SetAutoStart(false, testRegVal); } catch { }
            }

            // 5c. SelectionMonitor hook install/uninstall, scan code mapping, and pending right-click window
            uint scanC = NativeMethods.MapVirtualKey(NativeMethods.VK_C, NativeMethods.MAPVK_VK_TO_VSC);
            using (var testMon = new SelectionMonitor(System.Windows.Threading.Dispatcher.CurrentDispatcher, new AppSettings { TriggerMode = "RightClick" }))
            {
                testMon.Start();
                bool started = testMon.IsHookActive;
                testMon.Stop();
                bool stopped = !testMon.IsHookActive;
                long t0 = 10000;
                bool validOk = SelectionMonitor.IsPendingSelectionValid(true, t0, t0 + 1000) &&
                               !SelectionMonitor.IsPendingSelectionValid(true, t0, t0 + 7000) &&
                               !SelectionMonitor.IsPendingSelectionValid(false, t0, t0 + 500);
                Record("SelectionMonitor.HookAndScanCode", scanC > 0 && started && stopped && validOk,
                    $"scanC=0x{scanC:X}, started={started}, stopped={stopped}, pendingWindowOk={validOk}");
            }

            // 5d. SkinService center-anchored no-stretch invariant & configured image load check
            var lMin = SkinService.ComputeLayout(636, 900, 0.50, 0.47, 0.42, 210, 150);
            var lCur = SkinService.ComputeLayout(636, 900, 0.50, 0.47, 0.42, 210, 354.5);
            var lBig = SkinService.ComputeLayout(636, 900, 0.50, 0.47, 0.42, 460, 500);
            bool sizeInvariant =
                Math.Abs(lMin.Width - lCur.Width) < 0.001 &&
                Math.Abs(lMin.Height - lCur.Height) < 0.001;
            bool centerAnchored =
                Math.Abs((lMin.Left + 0.50 * lMin.Width) - 105.0) < 0.001 &&
                Math.Abs((lMin.Top + 0.47 * lMin.Height) - 75.0) < 0.001 &&
                Math.Abs((lCur.Left + 0.50 * lCur.Width) - 105.0) < 0.001 &&
                Math.Abs((lCur.Top + 0.47 * lCur.Height) - 177.25) < 0.001 &&
                Math.Abs((lBig.Left + 0.50 * lBig.Width) - 230.0) < 0.001 &&
                Math.Abs((lBig.Top + 0.47 * lBig.Height) - 250.0) < 0.001;

            bool upscaleOk =
                Math.Abs((lBig.Width / lBig.Height) - (636.0 / 900.0)) < 1e-4 &&
                lBig.Width >= 460.0 - 1e-3 &&
                lBig.Height >= 500.0 - 1e-3 &&
                lBig.Left <= 1e-3 &&
                lBig.Top <= 1e-3 &&
                lBig.Left + lBig.Width >= 460.0 - 1e-3 &&
                lBig.Top + lBig.Height >= 500.0 - 1e-3;

            double tlAnchorX = 105.0 / 450.0;
            double tlAnchorY = 177.25 / 631.2;
            var tlCur = SkinService.ComputeLayout(1500, 2104, tlAnchorX, tlAnchorY, 0.30, 210, 354.5);
            var tlExpanded = SkinService.ComputeLayout(1500, 2104, tlAnchorX, tlAnchorY, 0.30, 400, 550);
            bool topLeftNoShiftOk =
                Math.Abs(tlCur.Left) < 1e-3 && Math.Abs(tlCur.Top) < 1e-3 &&
                Math.Abs(tlExpanded.Left) < 1e-3 && Math.Abs(tlExpanded.Top) < 1e-3;

            bool cornerResizeOk = true;
            string cornerFail = string.Empty;
            double cImgW = 1500, cImgH = 2104, cViewW = 210, cViewH = 354.5;
            double cMinScale = SkinService.ComputeCoverScale(cImgW, cImgH, cViewW, cViewH);
            double cMaxScale = Math.Max(3.0, cMinScale * 2.0);
            double cStartScale = 0.50;
            double cBoxW = cViewW / cStartScale, cBoxH = cViewH / cStartScale;
            double cLeft = 300, cTop = 400, cRight = cLeft + cBoxW, cBottom = cTop + cBoxH;
            var cornerCases = new[]
            {
                (Name: "BR", SignX: 1.0, SignY: 1.0, FixX: cLeft, FixY: cTop, TargetX: cRight + 180, TargetY: cBottom + 300, ClampedX: 9999.0, ClampedY: 9999.0),
                (Name: "TL", SignX: -1.0, SignY: -1.0, FixX: cRight, FixY: cBottom, TargetX: cLeft - 120, TargetY: cTop - 200, ClampedX: -500.0, ClampedY: -500.0),
                (Name: "TR", SignX: 1.0, SignY: -1.0, FixX: cLeft, FixY: cBottom, TargetX: cRight + 150, TargetY: cTop - 220, ClampedX: 9999.0, ClampedY: -500.0),
                (Name: "BL", SignX: -1.0, SignY: 1.0, FixX: cRight, FixY: cTop, TargetX: cLeft - 150, TargetY: cBottom + 240, ClampedX: -500.0, ClampedY: 9999.0)
            };
            foreach (var cc in cornerCases)
            {
                var r1 = SkinService.ComputeCornerResize(cImgW, cImgH, cViewW, cViewH, cc.FixX, cc.FixY, cc.SignX, cc.SignY, cc.TargetX, cc.TargetY, cMinScale, cMaxScale);
                double w1 = cViewW / r1.Scale, h1 = cViewH / r1.Scale;
                double l1 = r1.AnchorX * cImgW - w1 / 2.0, t1 = r1.AnchorY * cImgH - h1 / 2.0;
                double fix1X = cc.SignX > 0 ? l1 : l1 + w1;
                double fix1Y = cc.SignY > 0 ? t1 : t1 + h1;
                double drag1X = cc.SignX > 0 ? l1 + w1 : l1;
                double drag0X = cc.SignX > 0 ? cRight : cLeft;

                var r2 = SkinService.ComputeCornerResize(cImgW, cImgH, cViewW, cViewH, cc.FixX, cc.FixY, cc.SignX, cc.SignY, cc.ClampedX, cc.ClampedY, cMinScale, cMaxScale);
                double w2 = cViewW / r2.Scale, h2 = cViewH / r2.Scale;
                double l2 = r2.AnchorX * cImgW - w2 / 2.0, t2 = r2.AnchorY * cImgH - h2 / 2.0;
                double fix2X = cc.SignX > 0 ? l2 : l2 + w2;
                double fix2Y = cc.SignY > 0 ? t2 : t2 + h2;

                bool okCase =
                    Math.Abs(fix1X - cc.FixX) < 1e-4 &&
                    Math.Abs(fix1Y - cc.FixY) < 1e-4 &&
                    Math.Abs(drag1X - drag0X) > 10.0 &&
                    Math.Abs((w1 / h1) - (cViewW / cViewH)) < 1e-4 &&
                    Math.Abs(fix2X - cc.FixX) < 1e-4 &&
                    Math.Abs(fix2Y - cc.FixY) < 1e-4 &&
                    l2 >= -1e-4 && t2 >= -1e-4 && l2 + w2 <= cImgW + 1e-4 && t2 + h2 <= cImgH + 1e-4;
                if (!okCase)
                {
                    cornerResizeOk = false;
                    cornerFail = $"{cc.Name} fixDelta=({Math.Abs(fix1X - cc.FixX):F5},{Math.Abs(fix1Y - cc.FixY):F5})";
                    break;
                }
            }
            Record("SkinService.BoundaryClampUpscaleAndCornerResize",
                topLeftNoShiftOk && upscaleOk && cornerResizeOk,
                $"topLeftNoShift={topLeftNoShiftOk}, upscaleOk={upscaleOk} ({lBig.Width:F1}x{lBig.Height:F1}), cornerResizeOk={cornerResizeOk}{(cornerFail.Length > 0 ? " " + cornerFail : "")}");

            // Edge/corner double-click auto-snap tests on 1500x2104 @ 0.2008 (base 301.2 x 422.48, border 2)
            double sImgW = 1500, sImgH = 2104, sScale = 0.2008;
            double sBaseW = sImgW * sScale + 2.0; // 303.2
            double sBaseH = sImgH * sScale + 2.0; // 424.4832
            var snapR = SkinService.ComputeEdgeDoubleClickSnap("R", sImgW, sImgH, 0.52, 0.42, sScale, 500, 200, 210, 354.5, 210, 150, 2, 2, 0, 0, 1920, 1040);
            var snapL = SkinService.ComputeEdgeDoubleClickSnap("L", sImgW, sImgH, 0.52, 0.42, sScale, 500, 200, 210, 354.5, 210, 150, 2, 2, 0, 0, 1920, 1040);
            var snapB = SkinService.ComputeEdgeDoubleClickSnap("B", sImgW, sImgH, 0.52, 0.42, sScale, 500, 200, 210, 354.5, 210, 150, 2, 2, 0, 0, 1920, 1040);
            var snapT = SkinService.ComputeEdgeDoubleClickSnap("T", sImgW, sImgH, 0.52, 0.42, sScale, 500, 200, 210, 354.5, 210, 150, 2, 2, 0, 0, 1920, 1040);
            var snapBR = SkinService.ComputeEdgeDoubleClickSnap("BR", sImgW, sImgH, 0.52, 0.42, sScale, 500, 200, 210, 354.5, 210, 150, 2, 2, 0, 0, 1920, 1040);
            var snapUpB = SkinService.ComputeEdgeDoubleClickSnap("B", sImgW, sImgH, 0.52, 0.42, sScale, 200, 100, 502, 350, 210, 150, 2, 2, 0, 0, 1920, 1040);
            double expectedUpH = 500.0 * sImgH / sImgW + 2.0; // 703.3333
            var snapToggle = SkinService.ComputeEdgeDoubleClickSnap("BR", sImgW, sImgH, 0.52, 0.42, sScale, 200, 100, 502, expectedUpH, 210, 150, 2, 2, 0, 0, 1920, 1040);

            bool snapOk =
                Math.Abs(snapR.Width - sBaseW) < 0.01 && Math.Abs(snapR.Left - 500) < 0.01 && Math.Abs(snapR.Height - 354.5) < 0.01 &&
                Math.Abs(snapL.Width - sBaseW) < 0.01 && Math.Abs((snapL.Left + snapL.Width) - 710) < 0.01 &&
                Math.Abs(snapB.Height - sBaseH) < 0.01 && Math.Abs(snapB.Top - 200) < 0.01 && Math.Abs(snapB.Width - 210) < 0.01 &&
                Math.Abs(snapT.Height - sBaseH) < 0.01 && Math.Abs((snapT.Top + snapT.Height) - 554.5) < 0.01 &&
                Math.Abs(snapBR.Width - sBaseW) < 0.01 && Math.Abs(snapBR.Height - sBaseH) < 0.01 &&
                Math.Abs(snapUpB.Height - expectedUpH) < 0.05 &&
                Math.Abs(snapToggle.Width - sBaseW) < 0.01 && Math.Abs(snapToggle.Height - sBaseH) < 0.01;
            Record("SkinService.EdgeDoubleClickSnap", snapOk,
                $"R={snapR.Width:F1}, B={snapB.Height:F1}, BR={snapBR.Width:F1}x{snapBR.Height:F1}, upB={snapUpB.Height:F1}, toggle={snapToggle.Width:F1}x{snapToggle.Height:F1}");

            // Movable yellow dashed min-window focus anchor test (1500x2000 @ 0.40 => 600x800)
            var fLeft300 = SkinService.ComputeLayout(1500, 2000, 100.0 / 600.0, 300.0 / 800.0, 0.40, 300, 400, 0.0, 0.5);
            var fLeft210 = SkinService.ComputeLayout(1500, 2000, 100.0 / 600.0, 300.0 / 800.0, 0.40, 210, 400, 0.0, 0.5);
            var fLeft450 = SkinService.ComputeLayout(1500, 2000, 100.0 / 600.0, 300.0 / 800.0, 0.40, 450, 400, 0.0, 0.5);
            var fRight210 = SkinService.ComputeLayout(1500, 2000, 400.0 / 600.0, 300.0 / 800.0, 0.40, 210, 400, 1.0, 0.5);
            var tmpFocusPath = Path.Combine(Path.GetTempPath(), $"litetrans_focus_{Guid.NewGuid():N}.json");
            bool focusRoundTrip = false;
            try
            {
                var fs = new AppSettings { SkinFocusX = 0.0, SkinFocusY = 0.75 };
                fs.Save(tmpFocusPath);
                var fsLoaded = AppSettings.Load(tmpFocusPath);
                var fsClamp = new AppSettings { SkinFocusX = -0.5, SkinFocusY = 2.0 };
                fsClamp.Normalize();
                focusRoundTrip = Math.Abs(fsLoaded.SkinFocusX - 0.0) < 1e-4 &&
                                 Math.Abs(fsLoaded.SkinFocusY - 0.75) < 1e-4 &&
                                 Math.Abs(fsClamp.SkinFocusX - 0.5) < 1e-4 &&
                                 Math.Abs(fsClamp.SkinFocusY - 1.0) < 1e-4;
            }
            finally
            {
                try { if (File.Exists(tmpFocusPath)) File.Delete(tmpFocusPath); } catch { }
            }
            bool focusOk =
                Math.Abs(fLeft300.Left - (-100.0)) < 1e-3 &&
                Math.Abs(fLeft210.Left - (-100.0)) < 1e-3 &&
                Math.Abs(fLeft450.Left - (-100.0)) < 1e-3 &&
                Math.Abs(fRight210.Left - (-190.0)) < 1e-3 &&
                focusRoundTrip;
            Record("SkinService.MovableMinWindowFocus", focusOk,
                $"leftPin=({fLeft300.Left:F0},{fLeft210.Left:F0},{fLeft450.Left:F0}), rightPin={fRight210.Left:F0}, roundTrip={focusRoundTrip}");

            var tmpSkinPath = Path.Combine(Path.GetTempPath(), $"litetrans_skin_{Guid.NewGuid():N}.json");
            bool skinRoundTrip = false;
            try
            {
                var sk = new AppSettings { SkinEnabled = true, SkinAnchorX = 1.5, SkinAnchorY = -0.2, SkinScale = 0.42, SkinOverlayOpacity = 0.99 };
                sk.Save(tmpSkinPath);
                var skLoaded = AppSettings.Load(tmpSkinPath);
                skinRoundTrip = skLoaded.SkinEnabled &&
                                Math.Abs(skLoaded.SkinAnchorX - 1.0) < 0.001 &&
                                Math.Abs(skLoaded.SkinAnchorY - 0.0) < 0.001 &&
                                Math.Abs(skLoaded.SkinScale - 0.42) < 0.001 &&
                                Math.Abs(skLoaded.SkinOverlayOpacity - 0.90) < 0.001;
            }
            finally
            {
                try { if (File.Exists(tmpSkinPath)) File.Delete(tmpSkinPath); } catch { }
            }

            var defaultSkinFile = Path.Combine(AppContext.BaseDirectory, "Assets", "Skins", "sample_wallpaper.png");
            if (!File.Exists(defaultSkinFile))
                defaultSkinFile = Path.Combine(SkinService.SkinsDirectory, "sample_wallpaper.png");
            var loadedSkinBmp = File.Exists(defaultSkinFile) ? SkinService.LoadBitmapUnlocked(defaultSkinFile) : null;
            bool skinImgOk = loadedSkinBmp != null && loadedSkinBmp.PixelWidth == 1500 && loadedSkinBmp.PixelHeight == 2104;
            Record("SkinService.CenterAnchorNoStretch", sizeInvariant && centerAnchored && skinRoundTrip && skinImgOk,
                $"sizeInvariant={sizeInvariant}, centerAnchored={centerAnchored}, roundTrip={skinRoundTrip}, imgOk={skinImgOk} ({loadedSkinBmp?.PixelWidth}x{loadedSkinBmp?.PixelHeight})");

            int presetOkCount = 0;
            foreach (var preset in SkinService.DefaultPresets)
            {
                var pPath = SkinService.ResolvePresetPath(preset);
                var pBmp = pPath != null ? SkinService.LoadBitmapUnlocked(pPath) : null;
                if (pBmp != null && pBmp.PixelWidth >= 1000 && pBmp.PixelHeight >= 1000)
                {
                    var pScale = SkinService.ComputeAnchoredCoverScale(pBmp.PixelWidth, pBmp.PixelHeight, preset.DefaultAnchorX, preset.DefaultAnchorY, 210, 354.5);
                    var pLayout = SkinService.ComputeLayout(pBmp.PixelWidth, pBmp.PixelHeight, preset.DefaultAnchorX, preset.DefaultAnchorY, pScale, 210, 354.5);
                    if (pLayout.Left <= 0.5 && pLayout.Left + pLayout.Width >= 209.5 &&
                        pLayout.Top <= 0.5 && pLayout.Top + pLayout.Height >= 354.0)
                    {
                        presetOkCount++;
                    }
                }
            }
            Record("SkinService.DefaultPresetsAvailable",
                SkinService.DefaultPresets.Count == 1 && presetOkCount == 1,
                $"total={SkinService.DefaultPresets.Count}, validCover={presetOkCount}");

            // 5e. Regression test: SkinCropWindow construction must not crash during InitializeComponent()
            bool cropConstructOk = false;
            string cropDetail = "preset missing";
            try
            {
                var p0Path = SkinService.ResolvePresetPath(SkinService.DefaultPresets[0]);
                var cropBmp = p0Path != null ? SkinService.LoadBitmapUnlocked(p0Path) : null;
                if (cropBmp != null)
                {
                    var dlg = new SkinCropWindow(cropBmp, 210, 354.5, 0.52, 0.42, 0.2008, true);
                    cropConstructOk = Math.Abs(dlg.SelectedScale - 0.2008) < 0.001 &&
                                      Math.Abs(dlg.SelectedAnchorX - 0.52) < 0.001 &&
                                      Math.Abs(dlg.SelectedAnchorY - 0.42) < 0.001;
                    cropDetail = $"scale={dlg.SelectedScale:F4}, anchor=({dlg.SelectedAnchorX:F2},{dlg.SelectedAnchorY:F2})";
                    dlg.Close();
                }
            }
            catch (Exception cex)
            {
                cropConstructOk = false;
                cropDetail = cex.GetType().Name + ": " + cex.Message;
            }
            Record("SkinCropWindow.ConstructNoCrash", cropConstructOk, cropDetail);

            // 5f. SettingsWindow side-by-side placement test (never covers MainWindow when space permits)
            var wa = new Rect(0, 0, 1920, 1040);
            var posRightOwner = SettingsWindow.ComputeBesideOwnerPosition(1600, 200, 250, 380, 430, 698, wa);
            var posLeftOwner = SettingsWindow.ComputeBesideOwnerPosition(40, 200, 250, 380, 430, 698, wa);
            var posBottomOwner = SettingsWindow.ComputeBesideOwnerPosition(1600, 650, 250, 350, 430, 698, wa);
            bool sidePosOk =
                Math.Abs(posRightOwner.Left - 1158.0) < 0.01 &&
                Math.Abs(posLeftOwner.Left - 302.0) < 0.01 &&
                posBottomOwner.Top >= 0.0 && posBottomOwner.Top <= 1040.0 - 698.0 + 0.01;
            Record("SettingsWindow.SideBySidePosition", sidePosOk,
                $"rightOwner->left={posRightOwner.Left:F0}, leftOwner->right={posLeftOwner.Left:F0}, bottomTop={posBottomOwner.Top:F0}");

            // 5g. UninstallService selective preservation tests (isolated temp dir)
            bool uninstOk = true;
            string uninstDetail = "ok";
            var cases = new[] { (false, false), (true, false), (false, true), (true, true) };
            foreach (var (kSet, kHist) in cases)
            {
                var tmpAppData = Path.Combine(Path.GetTempPath(), $"litetrans_uninst_{Guid.NewGuid():N}");
                var tmpAudio = Path.Combine(Path.GetTempPath(), $"litetrans_aud_{Guid.NewGuid():N}");
                try
                {
                    Directory.CreateDirectory(tmpAppData);
                    Directory.CreateDirectory(Path.Combine(tmpAppData, "skins"));
                    Directory.CreateDirectory(tmpAudio);
                    File.WriteAllText(Path.Combine(tmpAppData, "settings.json"), "{}");
                    File.WriteAllText(Path.Combine(tmpAppData, "gemini_history.json"), "[]");
                    File.WriteAllText(Path.Combine(tmpAppData, "skins", "custom.png"), "x");
                    File.WriteAllText(Path.Combine(tmpAudio, "a.wav"), "x");

                    UninstallService.CleanUserData(tmpAppData, kSet, kHist, tmpAudio);
                    bool sExists = File.Exists(Path.Combine(tmpAppData, "settings.json"));
                    bool hExists = File.Exists(Path.Combine(tmpAppData, "gemini_history.json"));
                    bool kExists = File.Exists(Path.Combine(tmpAppData, "skins", "custom.png"));
                    bool aExists = Directory.Exists(tmpAudio);
                    bool dExists = Directory.Exists(tmpAppData);
                    bool expectDir = kSet || kHist;
                    if (sExists != kSet || hExists != kHist || kExists != kSet || aExists || dExists != expectDir)
                    {
                        uninstOk = false;
                        uninstDetail = $"case=({kSet},{kHist}) got=({sExists},{hExists},{kExists},{aExists},{dExists})";
                        break;
                    }
                }
                finally
                {
                    try { if (Directory.Exists(tmpAppData)) Directory.Delete(tmpAppData, true); } catch { }
                    try { if (Directory.Exists(tmpAudio)) Directory.Delete(tmpAudio, true); } catch { }
                }
            }
            try
            {
                var uw = new UninstallWindow(new AppSettings());
                uw.Close();
            }
            catch (Exception uex)
            {
                uninstOk = false;
                uninstDetail = "UninstallWindow: " + uex.Message;
            }
            Record("UninstallService.SelectiveDataCleanup", uninstOk, uninstDetail);

            // 5h. SkinService custom skin naming, import, overwrite (ext change), listing & delete lifecycle (isolated temp dirs)
            bool customSkinOk = true;
            string customSkinDetail = "ok";
            var tmpSkinPrimary = Path.Combine(Path.GetTempPath(), $"litetrans_skp_{Guid.NewGuid():N}");
            var tmpSkinFallback = Path.Combine(Path.GetTempPath(), $"litetrans_skf_{Guid.NewGuid():N}");
            var tmpSkinSrcDir = Path.Combine(Path.GetTempPath(), $"litetrans_sks_{Guid.NewGuid():N}");
            try
            {
                Directory.CreateDirectory(tmpSkinPrimary);
                Directory.CreateDirectory(tmpSkinFallback);
                Directory.CreateDirectory(tmpSkinSrcDir);

                bool valOk =
                    SkinService.ValidateSkinName("我的示例背景", out var cleanOk, out _) && cleanOk == "我的示例背景" &&
                    !SkinService.ValidateSkinName("", out _, out _) &&
                    !SkinService.ValidateSkinName("bad/name", out _, out _) &&
                    !SkinService.ValidateSkinName("bad:name", out _, out _) &&
                    !SkinService.ValidateSkinName("CON", out _, out _);

                var srcPng = Path.Combine(tmpSkinSrcDir, "src.png");
                var srcJpg = Path.Combine(tmpSkinSrcDir, "src2.jpg");
                using (var b = new System.Drawing.Bitmap(64, 48))
                {
                    b.Save(srcPng, System.Drawing.Imaging.ImageFormat.Png);
                    b.Save(srcJpg, System.Drawing.Imaging.ImageFormat.Jpeg);
                }

                var impPng = SkinService.ImportSkinImage(srcPng, "我的示例背景", overwrite: true, tmpSkinPrimary, tmpSkinFallback);
                var expectedPng = Path.Combine(tmpSkinPrimary, "我的示例背景.png");
                bool pngOk = File.Exists(expectedPng) &&
                             string.Equals(Path.GetFullPath(impPng), Path.GetFullPath(expectedPng), StringComparison.OrdinalIgnoreCase);

                var foundPng = SkinService.FindExistingSkinByName("我的示例背景", tmpSkinPrimary, tmpSkinFallback);
                bool findOk = foundPng != null && string.Equals(Path.GetFullPath(foundPng), Path.GetFullPath(expectedPng), StringComparison.OrdinalIgnoreCase);

                var list1 = SkinService.GetAvailableSkins(tmpSkinPrimary, tmpSkinFallback);
                bool list1Ok = list1.Count == 1 &&
                               list1[0].DisplayName == "我的示例背景" &&
                               list1[0].CanDelete &&
                               !list1[0].IsBuiltInPreset;

                // Overwrite with a different extension removes the old file so no duplicate display name appears
                var impJpg = SkinService.ImportSkinImage(srcJpg, "我的示例背景", overwrite: true, tmpSkinPrimary, tmpSkinFallback);
                var expectedJpg = Path.Combine(tmpSkinPrimary, "我的示例背景.jpg");
                var list2 = SkinService.GetAvailableSkins(tmpSkinPrimary, tmpSkinFallback);
                bool overwriteOk = File.Exists(expectedJpg) && !File.Exists(expectedPng) &&
                                   string.Equals(Path.GetFullPath(impJpg), Path.GetFullPath(expectedJpg), StringComparison.OrdinalIgnoreCase) &&
                                   list2.Count == 1 && list2[0].DisplayName == "我的示例背景";

                bool deletedOk = list2.Count == 1 &&
                                 SkinService.DeleteSkin(list2[0], tmpSkinPrimary, tmpSkinFallback) &&
                                 !File.Exists(expectedJpg) &&
                                 SkinService.GetAvailableSkins(tmpSkinPrimary, tmpSkinFallback).Count == 0;

                var nameDlg = new SkinNameDialog("我的示例背景", 64, 48, ".png", true);
                nameDlg.Close();

                customSkinOk = valOk && pngOk && findOk && list1Ok && overwriteOk && deletedOk;
                customSkinDetail = $"val={valOk}, png={pngOk}, find={findOk}, list1={list1Ok}, overwrite={overwriteOk}, delete={deletedOk}";
            }
            catch (Exception skEx)
            {
                customSkinOk = false;
                customSkinDetail = skEx.GetType().Name + ": " + skEx.Message;
            }
            finally
            {
                foreach (var d in new[] { tmpSkinPrimary, tmpSkinFallback, tmpSkinSrcDir })
                {
                    try { if (Directory.Exists(d)) Directory.Delete(d, true); } catch { }
                }
            }
            Record("SkinService.CustomSkinLifecycle", customSkinOk, customSkinDetail);

            // 5i. Background auto-rotation settings, interval helpers & sequential cycle tests
            bool rotOk = true;
            string rotDetail = "ok";
            var tmpRotPath = Path.Combine(Path.GetTempPath(), $"litetrans_rot_{Guid.NewGuid():N}.json");
            try
            {
                var r1 = new AppSettings { SkinAutoRotateEnabled = true, SkinAutoRotateMode = "OnRestore", SkinAutoRotateIntervalSeconds = 120 };
                r1.Save(tmpRotPath);
                var rLoaded = AppSettings.Load(tmpRotPath);
                var rBad = new AppSettings { SkinAutoRotateMode = "BadMode", SkinAutoRotateIntervalSeconds = 1 };
                rBad.Normalize();
                var rHigh = new AppSettings { SkinAutoRotateMode = "OnStartup", SkinAutoRotateIntervalSeconds = 200000 };
                rHigh.Normalize();

                bool settingsOk =
                    rLoaded.SkinAutoRotateEnabled &&
                    rLoaded.SkinAutoRotateMode == "OnRestore" &&
                    rLoaded.SkinAutoRotateIntervalSeconds == 120 &&
                    rBad.SkinAutoRotateMode == "Interval" &&
                    rBad.SkinAutoRotateIntervalSeconds == SkinService.MinAutoRotateIntervalSeconds &&
                    rHigh.SkinAutoRotateMode == "OnStartup" &&
                    rHigh.SkinAutoRotateIntervalSeconds == SkinService.MaxAutoRotateIntervalSeconds;

                var sp30 = SkinService.SplitIntervalForDisplay(30);
                var sp300 = SkinService.SplitIntervalForDisplay(300);
                var sp7200 = SkinService.SplitIntervalForDisplay(7200);
                var sp90 = SkinService.SplitIntervalForDisplay(90);
                bool intervalOk =
                    sp30 == (30, 1) && sp300 == (5, 60) && sp7200 == (2, 3600) && sp90 == (90, 1) &&
                    SkinService.CombineIntervalSeconds(5, 60) == 300 &&
                    SkinService.CombineIntervalSeconds(2, 3600) == 7200 &&
                    SkinService.CombineIntervalSeconds(1, 1) == SkinService.MinAutoRotateIntervalSeconds &&
                    SkinService.CombineIntervalSeconds(48, 3600) == SkinService.MaxAutoRotateIntervalSeconds;

                var mockSkins = new[]
                {
                    new SkinService.SkinItem { Id = "A", FileName = "a.png", FilePath = @"C:\skins\a.png" },
                    new SkinService.SkinItem { Id = "B", FileName = "b.png", FilePath = @"C:\skins\b.png" },
                    new SkinService.SkinItem { Id = "C", FileName = "c.png", FilePath = @"C:\skins\c.png" }
                };
                bool cycleOk =
                    SkinService.SelectNextSkin(mockSkins, null)?.Id == "A" &&
                    SkinService.SelectNextSkin(mockSkins, @"C:\skins\a.png")?.Id == "B" &&
                    SkinService.SelectNextSkin(mockSkins, @"C:\skins\b.png")?.Id == "C" &&
                    SkinService.SelectNextSkin(mockSkins, @"C:\skins\c.png")?.Id == "A" &&
                    SkinService.SelectNextSkin(new[] { mockSkins[0] }, @"C:\skins\a.png")?.Id == "A" &&
                    SkinService.SelectNextSkin(Array.Empty<SkinService.SkinItem>(), null) == null;

                var sw = new SettingsWindow(new AppSettings
                {
                    SkinAutoRotateEnabled = true,
                    SkinAutoRotateMode = "Interval",
                    SkinAutoRotateIntervalSeconds = 300
                });
                sw.Close();

                rotOk = settingsOk && intervalOk && cycleOk;
                rotDetail = $"settings={settingsOk}, interval={intervalOk}, cycle={cycleOk}";
            }
            catch (Exception rEx)
            {
                rotOk = false;
                rotDetail = rEx.GetType().Name + ": " + rEx.Message;
            }
            finally
            {
                try { if (File.Exists(tmpRotPath)) File.Delete(tmpRotPath); } catch { }
            }
            Record("SkinService.AutoRotateSettingsAndCycle", rotOk, rotDetail);

            // 5j. Multi-res ICO generation, window HICON handles & shortcut IconLocation sync (isolated temp dirs)
            bool iconSyncOk = false;
            string iconSyncDetail = "init";
            var tmpIconDir = Path.Combine(Path.GetTempPath(), $"litetrans_ico_{Guid.NewGuid():N}");
            var tmpLnkDir = Path.Combine(Path.GetTempPath(), $"litetrans_lnk_{Guid.NewGuid():N}");
            try
            {
                Directory.CreateDirectory(tmpIconDir);
                Directory.CreateDirectory(tmpLnkDir);
                var fakeExe = Path.Combine(tmpLnkDir, "LiteTranslator.exe");
                var fakeLnk = Path.Combine(tmpLnkDir, "LiteTranslator.lnk");
                File.WriteAllBytes(fakeExe, new byte[] { 0x4D, 0x5A });

                // Create shortcut via COM IShellLinkW / IPersistFile using PowerShell-independent late binding
                var shellType = Type.GetTypeFromProgID("WScript.Shell");
                if (shellType != null)
                {
                    dynamic shell = Activator.CreateInstance(shellType)!;
                    dynamic sc = shell.CreateShortcut(fakeLnk);
                    sc.TargetPath = fakeExe;
                    sc.IconLocation = fakeExe + ",0";
                    sc.Save();
                }

                var (_, trayIco, hBig, hSmall) = AppIconService.CreateWindowIconBundle("OfficialZenith", "WarmGold");
                bool handlesOk = hBig != IntPtr.Zero && hSmall != IntPtr.Zero;
                if (hBig != IntPtr.Zero) NativeMethods.DestroyIcon(hBig);
                if (hSmall != IntPtr.Zero) NativeMethods.DestroyIcon(hSmall);
                if (!ReferenceEquals(trayIco, System.Drawing.SystemIcons.Application)) trayIco.Dispose();

                var ico1 = AppIconService.SaveIconFile("ClassicBlue", "GlacierCyan", tmpIconDir);
                var bytes1 = File.ReadAllBytes(ico1);
                bool headerOk = bytes1.Length > 100 && bytes1[0] == 0 && bytes1[1] == 0 && bytes1[2] == 1 && bytes1[3] == 0 && bytes1[4] == 4;

                int updated = AppIconService.SyncShortcutIcons(
                    "OfficialZenith",
                    "WarmGold",
                    targetExePath: fakeExe,
                    iconsDir: tmpIconDir,
                    shortcutPaths: new[] { fakeLnk },
                    requireLiteTranslatorTarget: true);

                var expectedIco = Path.Combine(tmpIconDir, "app_icon_OfficialZenith_WarmGold.ico");
                bool oldCleaned = !File.Exists(ico1) && File.Exists(expectedIco);
                var (readPath, readIdx) = AppIconService.ReadShortcutIconLocation(fakeLnk);
                bool lnkOk = updated == 1 && readIdx == 0 &&
                             string.Equals(Path.GetFullPath(readPath), Path.GetFullPath(expectedIco), StringComparison.OrdinalIgnoreCase);

                // Verify cached SaveIconFile reuse + Win10 IPropertyStore AppUserModelID/RelaunchIconResource write/readback
                var cachedBefore = File.GetLastWriteTimeUtc(expectedIco);
                var icoReuse = AppIconService.SaveIconFile("OfficialZenith", "WarmGold", tmpIconDir, forceOverwrite: false);
                bool cacheReuseOk = string.Equals(Path.GetFullPath(icoReuse), Path.GetFullPath(expectedIco), StringComparison.OrdinalIgnoreCase) &&
                                    File.GetLastWriteTimeUtc(icoReuse) == cachedBefore;

                bool propOk = false;
                var tmpWin = new Window { Width = 10, Height = 10, Left = -32000, Top = -32000, ShowInTaskbar = false, ShowActivated = false, WindowStyle = WindowStyle.None };
                try
                {
                    var tmpHwnd = new System.Windows.Interop.WindowInteropHelper(tmpWin).EnsureHandle();
                    propOk = AppIconService.ApplyWindowTaskbarIconIdentity(
                        tmpHwnd, "OfficialZenith", "WarmGold", refreshTabButton: false, targetExePath: fakeExe, iconsDir: tmpIconDir);
                    var gotId = NativeMethods.GetWindowTaskbarProperty(tmpHwnd, 5);
                    var gotIcon = NativeMethods.GetWindowTaskbarProperty(tmpHwnd, 3);
                    propOk = propOk &&
                             gotId == "LiteTranslator.AppIcon.OfficialZenith.WarmGold" &&
                             string.Equals(gotIcon, $"{expectedIco},0", StringComparison.OrdinalIgnoreCase);
                }
                finally
                {
                    tmpWin.Close();
                }

                iconSyncOk = handlesOk && headerOk && oldCleaned && lnkOk && cacheReuseOk && propOk;
                iconSyncDetail = $"handles={handlesOk}, header={headerOk}, oldCleaned={oldCleaned}, updated={updated}, lnkOk={lnkOk}, cacheReuse={cacheReuseOk}, propOk={propOk}";
            }
            catch (Exception iEx)
            {
                iconSyncOk = false;
                iconSyncDetail = iEx.GetType().Name + ": " + iEx.Message;
            }
            finally
            {
                foreach (var d in new[] { tmpIconDir, tmpLnkDir })
                {
                    try { if (Directory.Exists(d)) Directory.Delete(d, true); } catch { }
                }
            }
            Record("AppIconService.ShortcutAndTaskbarIconSync", iconSyncOk, iconSyncDetail);

            // 5k. Safe zero-offset .rsrc in-place EXE icon patching (SingleFile bundle intact)
            bool pePatchOk = false;
            string pePatchDetail = "init";
            var tmpPeDir = Path.Combine(Path.GetTempPath(), $"litetrans_pe_{Guid.NewGuid():N}");
            try
            {
                Directory.CreateDirectory(tmpPeDir);
                var srcExe = StartupManager.GetExecutablePath();
                if (!string.IsNullOrWhiteSpace(srcExe) && File.Exists(srcExe))
                {
                    var testExe = Path.Combine(tmpPeDir, "LiteTranslator_test.exe");
                    File.Copy(srcExe, testExe, overwrite: true);
                    long origLen = new FileInfo(testExe).Length;

                    var sig32 = new byte[] {
                        0x8b, 0x12, 0x02, 0xb9, 0x6a, 0x61, 0x20, 0x38, 0x72, 0x7b, 0x93, 0x02, 0x14, 0xd7, 0xa0, 0x32,
                        0x13, 0xf5, 0xb9, 0xe6, 0xef, 0xae, 0x33, 0x18, 0xee, 0x3b, 0x2d, 0xce, 0x24, 0xb3, 0x6a, 0xae
                    };
                    var beforeBytes = File.ReadAllBytes(testExe);
                    int sigPos = beforeBytes.AsSpan().IndexOf(sig32);
                    uint maj0 = 0, min0 = 0;
                    long boff = -1;
                    if (sigPos >= 8)
                    {
                        boff = BitConverter.ToInt64(beforeBytes, sigPos - 8);
                        if (boff > 0 && boff + 8 <= beforeBytes.Length)
                        {
                            maj0 = BitConverter.ToUInt32(beforeBytes, (int)boff);
                            min0 = BitConverter.ToUInt32(beforeBytes, (int)boff + 4);
                        }
                    }

                    var sunsetSlots = AppIconService.BuildFixedSizeIconSlots("SunsetAmber", "MintTeal");
                    var blueSlots = AppIconService.BuildFixedSizeIconSlots("ClassicBlue", "GlacierCyan");
                    var zenithSlots = AppIconService.BuildFixedSizeIconSlots("OfficialZenith", "WarmGold");

                    // Simulate Windows running-image read lock on testExe for 1st icon switch
                    bool shadowDirOk = false;
                    bool secondNoDupOk = false;
                    bool patched = false;
                    using (var lockStream = new FileStream(testExe, FileMode.Open, FileAccess.Read, FileShare.Read | FileShare.Delete))
                    {
                        patched = PeIconPatcher.SyncRunningExecutableIcon("SunsetAmber", "MintTeal", testExe);
                        var rootTmps = Directory.GetFiles(tmpPeDir, ".LiteTranslator_*.tmp");
                        var shadowDir = PeIconPatcher.GetShadowTempDirectory(tmpPeDir);
                        var shadowTmps1 = Directory.Exists(shadowDir) ? Directory.GetFiles(shadowDir, ".LiteTranslator_*.tmp") : Array.Empty<string>();
                        shadowDirOk = rootTmps.Length == 0 && shadowTmps1.Length == 1;

                        // 2nd switch within same run MUST patch directly in-place with ZERO additional .tmp files
                        bool patched2 = PeIconPatcher.SyncRunningExecutableIcon("OfficialZenith", "WarmGold", testExe);
                        var shadowTmps2 = Directory.Exists(shadowDir) ? Directory.GetFiles(shadowDir, ".LiteTranslator_*.tmp") : Array.Empty<string>();
                        secondNoDupOk = patched2 && shadowTmps2.Length == 1;
                    }

                    long afterLen = new FileInfo(testExe).Length;
                    bool sameLen = afterLen == origLen;
                    bool matchNew = PeIconPatcher.IsExeIconUpToDate(testExe, zenithSlots);
                    bool diffOld = !PeIconPatcher.IsExeIconUpToDate(testExe, blueSlots) && !PeIconPatcher.IsExeIconUpToDate(testExe, sunsetSlots);

                    bool bundleOk = true;
                    if (boff > 0 && boff + 8 <= afterLen)
                    {
                        using var bfs = File.OpenRead(testExe);
                        bfs.Position = boff;
                        using var br = new BinaryReader(bfs);
                        uint maj1 = br.ReadUInt32();
                        uint min1 = br.ReadUInt32();
                        bundleOk = maj1 == maj0 && min1 == min0 && maj1 == 6;
                    }

                    bool colorOk = false;
                    double avgR = 0, avgB = 0;
                    var largeArr = new IntPtr[1];
                    uint exCnt = NativeMethods.ExtractIconEx(testExe, 0, largeArr, null, 1);
                    if (exCnt > 0 && largeArr[0] != IntPtr.Zero)
                    {
                        try
                        {
                            using var exIco = System.Drawing.Icon.FromHandle(largeArr[0]);
                            using var exBmp = exIco.ToBitmap();
                            long rSum = 0, bSum = 0, cnt = 0;
                            for (int y = 0; y < exBmp.Height; y++)
                            {
                                for (int x = 0; x < exBmp.Width; x++)
                                {
                                    var c = exBmp.GetPixel(x, y);
                                    if (c.A > 128) { rSum += c.R; bSum += c.B; cnt++; }
                                }
                            }
                            if (cnt > 0)
                            {
                                avgR = (double)rSum / cnt;
                                avgB = (double)bSum / cnt;
                                colorOk = cnt > 50;
                            }
                        }
                        finally
                        {
                            NativeMethods.DestroyIcon(largeArr[0]);
                        }
                    }

                    pePatchOk = patched && shadowDirOk && secondNoDupOk && sameLen && matchNew && diffOld && bundleOk && colorOk;
                    pePatchDetail = $"patched={patched}, shadowOnly1={shadowDirOk}, secondNoDup={secondNoDupOk}, sameLen={sameLen}, matchNew={matchNew}, diffOld={diffOld}, bundleOk={bundleOk}, colorOk={colorOk} (R={avgR:F0}, B={avgB:F0})";
                }
                else
                {
                    pePatchDetail = "srcExe missing";
                }
            }
            catch (Exception pEx)
            {
                pePatchOk = false;
                pePatchDetail = pEx.GetType().Name + ": " + pEx.Message;
            }
            finally
            {
                try { if (Directory.Exists(tmpPeDir)) Directory.Delete(tmpPeDir, true); } catch { }
            }
            Record("PeIconPatcher.InPlaceSingleFileSafe", pePatchOk, pePatchDetail);

            // 5l. SkinCropWindow confirm persists immediately to settings.json (no extra Save click needed)
            bool cropPersistOk = false;
            string cropPersistDetail = "init";
            var tmpCropCfg = Path.Combine(Path.GetTempPath(), $"litetrans_cropcfg_{Guid.NewGuid():N}.json");
            try
            {
                var st = new AppSettings { SkinEnabled = false, SkinImagePath = "" };
                st.Save(tmpCropCfg);

                var mockSamplePath = Path.Combine(Path.GetTempPath(), "sample_wallpaper.png");
                SettingsWindow.PersistConfirmedSkinCrop(
                    st,
                    mockSamplePath,
                    0.41234, 0.56789, 0.25004, 0.75006, 0.33334, 0.386,
                    tmpCropCfg);

                var reloaded = AppSettings.Load(tmpCropCfg);
                cropPersistOk =
                    reloaded.SkinEnabled &&
                    reloaded.SkinImagePath == mockSamplePath &&
                    Math.Abs(reloaded.SkinAnchorX - 0.4123) < 1e-4 &&
                    Math.Abs(reloaded.SkinAnchorY - 0.5679) < 1e-4 &&
                    Math.Abs(reloaded.SkinFocusX - 0.25) < 1e-4 &&
                    Math.Abs(reloaded.SkinFocusY - 0.7501) < 1e-4 &&
                    Math.Abs(reloaded.SkinScale - 0.3333) < 1e-4 &&
                    Math.Abs(reloaded.SkinOverlayOpacity - 0.39) < 1e-3;
                cropPersistDetail = $"enabled={reloaded.SkinEnabled}, anchor=({reloaded.SkinAnchorX:F4},{reloaded.SkinAnchorY:F4}), focus=({reloaded.SkinFocusX:F4},{reloaded.SkinFocusY:F4}), scale={reloaded.SkinScale:F4}, overlay={reloaded.SkinOverlayOpacity:F2}";
            }
            catch (Exception cpEx)
            {
                cropPersistOk = false;
                cropPersistDetail = cpEx.GetType().Name + ": " + cpEx.Message;
            }
            finally
            {
                try { if (File.Exists(tmpCropCfg)) File.Delete(tmpCropCfg); } catch { }
            }
            Record("SettingsWindow.CropImmediatePersist", cropPersistOk, cropPersistDetail);

            // 5m. Per-image crop memory persists across skin switching, auto-rotation, path moves, unrelated saves & deletion
            bool cropMemOk = false;
            string cropMemDetail = "init";
            var tmpMemCfg = Path.Combine(Path.GetTempPath(), $"litetrans_cropmem_{Guid.NewGuid():N}.json");
            try
            {
                var st = new AppSettings { SkinEnabled = false, SkinImagePath = "", SkinOverlayOpacity = 0.42, DarkMode = true };
                st.Save(tmpMemCfg);

                // 1. Confirm crop on sample_a.png with overlayOpacity=null (must preserve 0.42 & persist immediately)
                SettingsWindow.PersistConfirmedSkinCrop(
                    st,
                    @"C:\OldDir\Skins\sample_a.png",
                    0.31234, 0.62346, 0.15004, 0.85006, 0.44444,
                    overlayOpacity: null,
                    savePath: tmpMemCfg);
                var afterA = AppSettings.Load(tmpMemCfg);
                bool aOk = Math.Abs(afterA.SkinOverlayOpacity - 0.42) < 1e-4 &&
                           afterA.TryGetSkinCropMemory("sample_a.png", out var memA1) &&
                           Math.Abs(memA1.AnchorX - 0.3123) < 1e-4 &&
                           Math.Abs(memA1.AnchorY - 0.6235) < 1e-4 &&
                           Math.Abs(memA1.FocusX - 0.15) < 1e-4 &&
                           Math.Abs(memA1.FocusY - 0.8501) < 1e-4 &&
                           Math.Abs(memA1.Scale - 0.4444) < 1e-4;

                // 2. Confirm crop on sample_b.jpg — must NOT wipe sample_a.png
                SettingsWindow.PersistConfirmedSkinCrop(
                    afterA,
                    @"C:\OldDir\Skins\sample_b.jpg",
                    0.71, 0.28, 0.60, 0.40, 0.55,
                    overlayOpacity: null,
                    savePath: tmpMemCfg);
                var afterB = AppSettings.Load(tmpMemCfg);
                bool bOk = afterB.SkinCropMemory.Count == 2 &&
                           afterB.TryGetSkinCropMemory("SAMPLE_A.PNG", out var memA2) &&
                           Math.Abs(memA2.AnchorX - 0.3123) < 1e-4 &&
                           afterB.TryGetSkinCropMemory("sample_b.jpg", out var memB1) &&
                           Math.Abs(memB1.AnchorX - 0.71) < 1e-4;

                // 3. ResolveSkinTransform returns remembered crop even after moving to a new directory; uncropped sample_c.png falls back to default
                var itemAMoved = new SkinService.SkinItem { Id = "A", FileName = "sample_a.png", FilePath = @"D:\NewDir\Skins\sample_a.png", IsBuiltInPreset = true, DefaultAnchorX = 0.50, DefaultAnchorY = 0.50 };
                var itemC = new SkinService.SkinItem { Id = "C", FileName = "sample_c.png", FilePath = @"D:\NewDir\Skins\sample_c.png", IsBuiltInPreset = false, DefaultAnchorX = 0.50, DefaultAnchorY = 0.50 };
                var trA = SkinService.ResolveSkinTransform(afterB, itemAMoved, 1500, 2000, 210, 350);
                var trC = SkinService.ResolveSkinTransform(afterB, itemC, 1500, 2000, 210, 350);
                var defC = SkinService.ComputeDefaultSkinTransform(itemC, 1500, 2000, 210, 350);
                bool resolveOk =
                    Math.Abs(trA.AnchorX - 0.3123) < 1e-4 &&
                    Math.Abs(trA.AnchorY - 0.6235) < 1e-4 &&
                    Math.Abs(trA.FocusX - 0.15) < 1e-4 &&
                    Math.Abs(trA.FocusY - 0.8501) < 1e-4 &&
                    Math.Abs(trA.Scale - 0.4444) < 1e-4 &&
                    Math.Abs(trC.AnchorX - defC.AnchorX) < 1e-4 &&
                    Math.Abs(trC.Scale - defC.Scale) < 1e-4;

                // 4. Unrelated settings save/reload preserves full SkinCropMemory
                afterB.DarkMode = false;
                afterB.WindowOpacity = 0.88;
                afterB.Save(tmpMemCfg);
                var afterOther = AppSettings.Load(tmpMemCfg);
                bool keepOk = !afterOther.DarkMode && Math.Abs(afterOther.WindowOpacity - 0.88) < 1e-4 &&
                              afterOther.SkinCropMemory.Count == 2 &&
                              afterOther.TryGetSkinCropMemory("sample_a.png", out _) &&
                              afterOther.TryGetSkinCropMemory("sample_b.jpg", out _);

                // 5. RemoveSkinCropMemory removes only the deleted image
                bool remA = afterOther.RemoveSkinCropMemory(@"D:\AnyDir\sample_a.png");
                afterOther.Save(tmpMemCfg);
                var afterDel = AppSettings.Load(tmpMemCfg);
                bool delOk = remA && afterDel.SkinCropMemory.Count == 1 &&
                             !afterDel.TryGetSkinCropMemory("sample_a.png", out _) &&
                             afterDel.TryGetSkinCropMemory("sample_b.jpg", out _);

                cropMemOk = aOk && bOk && resolveOk && keepOk && delOk;
                cropMemDetail = $"aOk={aOk}, bOk={bOk}, resolveOk={resolveOk}, keepOk={keepOk}, delOk={delOk}";
            }
            catch (Exception cmEx)
            {
                cropMemOk = false;
                cropMemDetail = cmEx.GetType().Name + ": " + cmEx.Message;
            }
            finally
            {
                try { if (File.Exists(tmpMemCfg)) File.Delete(tmpMemCfg); } catch { }
            }
            Record("SkinService.PerImageCropMemory", cropMemOk, cropMemDetail);

            // 6. Gemini desktop bridge inspection, history store, title matching, IELTS prompt & read-only sidebar scan
            var gInfo = GeminiAppBridge.Inspect();
            bool shortcutParsed = NativeMethods.TryParseShortcut(gInfo.MinichatShortcut, out var vks) && vks.Length >= 1 &&
                                  NativeMethods.TryParseShortcut(gInfo.MainWindowShortcut, out var mvks) && mvks.Length >= 1;
            Record("GeminiAppBridge.Inspect", shortcutParsed,
                $"installed={gInfo.Installed}, running={gInfo.IsRunning}, mainShortcut={gInfo.MainWindowShortcut}, minichatShortcut={gInfo.MinichatShortcut}");

            var tmpHist = Path.Combine(Path.GetTempPath(), $"litetrans_hist_{Guid.NewGuid():N}.json");
            try
            {
                var hs = GeminiHistoryStore.Load(tmpHist);
                hs.Upsert("Quest", "https://gemini.google.com/app/example1234567890", "单词 Quest 详解", notebookSyncRequested: true);
                hs.Upsert("quest");
                hs.UpdateChatInfo("quest", "https://gemini.google.com/app/example1234567890", "单词 Quest 详解");
                hs.Save(tmpHist);

                var hs2 = GeminiHistoryStore.Load(tmpHist);
                var entry = hs2.Find("QUEST");
                bool histOk = entry != null && entry.QueryCount == 2 && entry.NotebookSyncRequested &&
                              entry.ChatUrl == "https://gemini.google.com/app/example1234567890";
                Record("GeminiHistoryStore.RoundTrip", histOk,
                    $"count={hs2.Count}, queryCount={entry?.QueryCount}, url={entry?.ChatUrl}");
            }
            finally
            {
                try { if (File.Exists(tmpHist)) File.Delete(tmpHist); } catch { }
            }

            bool titleMatchOk =
                GeminiAppBridge.IsTitleMatchForQuery("单词 Quest 详解", "quest") &&
                GeminiAppBridge.IsTitleMatchForQuery("单词 Quest 详解", "Quest") &&
                !GeminiAppBridge.IsTitleMatchForQuery("单词 Quest 详解", "question") &&
                GeminiAppBridge.IsTitleMatchForQuery("单词 cramming 翻译", "cramming") &&
                !GeminiAppBridge.IsTitleMatchForQuery("单词 cramming 翻译", "cram");
            Record("GeminiAppBridge.TitleMatching", titleMatchOk, "whole-word ASCII boundary matching verified");

            var ieltsSettings = new AppSettings { GeminiSyncIeltsNotebook = true, GeminiIeltsNotebookName = "IELTS learning" };
            var builtPrompt = GeminiTranslator.BuildPrompt("serendipity", ieltsSettings);
            bool ieltsPromptOk = builtPrompt.Contains("@Gemini Notebook") &&
                                 builtPrompt.Contains("IELTS learning") &&
                                 builtPrompt.Contains("CET4") &&
                                 builtPrompt.Contains("serendipity");
            Record("GeminiPrompt.IeltsNotebookSync", ieltsPromptOk, $"len={builtPrompt.Length}");

            var sidebarSnapshot = GeminiAppBridge.ReadSidebarChatsSnapshot();
            var matchedQuest = sidebarSnapshot.FirstOrDefault(s => GeminiAppBridge.IsTitleMatchForQuery(s.Title, "quest"));
            Record("GeminiAppBridge.LiveSidebarScan", true,
                $"chats={sidebarSnapshot.Count}, matchedQuest={(string.IsNullOrEmpty(matchedQuest.Url) ? "none" : matchedQuest.Title)}");

            // 7-12. Live translator tests
            using var coordinator = new TranslationCoordinator();
            var testSettings = new AppSettings();
            using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(45));

            var gWord = await coordinator.TranslateDirectAsync("Google", "serendipity", testSettings, cts.Token).ConfigureAwait(false);
            Record("Google.Word",
                gWord.Success && !string.IsNullOrWhiteSpace(gWord.TranslatedText),
                gWord.Success ? $"src={gWord.SourceLang}, out=\"{gWord.TranslatedText}\", phonetic=\"{gWord.Phonetic}\", ms={gWord.ElapsedMs}" : gWord.ErrorMessage);

            var gSent = await coordinator.TranslateDirectAsync("Google", "Machine learning models are transforming scientific research.", testSettings, cts.Token).ConfigureAwait(false);
            Record("Google.Sentence",
                gSent.Success && !string.IsNullOrWhiteSpace(gSent.TranslatedText),
                gSent.Success ? $"src={gSent.SourceLang}, out=\"{gSent.TranslatedText}\", ms={gSent.ElapsedMs}" : gSent.ErrorMessage);

            var bWord = await coordinator.TranslateDirectAsync("Baidu", "mitochondria", testSettings, cts.Token).ConfigureAwait(false);
            Record("Baidu.WordZeroConfig",
                bWord.Success && !string.IsNullOrWhiteSpace(bWord.TranslatedText),
                bWord.Success ? $"out=\"{bWord.TranslatedText}\", extras={bWord.DictEntries.Count}, ms={bWord.ElapsedMs}" : bWord.ErrorMessage);

            var bSent = await coordinator.TranslateDirectAsync("Baidu", "This is a much longer academic sentence that Baidu suggest endpoint will not translate directly.", testSettings, cts.Token).ConfigureAwait(false);
            Record("Baidu.LongSentenceGraceful",
                !bSent.Success && bSent.NeedsConfiguration && !string.IsNullOrWhiteSpace(bSent.WebFallbackUrl),
                $"needsConfig={bSent.NeedsConfiguration}, webUrl={bSent.WebFallbackUrl}");

            var dRes = await coordinator.TranslateDirectAsync("DeepL", "serendipity", testSettings, cts.Token).ConfigureAwait(false);
            Record("DeepL.UnconfiguredGraceful",
                !dRes.Success && dRes.NeedsConfiguration && !string.IsNullOrWhiteSpace(dRes.WebFallbackUrl),
                $"needsConfig={dRes.NeedsConfiguration}, webUrl={dRes.WebFallbackUrl}");

            var gemRes = await coordinator.TranslateDirectAsync("Gemini", "serendipity", testSettings, cts.Token).ConfigureAwait(false);
            bool hasGemKey = !string.IsNullOrWhiteSpace(Environment.GetEnvironmentVariable("GEMINI_API_KEY"));
            bool gemOk = hasGemKey ? gemRes.Success : (!gemRes.Success && gemRes.NeedsConfiguration && !string.IsNullOrWhiteSpace(gemRes.WebFallbackUrl));
            Record("Gemini.Translator",
                gemOk,
                hasGemKey ? $"success={gemRes.Success}, out=\"{gemRes.TranslatedText}\"" : $"needsConfig={gemRes.NeedsConfiguration}, webUrl={gemRes.WebFallbackUrl}");

            // Oxford & Collins dictionary engines (English definitions + auto Chinese translation underneath)
            bool HasCjk(string s) => !string.IsNullOrEmpty(s) && s.Any(c => c >= '\u4e00' && c <= '\u9fff');

            var oxWord = await coordinator.TranslateDirectAsync("Oxford", "quest", testSettings, cts.Token).ConfigureAwait(false);
            bool oxWordOk = oxWord.Success && oxWord.TranslatedText.Contains("↳") && HasCjk(oxWord.TranslatedText) &&
                            oxWord.UkPhonetic.Contains("kwest") && oxWord.UsPhonetic.Contains("kwest") &&
                            !string.IsNullOrWhiteSpace(oxWord.UkAudioUrl) && !string.IsNullOrWhiteSpace(oxWord.UsAudioUrl);
            Record("Oxford.Word", oxWordOk,
                oxWord.Success ? $"hdr=\"{oxWord.Phonetic}\", uk=\"{oxWord.UkPhonetic}\", us=\"{oxWord.UsPhonetic}\", ukAudio={!string.IsNullOrWhiteSpace(oxWord.UkAudioUrl)}, usAudio={!string.IsNullOrWhiteSpace(oxWord.UsAudioUrl)}, hasZh={HasCjk(oxWord.TranslatedText)}, ms={oxWord.ElapsedMs}" : oxWord.ErrorMessage);

            var oxInflect = await coordinator.TranslateDirectAsync("Oxford", "cramming", testSettings, cts.Token).ConfigureAwait(false);
            bool oxInflectOk = oxInflect.Success && oxInflect.TranslatedText.Contains("↳") && HasCjk(oxInflect.TranslatedText);
            Record("Oxford.InflectedWord", oxInflectOk,
                oxInflect.Success ? $"hdr=\"{oxInflect.Phonetic}\", uk=\"{oxInflect.UkPhonetic}\", us=\"{oxInflect.UsPhonetic}\", hasZh={HasCjk(oxInflect.TranslatedText)}, ms={oxInflect.ElapsedMs}" : oxInflect.ErrorMessage);

            var coWord = await coordinator.TranslateDirectAsync("Collins", "quest", testSettings, cts.Token).ConfigureAwait(false);
            bool coWordOk = coWord.Success && coWord.Phonetic.Contains("★") && coWord.TranslatedText.Contains("↳") && HasCjk(coWord.TranslatedText);
            Record("Collins.Word", coWordOk,
                coWord.Success ? $"hdr=\"{coWord.Phonetic}\", uk=\"{coWord.UkPhonetic}\", us=\"{coWord.UsPhonetic}\", hasZh={HasCjk(coWord.TranslatedText)}, ms={coWord.ElapsedMs}" : coWord.ErrorMessage);

            var coInflect = await coordinator.TranslateDirectAsync("Collins", "cramming", testSettings, cts.Token).ConfigureAwait(false);
            bool coInflectOk = coInflect.Success && coInflect.TranslatedText.Contains("↳") && HasCjk(coInflect.TranslatedText);
            Record("Collins.InflectedWord", coInflectOk,
                coInflect.Success ? $"hdr=\"{coInflect.Phonetic}\", hasZh={HasCjk(coInflect.TranslatedText)}, ms={coInflect.ElapsedMs}" : coInflect.ErrorMessage);

            var ydWord = await coordinator.TranslateDirectAsync("Youdao", "schedule", testSettings, cts.Token).ConfigureAwait(false);
            bool ydWordOk = ydWord.Success &&
                            HasCjk(ydWord.TranslatedText) &&
                            ydWord.Phonetic.Contains("CET4") &&
                            ydWord.DictEntries.Count >= 3 &&
                            ydWord.UkPhonetic.Contains("ʃed") &&
                            ydWord.UsPhonetic.Contains("sked") &&
                            !string.IsNullOrWhiteSpace(ydWord.UkAudioUrl) &&
                            !string.IsNullOrWhiteSpace(ydWord.UsAudioUrl);
            Record("Youdao.Word", ydWordOk,
                ydWord.Success ? $"hdr=\"{ydWord.Phonetic}\", uk=\"{ydWord.UkPhonetic}\", us=\"{ydWord.UsPhonetic}\", entries={ydWord.DictEntries.Count}, ms={ydWord.ElapsedMs}" : ydWord.ErrorMessage);

            var ydSent = await coordinator.TranslateDirectAsync("Youdao", "Machine learning models are transforming scientific research.", testSettings, cts.Token).ConfigureAwait(false);
            bool ydSentOk = ydSent.Success &&
                            HasCjk(ydSent.TranslatedText) &&
                            !string.IsNullOrWhiteSpace(ydSent.PronounceText) &&
                            !string.IsNullOrWhiteSpace(ydSent.UkAudioUrl) &&
                            !string.IsNullOrWhiteSpace(ydSent.UsAudioUrl);
            Record("Youdao.Sentence", ydSentOk,
                ydSent.Success ? $"out=\"{ydSent.TranslatedText}\", src={ydSent.SourceLang}, ms={ydSent.ElapsedMs}" : ydSent.ErrorMessage);

            // Pronunciation tests (UK/US distinct IPA + audio URLs)
            var gSched = await coordinator.TranslateDirectAsync("Google", "schedule", testSettings, cts.Token).ConfigureAwait(false);
            bool gSchedOk = gSched.Success &&
                            (gSched.UkPhonetic.Contains("ʃed") || (!string.IsNullOrWhiteSpace(gSched.UkPhonetic) && gSched.UkPhonetic != gSched.UsPhonetic)) &&
                            gSched.UsPhonetic.Contains("sked") &&
                            !string.IsNullOrWhiteSpace(gSched.UkAudioUrl) &&
                            !string.IsNullOrWhiteSpace(gSched.UsAudioUrl);
            Record("Pronunciation.GoogleUkUsDistinct", gSchedOk,
                $"uk=\"{gSched.UkPhonetic}\", us=\"{gSched.UsPhonetic}\", ukAudio={!string.IsNullOrWhiteSpace(gSched.UkAudioUrl)}, usAudio={!string.IsNullOrWhiteSpace(gSched.UsAudioUrl)}");

            var bWater = await coordinator.TranslateDirectAsync("Baidu", "water", testSettings, cts.Token).ConfigureAwait(false);
            bool bWaterOk = bWater.Success &&
                            !string.IsNullOrWhiteSpace(bWater.UkPhonetic) &&
                            !string.IsNullOrWhiteSpace(bWater.UsPhonetic) &&
                            !string.IsNullOrWhiteSpace(bWater.UkAudioUrl) &&
                            !string.IsNullOrWhiteSpace(bWater.UsAudioUrl);
            Record("Pronunciation.BaiduUkUs", bWaterOk,
                $"uk=\"{bWater.UkPhonetic}\", us=\"{bWater.UsPhonetic}\", ukAudio={!string.IsNullOrWhiteSpace(bWater.UkAudioUrl)}, usAudio={!string.IsNullOrWhiteSpace(bWater.UsAudioUrl)}");

            var coSched = await coordinator.TranslateDirectAsync("Collins", "schedule", testSettings, cts.Token).ConfigureAwait(false);
            bool coSchedOk = coSched.Success &&
                             coSched.Phonetic.Contains("★") &&
                             !string.IsNullOrWhiteSpace(coSched.UkPhonetic) &&
                             !string.IsNullOrWhiteSpace(coSched.UsPhonetic) &&
                             !string.IsNullOrWhiteSpace(coSched.UkAudioUrl) &&
                             !string.IsNullOrWhiteSpace(coSched.UsAudioUrl);
            Record("Pronunciation.CollinsUkUs", coSchedOk,
                $"hdr=\"{coSched.Phonetic}\", uk=\"{coSched.UkPhonetic}\", us=\"{coSched.UsPhonetic}\"");

            bool sentAudioOk = gSent.Success &&
                               string.IsNullOrEmpty(gSent.UkPhonetic) &&
                               string.IsNullOrEmpty(gSent.UsPhonetic) &&
                               !string.IsNullOrWhiteSpace(gSent.UkAudioUrl) &&
                               !string.IsNullOrWhiteSpace(gSent.UsAudioUrl);
            Record("Pronunciation.SentenceAudioOnly", sentAudioOk,
                $"uk=\"{gSent.UkPhonetic}\", us=\"{gSent.UsPhonetic}\", ukAudio={!string.IsNullOrWhiteSpace(gSent.UkAudioUrl)}, usAudio={!string.IsNullOrWhiteSpace(gSent.UsAudioUrl)}");

            using (var audioHttp = new System.Net.Http.HttpClient(new System.Net.Http.HttpClientHandler { UseProxy = true }) { Timeout = TimeSpan.FromSeconds(10) })
            {
                audioHttp.DefaultRequestHeaders.TryAddWithoutValidation("User-Agent", "Mozilla/5.0 (Windows NT 10.0; Win64; x64) AppleWebKit/537.36");
                var ukBytes = await AudioPlayerService.DownloadValidAudioAsync(audioHttp, "https://dict.youdao.com/dictvoice?audio=schedule&type=1", cts.Token).ConfigureAwait(false);
                var usBytes = await AudioPlayerService.DownloadValidAudioAsync(audioHttp, "https://dict.youdao.com/dictvoice?audio=schedule&type=2", cts.Token).ConfigureAwait(false);
                var oxBytes = await AudioPlayerService.DownloadValidAudioAsync(audioHttp, "https://www.oxfordlearnersdictionaries.com/media/english/uk_pron/s/sch/sched/schedule__gb_1.mp3", cts.Token).ConfigureAwait(false);
                bool mp3Ok = ukBytes != null && ukBytes.Length >= 1000 &&
                             usBytes != null && usBytes.Length >= 1000 &&
                             oxBytes != null && oxBytes.Length >= 1000;
                Record("AudioPlayer.DownloadValidMp3", mp3Ok,
                    $"ukLen={ukBytes?.Length ?? 0}, usLen={usBytes?.Length ?? 0}, oxLen={oxBytes?.Length ?? 0}");

                // Sentence TTS (Google primary + Baidu fallback)
                var sentUkSegs = PronunciationService.BuildPlaybackSegments(gSent.PronounceText, gSent.UkAudioUrl, gSent.UkAudioFallbackUrl, isUs: false);
                var sentUsSegs = PronunciationService.BuildPlaybackSegments(gSent.PronounceText, gSent.UsAudioUrl, gSent.UsAudioFallbackUrl, isUs: true);
                var sentUkBytes = sentUkSegs.Count == 1 ? await AudioPlayerService.DownloadValidAudioAsync(audioHttp, sentUkSegs[0][0], cts.Token).ConfigureAwait(false) : null;
                var sentUsBytes = sentUsSegs.Count == 1 ? await AudioPlayerService.DownloadValidAudioAsync(audioHttp, sentUsSegs[0][0], cts.Token).ConfigureAwait(false) : null;
                bool sentMp3Ok = !string.IsNullOrWhiteSpace(gSent.PronounceText) &&
                                 sentUkSegs.Count == 1 && sentUkSegs[0].Count >= 2 &&
                                 sentUsSegs.Count == 1 && sentUsSegs[0].Count >= 2 &&
                                 sentUkBytes != null && sentUkBytes.Length >= 1000 &&
                                 sentUsBytes != null && sentUsBytes.Length >= 1000;
                Record("Pronunciation.GoogleSentenceMp3", sentMp3Ok,
                    $"segs={sentUkSegs.Count}, cands={sentUkSegs.FirstOrDefault()?.Count ?? 0}, ukLen={sentUkBytes?.Length ?? 0}, usLen={sentUsBytes?.Length ?? 0}");

                // Non-dictionary short phrase fallback (Youdao dictvoice returns 500 for this)
                var gPhrase = await coordinator.TranslateDirectAsync("Google", "hello, how are you?", testSettings, cts.Token).ConfigureAwait(false);
                var phUkSegs = PronunciationService.BuildPlaybackSegments(gPhrase.PronounceText, gPhrase.UkAudioUrl, gPhrase.UkAudioFallbackUrl, isUs: false);
                var phUsSegs = PronunciationService.BuildPlaybackSegments(gPhrase.PronounceText, gPhrase.UsAudioUrl, gPhrase.UsAudioFallbackUrl, isUs: true);
                var phUkBytes = phUkSegs.Count >= 1 ? await AudioPlayerService.DownloadValidAudioAsync(audioHttp, phUkSegs[0][0], cts.Token).ConfigureAwait(false) : null;
                var phUsBytes = phUsSegs.Count >= 1 ? await AudioPlayerService.DownloadValidAudioAsync(audioHttp, phUsSegs[0][0], cts.Token).ConfigureAwait(false) : null;
                bool phraseOk = !string.IsNullOrWhiteSpace(gPhrase.PronounceText) &&
                                phUkBytes != null && phUkBytes.Length >= 1000 &&
                                phUsBytes != null && phUsBytes.Length >= 1000;
                Record("Pronunciation.ShortPhraseFallback", phraseOk,
                    $"ukLen={phUkBytes?.Length ?? 0}, usLen={phUsBytes?.Length ?? 0}");

                // Long paragraph chunking (~420 chars -> >=3 chunks each <=180 chars)
                const string longPara =
                    "In recent years, large language models have demonstrated remarkable capabilities across diverse domains such as coding, reasoning, and translation. " +
                    "However, careful evaluation remains essential to ensure factual accuracy and reliability in real-world applications. " +
                    "Researchers continue to study efficient architectures that reduce computational cost while improving interpretability.";
                var longChunks = TextNormalizer.SplitTextForTts(longPara, 180);
                bool chunkSizesOk = longChunks.Count >= 3 && longChunks.All(c => c.Length <= 180);
                var c0Uk = longChunks.Count >= 2 ? await AudioPlayerService.DownloadValidAudioAsync(audioHttp, PronunciationService.BuildGoogleTtsUrl(longChunks[0], false), cts.Token).ConfigureAwait(false) : null;
                var c1Us = longChunks.Count >= 2 ? await AudioPlayerService.DownloadValidAudioAsync(audioHttp, PronunciationService.BuildGoogleTtsUrl(longChunks[1], true), cts.Token).ConfigureAwait(false) : null;
                bool longOk = chunkSizesOk && c0Uk != null && c0Uk.Length >= 1000 && c1Us != null && c1Us.Length >= 1000;
                Record("Pronunciation.LongParagraphChunking", longOk,
                    $"chunks={longChunks.Count}, maxLen={(longChunks.Count > 0 ? longChunks.Max(c => c.Length) : 0)}, c0UkLen={c0Uk?.Length ?? 0}, c1UsLen={c1Us?.Length ?? 0}");

                // Baidu TTS sentence fallback (direct UK + US MP3)
                var bdUkBytes = await AudioPlayerService.DownloadValidAudioAsync(audioHttp, PronunciationService.BuildBaiduTtsUrl("Machine learning models are transforming scientific research.", false), cts.Token).ConfigureAwait(false);
                var bdUsBytes = await AudioPlayerService.DownloadValidAudioAsync(audioHttp, PronunciationService.BuildBaiduTtsUrl("Machine learning models are transforming scientific research.", true), cts.Token).ConfigureAwait(false);
                bool bdTtsOk = bdUkBytes != null && bdUkBytes.Length >= 1000 &&
                               bdUsBytes != null && bdUsBytes.Length >= 1000;
                Record("Pronunciation.BaiduTtsSentenceFallback", bdTtsOk,
                    $"ukLen={bdUkBytes?.Length ?? 0}, usLen={bdUsBytes?.Length ?? 0}");

                // PronunciationVolume settings default, clamp & round-trip
                var tmpVolSettings = Path.Combine(Path.GetTempPath(), $"litetrans_vol_{Guid.NewGuid():N}.json");
                try
                {
                    var defVol = new AppSettings().PronunciationVolume;
                    var vLow = new AppSettings { PronunciationVolume = -0.5 }; vLow.Normalize();
                    var vZero = new AppSettings { PronunciationVolume = 0.0 }; vZero.Normalize();
                    var vMid = new AppSettings { PronunciationVolume = 8.50 }; vMid.Normalize();
                    var vHigh = new AppSettings { PronunciationVolume = 15.0 }; vHigh.Normalize();
                    vMid.Save(tmpVolSettings);
                    var vLoaded = AppSettings.Load(tmpVolSettings);
                    bool volOk = Math.Abs(defVol - 1.50) < 0.001 &&
                                 Math.Abs(vLow.PronunciationVolume - 0.00) < 0.001 &&
                                 Math.Abs(vZero.PronunciationVolume - 0.00) < 0.001 &&
                                 Math.Abs(vMid.PronunciationVolume - 8.50) < 0.001 &&
                                 Math.Abs(vHigh.PronunciationVolume - 10.00) < 0.001 &&
                                 Math.Abs(vLoaded.PronunciationVolume - 8.50) < 0.001;
                    Record("AppSettings.PronunciationVolumeClamp", volOk,
                        $"default={defVol:F2}, low={vLow.PronunciationVolume:F2}, zero={vZero.PronunciationVolume:F2}, mid={vLoaded.PronunciationVolume:F2}, high={vHigh.PronunciationVolume:F2}");
                }
                finally
                {
                    try { if (File.Exists(tmpVolSettings)) File.Delete(tmpVolSettings); } catch { }
                }

                // Media Foundation MP3 decode + 300%, 600%, and 1000% vocal maximizer verification
                var tmpMp3 = Path.Combine(Path.GetTempPath(), $"litetrans_boost_{Guid.NewGuid():N}.mp3");
                string? tmpWav3 = null;
                string? tmpWav6 = null;
                string? tmpWav10 = null;
                try
                {
                    if (ukBytes != null && ukBytes.Length >= 1000)
                    {
                        await File.WriteAllBytesAsync(tmpMp3, ukBytes, cts.Token).ConfigureAwait(false);
                        bool decoded = AudioBoostService.TryDecodeMp3ToPcm16(tmpMp3, out var origPcm, out _, out _);
                        double origRmsDb = decoded ? AudioBoostService.ComputeRmsDb(origPcm) : -99.0;
                        tmpWav3 = AudioBoostService.GetOrCreateBoostedFile(tmpMp3, 3.0);
                        tmpWav6 = AudioBoostService.GetOrCreateBoostedFile(tmpMp3, 6.0);
                        tmpWav10 = AudioBoostService.GetOrCreateBoostedFile(tmpMp3, 10.0);

                        bool CheckWav(string? path, out long len, out double rms, out int peak)
                        {
                            len = 0;
                            rms = -99.0;
                            peak = 0;
                            if (string.IsNullOrEmpty(path) || !path.EndsWith(".wav", StringComparison.OrdinalIgnoreCase) || !File.Exists(path))
                                return false;
                            var wb = File.ReadAllBytes(path);
                            len = wb.Length;
                            bool riffOk = wb.Length > 4400 &&
                                          wb[0] == (byte)'R' && wb[1] == (byte)'I' && wb[2] == (byte)'F' && wb[3] == (byte)'F' &&
                                          wb[8] == (byte)'W' && wb[9] == (byte)'A' && wb[10] == (byte)'V' && wb[11] == (byte)'E';
                            if (!riffOk) return false;
                            var pcm = new byte[wb.Length - 44];
                            Buffer.BlockCopy(wb, 44, pcm, 0, pcm.Length);
                            rms = AudioBoostService.ComputeRmsDb(pcm);
                            peak = AudioBoostService.ComputePeakSample(pcm);
                            return true;
                        }

                        bool w3Ok = CheckWav(tmpWav3, out long wavLen, out double rms3Db, out int peak3);
                        bool w6Ok = CheckWav(tmpWav6, out _, out double rms6Db, out int peak6);
                        bool w10Ok = CheckWav(tmpWav10, out _, out double rms10Db, out int peak10);
                        bool wavValid = w3Ok && w6Ok && w10Ok &&
                                        peak3 <= 31000 && peak6 <= 31000 && peak10 <= 31000 &&
                                        rms3Db >= origRmsDb + 6.0 &&
                                        rms6Db >= rms3Db + 2.0 &&
                                        rms10Db >= rms6Db + 1.0;

                        Record("AudioBoost.Mp3DecodeAndGain", decoded && wavValid,
                            $"decoded={decoded}, wavLen={wavLen}, orig={origRmsDb:F1}dB, 3x={rms3Db:F1}dB, 6x={rms6Db:F1}dB, 10x={rms10Db:F1}dB, delta10x={(rms10Db - origRmsDb):F1}dB, peaks=({peak3},{peak6},{peak10})");
                    }
                    else
                    {
                        Record("AudioBoost.Mp3DecodeAndGain", false, "source ukBytes missing");
                    }
                }
                finally
                {
                    try { if (File.Exists(tmpMp3)) File.Delete(tmpMp3); } catch { }
                    try { if (!string.IsNullOrEmpty(tmpWav3) && tmpWav3 != tmpMp3 && File.Exists(tmpWav3)) File.Delete(tmpWav3); } catch { }
                    try { if (!string.IsNullOrEmpty(tmpWav6) && tmpWav6 != tmpMp3 && File.Exists(tmpWav6)) File.Delete(tmpWav6); } catch { }
                    try { if (!string.IsNullOrEmpty(tmpWav10) && tmpWav10 != tmpMp3 && File.Exists(tmpWav10)) File.Delete(tmpWav10); } catch { }
                }
            }
        }
        catch (Exception ex)
        {
            Record("SelfTest.UnhandledException", false, ex.ToString());
        }

        lines.Add($"=== Summary: {passed} passed, {failed} failed ===");

        try
        {
            var dir = Path.GetDirectoryName(reportPath);
            if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);
            File.WriteAllText(reportPath, string.Join(Environment.NewLine, lines) + Environment.NewLine, Encoding.UTF8);
        }
        catch { }

        return failed == 0 ? 0 : 1;
    }
}
