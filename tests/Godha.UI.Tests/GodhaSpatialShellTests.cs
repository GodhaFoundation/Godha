// SPDX-License-Identifier: MIT
// Copyright 2026 Godha / Innvt contributors.

using System.Diagnostics;
using Avalonia.Media;
using Avalonia.Styling;
using Avalonia.Threading;
using Godha.Core.Domain;
using Godha.Desktop;
using Godha.UI;
using Godha.UI.ViewModels;
using Godha.UI.Views;
using Innvt.Framework.Abstractions.Lifecycle;
using Innvt.Framework.Core.Lifecycle;
using SkiaSharp;

namespace Godha.UI.Tests;

public sealed class GodhaSpatialShellTests
{
    private static string ResolveArtifactsParityDir()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null)
        {
            if (File.Exists(Path.Combine(dir.FullName, "Godha.slnx")))
            {
                var workspaceRoot = Path.GetFullPath(Path.Combine(dir.FullName, "..", ".."));
                var outDir = Path.Combine(workspaceRoot, "artifacts", "visual-parity-phase2");
                Directory.CreateDirectory(outDir);
                return outDir;
            }
            dir = dir.Parent;
        }
        throw new DirectoryNotFoundException("Could not locate Godha.slnx workspace root.");
    }

    private static void AssertNonBlankVisual(SKBitmap bmp, string label)
    {
        var uniqueColors = new HashSet<uint>();
        var stepX = Math.Max(1, bmp.Width / 40);
        var stepY = Math.Max(1, bmp.Height / 40);
        for (var y = 0; y < bmp.Height; y += stepY)
        {
            for (var x = 0; x < bmp.Width; x += stepX)
                uniqueColors.Add((uint)bmp.GetPixel(x, y));
        }
        Assert.True(uniqueColors.Count >= 12, $"{label} rendered too few distinct colors ({uniqueColors.Count}); expected rich Kinetic Volt Stadium Glass UI.");
    }

    [Fact]
    public void Desktop_Dark_Light_Escores_Finals_Mobile_Ornament_And_Indic_Render_At_Retina_2x()
    {
        HeadlessAvaloniaHarness.RunOnUiThread(() =>
        {
            var outDir = ResolveArtifactsParityDir();
            using var vm = new GodhaShellViewModel();
            var view = new MainShellView { DataContext = vm };

            // 1. Desktop Dark Command Home (D01)
            using (var darkBmp = HeadlessAvaloniaHarness.RenderRetina2xToPng(
                view, 1280, 800, ThemeVariant.Dark, Path.Combine(outDir, "01-desktop-command-home-dark-2x.png")))
            {
                Assert.Equal(2560, darkBmp.Width);
                Assert.Equal(1600, darkBmp.Height);
                AssertNonBlankVisual(darkBmp, "Desktop Dark Command Home");
            }

            // 2. Desktop Light Command Home (D02)
            vm.ToggleThemeCommand.Execute(null);
            using (var lightBmp = HeadlessAvaloniaHarness.RenderRetina2xToPng(
                view, 1280, 800, ThemeVariant.Light, Path.Combine(outDir, "02-desktop-command-home-light-2x.png")))
            {
                Assert.Equal(2560, lightBmp.Width);
                Assert.Equal(1600, lightBmp.Height);
                AssertNonBlankVisual(lightBmp, "Desktop Light Command Home");
            }

            // 3. Desktop Dark Live Escores 10.9 Target Telemetry Desk (D04)
            vm.ToggleThemeCommand.Execute(null);
            vm.SelectSection("range");
            Assert.True(vm.IsEscoresRangeVisible);
            using (var rangeBmp = HeadlessAvaloniaHarness.RenderRetina2xToPng(
                view, 1280, 800, ThemeVariant.Dark, Path.Combine(outDir, "03-desktop-escores-range-10-9-dark-2x.png")))
            {
                Assert.Equal(2560, rangeBmp.Width);
                AssertNonBlankVisual(rangeBmp, "Desktop Dark Escores 10.9 Target Desk");
            }

            // 4. Desktop Dark Championship Finals Elimination Ladder & Jury Desk (D05)
            vm.SelectSection("championships");
            Assert.True(vm.IsChampionshipsVisible);
            using (var finalsBmp = HeadlessAvaloniaHarness.RenderRetina2xToPng(
                view, 1280, 800, ThemeVariant.Dark, Path.Combine(outDir, "04-desktop-finals-elimination-dark-2x.png")))
            {
                Assert.Equal(2560, finalsBmp.Width);
                AssertNonBlankVisual(finalsBmp, "Desktop Dark Finals Elimination Ladder");
            }

            // 5. Mobile 393x852 VisionOS 50px Ornament Dock (M01)
            vm.ShowSimulatedTrafficLights = false;
            vm.SelectSection("home");
            using (var mobileBmp = HeadlessAvaloniaHarness.RenderRetina2xToPng(
                view, 393, 852, ThemeVariant.Dark, Path.Combine(outDir, "05-mobile-ornament-393x852-dark-2x.png")))
            {
                Assert.Equal(786, mobileBmp.Width);
                Assert.Equal(1704, mobileBmp.Height);
                Assert.True(vm.IsCompactViewport);
                AssertNonBlankVisual(mobileBmp, "Mobile 393x852 Dark VisionOS Ornament");
            }

            // 6. Desktop Dark Performance Lab & Indic Malayalam Coaching Audio + RTL Urdu verification (D06)
            vm.ShowSimulatedTrafficLights = true;
            vm.SelectLanguage("ur-IN");
            Assert.Equal(FlowDirection.RightToLeft, vm.ActiveFlowDirection);
            vm.SelectLanguage("ml-IN");
            Assert.Equal(FlowDirection.LeftToRight, vm.ActiveFlowDirection);
            vm.SelectSection("lab");
            Assert.True(vm.IsPerformanceLabVisible);
            using (var labBmp = HeadlessAvaloniaHarness.RenderRetina2xToPng(
                view, 1280, 800, ThemeVariant.Dark, Path.Combine(outDir, "06-desktop-performance-lab-indic-dark-2x.png")))
            {
                Assert.Equal(2560, labBmp.Width);
                AssertNonBlankVisual(labBmp, "Desktop Dark Performance Lab Indic");
            }
        });
    }

    [Fact]
    public void GodhaDesktopApp_Initializes_Shared_Stadium_Glass_Resources_And_Name_Cleanly()
    {
        HeadlessAvaloniaHarness.RunOnUiThread(() =>
        {
            var app = new GodhaDesktopApp();
            Assert.Equal("Godha", app.Name);
            app.Initialize();
            Assert.Equal("Godha", app.Name);
            Assert.Equal(3, app.Resources.MergedDictionaries.Count);
            Assert.Equal(4, app.Styles.Count);

            var uiApp = new GodhaApp();
            Assert.Equal("Godha", uiApp.Name);
        });
    }

    [Fact]
    public async Task EndToEnd_DailyUse_Workflows_Escores_Jury_Folium_Connect_Acwr_And_Search_Pass()
    {
        HeadlessAvaloniaHarness.EnsureInitialized();
        using var vm = new GodhaShellViewModel();

        // 1. Offline Quick Search & Discipline Routing
        vm.ToggleQuickSearchCommand.Execute(null);
        Assert.True(vm.IsQuickSearchOpen);
        vm.QuickSearchQuery = "Shotokan";
        Assert.Single(vm.QuickSearchResults);
        vm.ExecuteQuickSearchMatchCommand.Execute(null);
        Assert.False(vm.IsQuickSearchOpen);
        Assert.True(vm.IsVaultOrSettingsVisible);

        vm.SelectDiscipline("athletics");
        Assert.True(vm.IsTrainingCentreVisible);
        Assert.Contains("Athletics", vm.ActiveDisciplineContext, StringComparison.Ordinal);

        // 2. Training Centre: Zero Double-Booking & Expired Cylinder #CYL-14 Safety Hold
        vm.BookSafePracticeSlotCommand.Execute(null);
        Assert.Contains("BOOKED:", vm.FacilityBookingFeedback, StringComparison.Ordinal);
        vm.BookSafePracticeSlotCommand.Execute(null);
        Assert.Contains("Zero Double-Booking", vm.FacilityBookingFeedback, StringComparison.Ordinal);
        vm.AttemptExpiredCylinderBookingCommand.Execute(null);
        Assert.Contains("SAFETY LOCK ENFORCED", vm.FacilityBookingFeedback, StringComparison.Ordinal);
        Assert.Contains("CYL-14", vm.FacilityBookingFeedback, StringComparison.Ordinal);

        // 3. Escores 10.9 Shot Entry, Malfunction Log & Unratified Folium Refusal
        var initialShotCount = vm.AnanyaLaneShots.Count;
        vm.RecordQuickTenPointNineShotCommand.Execute(null);
        Assert.Equal(initialShotCount + 1, vm.AnanyaLaneShots.Count);
        vm.LogMalfunctionCommand.Execute(null);
        Assert.Contains("Malfunction #01", vm.RangeOfficerStatusNote, StringComparison.Ordinal);

        vm.ExportAndVerifyFoliumCredentialCommand.Execute(null);
        Assert.Contains("unratified_match_denied", vm.FoliumExportStatus, StringComparison.Ordinal);

        // 4. Jury Protest Adjudication (Uphold + Immutable SUPERSEDES) & Dual-Key Ratification
        Assert.True(vm.HasOpenProtest);
        Assert.False(vm.CanRatifyMatch);
        vm.UpholdActiveProtestCommand.Execute(null);
        Assert.False(vm.HasOpenProtest);
        Assert.True(vm.CanRatifyMatch);
        Assert.Contains("UPHELD", vm.ActiveProtestBadge, StringComparison.Ordinal);

        vm.RatifyOfficialMatchCommand.Execute(null);
        Assert.True(vm.IsMatchRatified);
        Assert.Equal(MatchLifecycleState.RatifiedOfficial, vm.MatchLifecycleState);
        Assert.Contains("RATIFIED_OFFICIAL", vm.JurySignerStatusText, StringComparison.Ordinal);

        // 5. Offline W3C VC 2.0 Folium Export + Cryptographic Tamper Rejection
        vm.ExportAndVerifyFoliumCredentialCommand.Execute(null);
        Assert.Contains("VERIFIED OFFLINE", vm.FoliumExportStatus, StringComparison.Ordinal);
        Assert.Contains("Tamper Check PASSED", vm.FoliumExportStatus, StringComparison.Ordinal);

        // 6. Godha Connect Exact-Code Belt Verification (DPDP <18 InitialsOnly)
        vm.VerifyConnectCertificateCommand.Execute(null);
        Assert.Contains("[Valid]", vm.ConnectVerificationSummary, StringComparison.Ordinal);
        Assert.Contains("A. M.", vm.ConnectVerificationSummary, StringComparison.Ordinal);
        Assert.Contains("InitialsOnly", vm.ConnectVerificationSummary, StringComparison.Ordinal);
        Assert.Contains("godha://org/puliyanmakkal-shotokan", vm.ConnectVerificationSummary, StringComparison.Ordinal);

        vm.ConnectCertificateQuery = "PSK-2026-UNKNOWN-9999";
        vm.VerifyConnectCertificateCommand.Execute(null);
        Assert.Contains("NOT_FOUND", vm.ConnectVerificationSummary, StringComparison.Ordinal);

        // 7. ACWR Overload Guardrail & Language Cycling (incl. Urdu RTL)
        vm.SimulateWorkloadSpikeCommand.Execute(null);
        vm.SimulateWorkloadSpikeCommand.Execute(null);
        vm.SimulateWorkloadSpikeCommand.Execute(null);
        Assert.Equal(AcwrWorkloadZone.OverloadAlert, vm.ActiveAcwr.Zone);
        vm.ResetOptimalWorkloadCommand.Execute(null);
        Assert.Equal(AcwrWorkloadZone.Optimal, vm.ActiveAcwr.Zone);

        vm.SelectLanguageCommand.Execute("ur-IN");
        Assert.Equal(FlowDirection.RightToLeft, vm.ActiveFlowDirection);
        vm.CycleCoachingLanguageCommand.Execute(null);
        Assert.Equal(FlowDirection.LeftToRight, vm.ActiveFlowDirection);

        // 8. MemKernel U > T > A Live Trust Ring Guard & Offline Ask Ava
        await vm.RunMemKernelTrustSelfTestCommand.ExecuteAsync(null);
        Assert.Contains("TRUST RING VERIFIED", vm.MemKernelGuardStatus, StringComparison.Ordinal);
        Assert.Contains("REFUSED", vm.MemKernelGuardStatus, StringComparison.Ordinal);

        vm.AskAvaPrompt = "How do I stabilize Series 5 hold?";
        await vm.SendAskAvaCommand.ExecuteAsync(null);
        Assert.Contains("MemKernel Brief", vm.AskAvaResponse, StringComparison.Ordinal);
        Assert.True(string.IsNullOrEmpty(vm.AskAvaPrompt));
    }

    [Fact]
    public async Task MainWindow_Close_And_Framework_Shutdown_Drain_Are_Instant_And_NonBlocking_Under_150ms()
    {
        HeadlessAvaloniaHarness.EnsureInitialized();

        // Verify canonical Framework Wave 31 InnvtAppIdentity
        Assert.Equal("godha", GodhaDesktopApp.AppIdentity.BrandId);
        Assert.Equal("Godha", GodhaDesktopApp.AppIdentity.DisplayName);
        Assert.Equal("com.godha.app", GodhaDesktopApp.AppIdentity.ApplicationId);

        // Verify Framework DesktopShutdownDrainCoordinator <= 150 ms non-blocking participant drain
        var drainCoordinator = new DesktopShutdownDrainCoordinator(DesktopShutdownDrainCoordinator.DefaultDrainBudget);
        var vmForDrain = new GodhaShellViewModel();
        using var registration = drainCoordinator.RegisterParticipant(
            "godha-shell-viewmodel",
            ct => vmForDrain.DrainForShutdownAsync(ct));

        var report = await drainCoordinator.BeginShutdownAsync();
        Assert.Equal(InnvtShutdownPhase.Completed, report.Phase);
        Assert.Equal(AppWorkDrainStatus.Drained, report.DrainStatus);
        Assert.Empty(report.TimedOutParticipants);
        Assert.Empty(report.FailedParticipants);
        Assert.True(
            report.Elapsed <= DesktopShutdownDrainCoordinator.DefaultDrainBudget,
            $"Framework shutdown drain took {report.Elapsed.TotalMilliseconds:F1} ms (budget <= 150 ms).");

        // Verify live MainWindow open + close + ViewModel disposal completes < 200 ms on Avalonia UI thread
        var elapsedMs = HeadlessAvaloniaHarness.RunOnUiThread(() =>
        {
            var vm = new GodhaShellViewModel();
            var window = new MainWindow(vm);
            window.Show();
            Dispatcher.UIThread.RunJobs();

            var sw = Stopwatch.StartNew();
            window.Close();
            Dispatcher.UIThread.RunJobs();
            sw.Stop();
            return sw.ElapsedMilliseconds;
        });

        Assert.True(
            elapsedMs < 200,
            $"MainWindow close + ViewModel dispose took {elapsedMs} ms (budget < 200 ms).");
    }
}
