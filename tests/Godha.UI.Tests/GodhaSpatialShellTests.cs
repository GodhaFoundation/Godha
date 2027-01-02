// SPDX-License-Identifier: MIT
// Copyright 2026 Godha / Innvt contributors.

using System.Diagnostics;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Chrome;
using Avalonia.Controls.Primitives;
using Avalonia.Input;
using Avalonia.Platform;
using Avalonia.Interactivity;
using Avalonia.LogicalTree;
using Avalonia.Media;
using Avalonia.Styling;
using Avalonia.Threading;
using Avalonia.VisualTree;
using Godha.Core.Domain;
using Godha.Core.Services;
using Godha.Desktop;
using Godha.UI;
using Godha.UI.Services;
using Godha.UI.ViewModels;
using Godha.UI.Views;
using Innvt.Framework.Abstractions.Lifecycle;
using Innvt.Framework.Abstractions.Onboarding;
using Innvt.Framework.Avalonia.Controls;
using Innvt.Framework.Avalonia.Controls.Onboarding;
using Innvt.Framework.Avalonia.Presentation;
using Innvt.Framework.Contracts.Onboarding;
using Innvt.Framework.Core.Lifecycle;
using Innvt.Framework.Core.Onboarding;
using Innvt.Framework.Core.Recovery;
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
            Assert.Equal(5, app.Styles.Count);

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

    private sealed class StubBackupProbe : IInnvtBackupEnvironmentProbe
    {
        private readonly string _profileRoot;
        private readonly HashSet<string> _existingDirs;

        public StubBackupProbe(string profileRoot, params string[] existingDirs)
        {
            _profileRoot = profileRoot;
            _existingDirs = new HashSet<string>(existingDirs, StringComparer.Ordinal);
        }

        public bool IsMacOS => true;
        public bool IsWindows => false;
        public string? UserProfilePath => _profileRoot;
        public string? GetEnvironmentVariable(string variableName) => null;
        public bool DirectoryExists(string path) => _existingDirs.Contains(path);
        public IEnumerable<string> EnumerateDirectories(string directoryPath, string searchPattern) =>
            _existingDirs.Where(d => d.StartsWith(directoryPath + Path.DirectorySeparatorChar, StringComparison.Ordinal));
    }

    [Fact]
    public void Wave33_ZeroFlash_Onboarding_WhatsNew_PqcBackup_SettingsReentry_And_OssFallback_Pass_And_Render_2x()
    {
        var tempRoot = Path.Combine(Path.GetTempPath(), $"godha-wave33-ui-{Guid.NewGuid():N}");
        var stateDir = Path.Combine(tempRoot, "state");
        var backupRoot = Path.Combine(tempRoot, "backups");
        var customDir = Path.Combine(tempRoot, "custom-drive");
        Directory.CreateDirectory(tempRoot);

        try
        {
            var fakeICloud = Path.Combine(tempRoot, "Library", "Mobile Documents", "com~apple~CloudDocs");
            var fakeGDrive = Path.Combine(tempRoot, "Library", "CloudStorage", "GoogleDrive-athlete", "My Drive");
            var fakeOneDrive = Path.Combine(tempRoot, "OneDrive");
            var probe = new StubBackupProbe(
                tempRoot,
                fakeICloud,
                Path.Combine(tempRoot, "Library", "CloudStorage"),
                Path.Combine(tempRoot, "Library", "CloudStorage", "GoogleDrive-athlete"),
                fakeGDrive,
                fakeOneDrive);
            var resolver = new InnvtBackupLocationResolver(probe);

            HeadlessAvaloniaHarness.RunOnUiThread(() =>
            {
                var outDir = ResolveArtifactsParityDir();

                // 1. Fresh install -> Zero-Flash FirstTimeOnboarding (persistent, NEVER auto-dismisses)
                var store1 = new InnvtOnboardingStateStore(stateDir);
                using var vm1 = new GodhaShellViewModel(store1, resolver, "0.1.0", backupRoot, persistBackupsToDisk: true);
                Assert.Equal(InnvtStartupRouteDecision.FirstTimeOnboarding, vm1.StartupRoute);
                Assert.True(vm1.IsFirstRunOnboardingVisible);
                Assert.False(vm1.IsWorkspaceVisible);
                Assert.False(vm1.IsWhatsNewOverlayVisible);
                Assert.Contains(vm1.DetectedBackupLocations, l => l.Provider == InnvtBackupProvider.AppleICloudDrive && l.IsDetected);
                Assert.Contains(vm1.DetectedBackupLocations, l => l.Provider == InnvtBackupProvider.GoogleDrive && l.IsDetected);
                Assert.Contains(vm1.DetectedBackupLocations, l => l.Provider == InnvtBackupProvider.OneDrive && l.IsDetected);
                Assert.Contains(vm1.DetectedBackupLocations, l => l.Provider == InnvtBackupProvider.InnvtOneFuture && l.IsComingSoon);

                var view1 = new MainShellView(isReducedMotion: true) { DataContext = vm1 };
                Assert.Equal(InnvtStartupStage.FirstTimeOnboarding, view1.StartupGateHostControl.ActiveStage);
                Assert.True(view1.OnboardingFlowHost.IsVisible);
                Assert.False(vm1.IsWorkspaceVisible);

                // Terms card MUST start collapsed by default
                using (var welcomeDesktopBmp = HeadlessAvaloniaHarness.RenderRetina2xToPng(
                    view1, 1280, 800, ThemeVariant.Dark, Path.Combine(outDir, "07-desktop-wave33-onboarding-welcome-2x.png")))
                {
                    Assert.Equal(2560, welcomeDesktopBmp.Width);
                    AssertNonBlankVisual(welcomeDesktopBmp, "Wave 33 Desktop Dark Onboarding Welcome");
                }

                var agreementCard = view1.OnboardingFlowHost.GetVisualDescendants().OfType<InnvtExpandableAgreementCard>().First();
                Assert.False(agreementCard.IsExpanded);

                using (var welcomeMobileBmp = HeadlessAvaloniaHarness.RenderRetina2xToPng(
                    view1, 393, 852, ThemeVariant.Dark, Path.Combine(outDir, "08-mobile-wave33-onboarding-welcome-2x.png")))
                {
                    Assert.Equal(786, welcomeMobileBmp.Width);
                    AssertNonBlankVisual(welcomeMobileBmp, "Wave 33 Mobile 393x852 Dark Onboarding Welcome");
                }

                // Step 2: WhatsApp-style Backup Choice Step
                view1.OnboardingFlowHost.CurrentStep = InnvtOnboardingStep.Backup;
                using (var backupDesktopBmp = HeadlessAvaloniaHarness.RenderRetina2xToPng(
                    view1, 1280, 800, ThemeVariant.Dark, Path.Combine(outDir, "09-desktop-wave33-backup-choice-2x.png")))
                {
                    Assert.Equal(2560, backupDesktopBmp.Width);
                    AssertNonBlankVisual(backupDesktopBmp, "Wave 33 Desktop Dark Backup Choice");
                }

                using (var backupMobileBmp = HeadlessAvaloniaHarness.RenderRetina2xToPng(
                    view1, 393, 852, ThemeVariant.Dark, Path.Combine(outDir, "10-mobile-wave33-backup-choice-2x.png")))
                {
                    Assert.Equal(786, backupMobileBmp.Width);
                    AssertNonBlankVisual(backupMobileBmp, "Wave 33 Mobile 393x852 Dark Backup Choice");
                }

                // InnvtOneFuture CANNOT be persisted
                Assert.Throws<ArgumentException>(() => store1.Save(new InnvtOnboardingState
                {
                    OnboardingCompleted = true,
                    BackupProvider = InnvtBackupProvider.InnvtOneFuture,
                }));

                // Complete onboarding with CustomFolder + Weekly -> seals & verifies CNSA 2.0 backup on disk
                vm1.SelectQuickStartFocusCommand.Execute("range");
                vm1.CompleteOnboardingCommand.Execute(new InnvtOnboardingCompletionArgs(
                    InnvtBackupProvider.CustomFolder,
                    customDir,
                    InnvtBackupCadence.Weekly,
                    TermsAccepted: true));

                Assert.Equal(InnvtStartupRouteDecision.WorkspaceReady, vm1.StartupRoute);
                Assert.False(vm1.IsFirstRunOnboardingVisible);
                Assert.True(vm1.IsWorkspaceVisible);
                Assert.True(vm1.IsEscoresRangeVisible);
                Assert.NotNull(vm1.LastBackupOutcome);
                Assert.True(vm1.LastBackupOutcome!.Succeeded);
                Assert.True(vm1.LastBackupOutcome.RoundTripRestored);
                Assert.True(File.Exists(vm1.LastBackupOutcome.ArchiveFilePath));
                Assert.True(File.Exists(vm1.LastBackupOutcome.ManifestFilePath));

                // 2. Returning cold start on SAME version (0.1.0) -> Zero-Flash WorkspaceReady
                var store2 = new InnvtOnboardingStateStore(stateDir);
                using var vm2 = new GodhaShellViewModel(store2, resolver, "0.1.0", backupRoot, persistBackupsToDisk: true);
                Assert.Equal(InnvtStartupRouteDecision.WorkspaceReady, vm2.StartupRoute);
                Assert.False(vm2.IsFirstRunOnboardingVisible);
                Assert.False(vm2.IsWhatsNewOverlayVisible);
                Assert.True(vm2.IsWorkspaceVisible);
                Assert.Equal(InnvtBackupProvider.CustomFolder, vm2.SelectedBackupProvider);
                Assert.Equal(InnvtBackupCadence.Weekly, vm2.SelectedBackupCadence);

                // 3. Version bump (0.2.0) -> WhatsNewUpdate ONCE, then WorkspaceReady after Continue
                var store3 = new InnvtOnboardingStateStore(stateDir);
                using var vm3 = new GodhaShellViewModel(store3, resolver, "0.2.0", backupRoot, persistBackupsToDisk: true);
                Assert.Equal(InnvtStartupRouteDecision.WhatsNewUpdate, vm3.StartupRoute);
                Assert.False(vm3.IsFirstRunOnboardingVisible);
                Assert.True(vm3.IsWhatsNewOverlayVisible);

                var view3 = new MainShellView(isReducedMotion: true) { DataContext = vm3 };
                using (var whatsNewBmp = HeadlessAvaloniaHarness.RenderRetina2xToPng(
                    view3, 1280, 800, ThemeVariant.Dark, Path.Combine(outDir, "11-desktop-wave33-whats-new-2x.png")))
                {
                    Assert.Equal(2560, whatsNewBmp.Width);
                    AssertNonBlankVisual(whatsNewBmp, "Wave 33 Desktop Dark What's New Dialog");
                }

                vm3.DismissWhatsNewCommand.Execute(null);
                Assert.False(vm3.IsWhatsNewOverlayVisible);
                Assert.Equal(InnvtStartupRouteDecision.WorkspaceReady, vm3.StartupRoute);

                var store4 = new InnvtOnboardingStateStore(stateDir);
                using var vm4 = new GodhaShellViewModel(store4, resolver, "0.2.0", backupRoot, persistBackupsToDisk: true);
                Assert.Equal(InnvtStartupRouteDecision.WorkspaceReady, vm4.StartupRoute);
                Assert.False(vm4.IsWhatsNewOverlayVisible);

                // 4. Settings Re-Entry: Re-open What's New, Terms & Privacy, and Backup Destination anytime
                vm4.ReopenWhatsNewCommand.Execute(null);
                Assert.True(vm4.IsWhatsNewOverlayVisible);
                vm4.DismissWhatsNewCommand.Execute(null);
                Assert.False(vm4.IsWhatsNewOverlayVisible);

                vm4.OpenTermsSettingsCommand.Execute(null);
                Assert.True(vm4.IsTermsSettingsOverlayVisible);
                vm4.CloseTermsSettingsOverlayCommand.Execute(null);
                Assert.False(vm4.IsTermsSettingsOverlayVisible);

                vm4.OpenBackupSettingsCommand.Execute(null);
                Assert.True(vm4.IsBackupSettingsOverlayVisible);
                vm4.SelectedBackupProvider = InnvtBackupProvider.LocalOnly;
                vm4.SelectedBackupCadence = InnvtBackupCadence.Daily;
                vm4.SaveBackupPreferenceAndRunPqcBackupCommand.Execute(null);
                Assert.False(vm4.IsBackupSettingsOverlayVisible);
                Assert.Equal(InnvtBackupProvider.LocalOnly, vm4.OnboardingState.BackupProvider);
                Assert.NotNull(vm4.LastBackupOutcome);
                Assert.True(vm4.LastBackupOutcome!.Succeeded);

                // 5. Apache-2.0 OpenSource fallback view constructs cleanly
                var ossView = GodhaOssOnboardingFactory.CreateOssOnboardingView();
                Assert.Equal(InnvtContractBackupProvider.LocalOnly, ossView.SelectedProvider);
            });
        }
        finally
        {
            if (Directory.Exists(tempRoot))
                Directory.Delete(tempRoot, recursive: true);
        }
    }

    [Fact]
    public void Wave34_Calm_Startup_Recovery_SingleSurface_CollapsedDetails_ZeroArchive_LegacyTerms_And_Quit_Pass_And_Render_2x()
    {
        var tempRoot = Path.Combine(Path.GetTempPath(), $"godha-wave36-ui-{Guid.NewGuid():N}");
        var profileDir = Path.Combine(tempRoot, "profile");
        var stateDir = Path.Combine(profileDir, "Onboarding");
        var backupRoot = Path.Combine(tempRoot, "backups");
        Directory.CreateDirectory(stateDir);
        Directory.CreateDirectory(backupRoot);

        try
        {
            var completedStore = new InnvtOnboardingStateStore(stateDir);
            completedStore.Save(new InnvtOnboardingState
            {
                SchemaVersion = InnvtOnboardingState.CurrentSchemaVersion,
                OnboardingCompleted = true,
                TermsAcceptedVersion = GodhaOnboardingContentCatalog.CurrentTermsVersion,
                TermsAcceptedUtc = new DateTimeOffset(2026, 12, 30, 0, 0, 0, TimeSpan.Zero),
                LastSeenAppVersion = "0.1.0",
                BackupProvider = InnvtBackupProvider.LocalOnly,
                BackupCadence = InnvtBackupCadence.Daily,
            });

            HeadlessAvaloniaHarness.RunOnUiThread(() =>
            {
                var outDir = ResolveArtifactsParityDir();
                var simulateFailure = true;
                GodhaStartupStorageFailure? CheckStorage() => simulateFailure
                    ? new GodhaStartupStorageFailure(
                        Reason: InnvtStartupRecoveryReason.ProfileCorruptOrLocked,
                        Diagnostics: "Storage open error (SQLite code 26): file is locked or unreadable at godha-arena.db",
                        ProfileDirectory: profileDir)
                    : null;

                var liveStore = new InnvtOnboardingStateStore(stateDir);
                using var vm = new GodhaShellViewModel(
                    onboardingStateStore: liveStore,
                    backupLocationResolver: null,
                    currentAppVersion: "0.1.0",
                    localBackupFallbackRoot: backupRoot,
                    persistBackupsToDisk: false,
                    startupHealthCheck: CheckStorage,
                    profileDirectoryForRecovery: profileDir);

                // 1. Starts synchronously in StartupRecovery with strict single-surface exclusivity and ZERO Archive controls
                Assert.Equal(InnvtStartupStage.StartupRecovery, vm.ActiveStartupStage);
                Assert.True(vm.IsStartupRecoveryVisible);
                Assert.False(vm.IsWorkspaceVisible);
                Assert.False(vm.IsFirstRunOnboardingVisible);
                Assert.False(vm.IsWhatsNewOverlayVisible);

                var view = new MainShellView { DataContext = vm };
                Assert.Equal(InnvtStartupStage.StartupRecovery, view.StartupGateHostControl.ActiveStage);

                using (var darkBmp = HeadlessAvaloniaHarness.RenderRetina2xToPng(
                    view, 1280, 800, ThemeVariant.Dark, Path.Combine(outDir, "12-desktop-wave34-startup-recovery-dark-2x.png")))
                {
                    Assert.Equal(2560, darkBmp.Width);
                    AssertNonBlankVisual(darkBmp, "Wave 36 Desktop Dark Startup Recovery");
                }

                var gateLayers = view.StartupGateHostControl.GetVisualDescendants().OfType<ContentControl>().ToList();
                var recoveryLayer = gateLayers.First(c => c.Name == "PART_StartupRecoveryLayer");
                var workspaceLayer = gateLayers.First(c => c.Name == "PART_WorkspaceLayer");
                var onboardingLayer = gateLayers.First(c => c.Name == "PART_OnboardingLayer");
                var whatsNewLayer = gateLayers.First(c => c.Name == "PART_WhatsNewLayer");
                Assert.True(recoveryLayer.IsVisible && recoveryLayer.IsEnabled);
                Assert.False(workspaceLayer.IsVisible || workspaceLayer.IsEnabled);
                Assert.False(onboardingLayer.IsVisible || onboardingLayer.IsEnabled);
                Assert.False(whatsNewLayer.IsVisible || whatsNewLayer.IsEnabled);

                // Wave 36: ZERO Archive buttons or Archive confirmation banners exist anywhere in the visual tree
                var recoveryHost = view.StartupRecoveryHostControl;
                Assert.DoesNotContain(recoveryHost.GetVisualDescendants().OfType<Button>(), b =>
                    string.Equals(b.Name, "PART_ArchiveButton", StringComparison.Ordinal) ||
                    (b.Content?.ToString()?.Contains("Archive", StringComparison.OrdinalIgnoreCase) ?? false));
                Assert.DoesNotContain(recoveryHost.GetVisualDescendants().OfType<Border>(), b =>
                    string.Equals(b.Name, "PART_ArchiveConfirmBanner", StringComparison.Ordinal));

                var surface = recoveryHost.GetVisualDescendants().OfType<GlassSurface>().First(s => s.Name == "PART_RecoverySurface");
                var logoHost = recoveryHost.GetVisualDescendants().OfType<ContentControl>().First(c => c.Name == "PART_RecoveryLogoHost");
                var techCard = recoveryHost.GetVisualDescendants().OfType<Border>().First(b => b.Name == "PART_TechnicalDetailsCard");
                var techToggle = recoveryHost.GetVisualDescendants().OfType<ToggleButton>().First(t => t.Name == "PART_TechnicalDetailsToggle");
                var techBody = recoveryHost.GetVisualDescendants().OfType<Border>().First(b => b.Name == "PART_TechnicalDetailsBody");
                var errorTitle = recoveryHost.GetVisualDescendants().OfType<TextBlock>().First(t => t.Name == "PART_ErrorTitle");
                var errorSummary = recoveryHost.GetVisualDescendants().OfType<TextBlock>().First(t => t.Name == "PART_ErrorSummary");

                Assert.True(surface.Bounds.Width <= 581.0);
                Assert.True(logoHost.IsVisible);
                Assert.True(techCard.IsVisible);
                Assert.False(recoveryHost.IsTechnicalDetailsExpanded);
                Assert.False(techBody.IsVisible);

                techToggle.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                Dispatcher.UIThread.RunJobs();
                Assert.True(recoveryHost.IsTechnicalDetailsExpanded);
                Assert.True(techBody.IsVisible);
                techToggle.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                Dispatcher.UIThread.RunJobs();
                Assert.False(recoveryHost.IsTechnicalDetailsExpanded);
                Assert.False(techBody.IsVisible);

                // Visible copy must have zero keychain/sqlcipher/vault/archive jargon across all reasons
                foreach (var reason in Enum.GetValues<InnvtStartupRecoveryReason>())
                {
                    vm.StartupRecoveryReason = reason;
                    Dispatcher.UIThread.RunJobs();
                    var titleText = errorTitle.Text ?? string.Empty;
                    var summaryText = errorSummary.Text ?? string.Empty;
                    foreach (var jargon in new[] { "keychain", "sqlcipher", "vault", "archive" })
                    {
                        Assert.DoesNotContain(jargon, titleText, StringComparison.OrdinalIgnoreCase);
                        Assert.DoesNotContain(jargon, summaryText, StringComparison.OrdinalIgnoreCase);
                    }
                }
                vm.StartupRecoveryReason = InnvtStartupRecoveryReason.ProfileCorruptOrLocked;

                using (var lightBmp = HeadlessAvaloniaHarness.RenderRetina2xToPng(
                    view, 1280, 800, ThemeVariant.Light, Path.Combine(outDir, "13-desktop-wave34-startup-recovery-light-2x.png")))
                {
                    Assert.Equal(2560, lightBmp.Width);
                    AssertNonBlankVisual(lightBmp, "Wave 36 Desktop Light Startup Recovery");
                }

                using (var mobileBmp = HeadlessAvaloniaHarness.RenderRetina2xToPng(
                    view, 393, 852, ThemeVariant.Dark, Path.Combine(outDir, "14-mobile-wave34-startup-recovery-dark-2x.png")))
                {
                    Assert.Equal(786, mobileBmp.Width);
                    AssertNonBlankVisual(mobileBmp, "Wave 36 Mobile 393x852 Dark Startup Recovery");
                }

                // 2. Retry while still failing keeps recovery open with calm non-jargon, non-archive status
                vm.RetryStartupRecoveryCommand.Execute(null);
                Assert.Equal(InnvtStartupStage.StartupRecovery, vm.ActiveStartupStage);
                Assert.NotNull(vm.StartupRecoveryStatusMessage);
                foreach (var jargon in new[] { "keychain", "sqlcipher", "vault", "archive" })
                {
                    Assert.DoesNotContain(jargon, vm.StartupRecoveryStatusMessage!, StringComparison.OrdinalIgnoreCase);
                }

                // 3. Quit remains non-blocking even during busy state
                var quitCount = 0;
                vm.QuitRequested += (_, _) => quitCount++;
                vm.IsStartupRecoveryBusy = true;
                vm.QuitFromStartupRecoveryCommand.Execute(null);
                Assert.Equal(1, quitCount);
                vm.IsStartupRecoveryBusy = false;

                // 4. Retry succeeds when storage becomes readable -> transitions cleanly to Workspace with zero garbage dirs
                simulateFailure = false;
                vm.RetryStartupRecoveryCommand.Execute(null);
                Assert.Equal(InnvtStartupStage.Workspace, vm.ActiveStartupStage);
                Assert.True(vm.IsWorkspaceVisible);
                Assert.False(Directory.Exists(Path.Combine(profileDir, "recovery-archives")));

                // 5. Direct onboarding gate ResetForFreshStart() resets onboarding cleanly without creating garbage dirs
                using var coordinatorForReset = new GodhaOnboardingCoordinator(liveStore);
                coordinatorForReset.ResetForFreshStart();
                var reloadedAfterReset = new InnvtOnboardingStateStore(stateDir);
                using var vmAfterReset = new GodhaShellViewModel(reloadedAfterReset, null, "0.1.0", backupRoot, persistBackupsToDisk: false);
                Assert.Equal(InnvtStartupRouteDecision.FirstTimeOnboarding, vmAfterReset.StartupRoute);
                Assert.Equal(InnvtStartupStage.FirstTimeOnboarding, vmAfterReset.ActiveStartupStage);

                // 6. Legacy "legacy-*" terms version NEVER silently bypasses Wave 33 Visual Onboarding
                var legacyStateDir = Path.Combine(tempRoot, "legacy-state");
                var legacyStore = new InnvtOnboardingStateStore(legacyStateDir);
                legacyStore.Save(new InnvtOnboardingState
                {
                    SchemaVersion = InnvtOnboardingState.CurrentSchemaVersion,
                    OnboardingCompleted = true,
                    TermsAcceptedVersion = "legacy-2026-pre-wave33",
                    TermsAcceptedUtc = new DateTimeOffset(2026, 12, 28, 0, 0, 0, TimeSpan.Zero),
                    LastSeenAppVersion = "0.1.0",
                    BackupProvider = InnvtBackupProvider.LocalOnly,
                    BackupCadence = InnvtBackupCadence.Daily,
                });

                Assert.True(GodhaOnboardingCoordinator.RequiresInitialTermsAcceptance("legacy-2026-pre-wave33"));
                using var vmLegacy = new GodhaShellViewModel(legacyStore, null, "0.1.0", backupRoot, persistBackupsToDisk: false);
                Assert.Equal(InnvtStartupRouteDecision.FirstTimeOnboarding, vmLegacy.StartupRoute);
                Assert.Equal(InnvtStartupStage.FirstTimeOnboarding, vmLegacy.ActiveStartupStage);
                Assert.True(vmLegacy.IsFirstRunOnboardingVisible);
                Assert.False(vmLegacy.IsWorkspaceVisible);
            });
        }
        finally
        {
            if (Directory.Exists(tempRoot))
                Directory.Delete(tempRoot, recursive: true);
        }
    }

    [Fact]
    public void Wave35_RestoreFromBackup_CalmerHierarchy_DowngradeProtection_And_DesktopSecureStorage_Pass_And_Render_2x()
    {
        var tempRoot = Path.Combine(Path.GetTempPath(), $"godha-wave35-ui-{Guid.NewGuid():N}");
        var profileDir = Path.Combine(tempRoot, "profile");
        var snapDir = Path.Combine(profileDir, InnvtDatabaseMigrationSnapshotGuard.DefaultSnapshotFolderName);
        var stateDir = Path.Combine(profileDir, "Onboarding");
        var backupRoot = Path.Combine(tempRoot, "backups");
        var secDir = Path.Combine(tempRoot, "security");
        Directory.CreateDirectory(snapDir);
        Directory.CreateDirectory(stateDir);
        Directory.CreateDirectory(backupRoot);
        Directory.CreateDirectory(secDir);

        try
        {
            // 1. Desktop InnvtSecureStorage.Create initializes cleanly (no legacy Keychain prompt)
            var secureStorage = GodhaDesktopApp.CreateSecureStorage(secDir);
            Assert.NotNull(secureStorage);

            // 2. Seed a verified pre-migration SHA-384 safety snapshot so Restore from Backup auto-discovers it
            var dbPath = Path.Combine(profileDir, "godha-arena.db");
            var goodBytes = System.Text.Encoding.UTF8.GetBytes("verified-pre-upgrade-godha-arena-db-bytes");
            var goodSha384 = Convert.ToHexStringLower(System.Security.Cryptography.SHA384.HashData(goodBytes));
            const string snapFileName = "godha-arena.db.pre-v2.20270101-133000000Z.bak";
            File.WriteAllBytes(Path.Combine(snapDir, snapFileName), goodBytes);
            File.WriteAllText(
                Path.Combine(snapDir, "godha-arena.db.pre-v2.20270101-133000000Z.sha384.json"),
                $$"""{"schemaVersion":1,"applicationId":"com.godha.app","appVersion":"0.1.0","targetSchemaVersion":2,"plaintextSha384":"{{goodSha384}}","snapshotFileName":"{{snapFileName}}","encrypted":false,"createdUtc":"2027-01-01T13:30:00Z"}""");
            File.WriteAllText(dbPath, "corrupted-bytes");

            var completedStore = new InnvtOnboardingStateStore(stateDir);
            completedStore.Save(new InnvtOnboardingState
            {
                SchemaVersion = InnvtOnboardingState.CurrentSchemaVersion,
                OnboardingCompleted = true,
                TermsAcceptedVersion = GodhaOnboardingContentCatalog.CurrentTermsVersion,
                TermsAcceptedUtc = new DateTimeOffset(2026, 12, 30, 0, 0, 0, TimeSpan.Zero),
                LastSeenAppVersion = "0.1.0",
                BackupProvider = InnvtBackupProvider.LocalOnly,
                BackupCadence = InnvtBackupCadence.Daily,
            });

            HeadlessAvaloniaHarness.RunOnUiThread(() =>
            {
                var outDir = ResolveArtifactsParityDir();
                var dbHealthy = false;
                GodhaStartupStorageFailure? CheckStorage() => dbHealthy
                    ? null
                    : new GodhaStartupStorageFailure(
                        Reason: InnvtStartupRecoveryReason.ProfileCorruptOrLocked,
                        Diagnostics: "Storage check failed: simulated corrupt database file",
                        ProfileDirectory: profileDir);

                using var vm = new GodhaShellViewModel(
                    onboardingStateStore: completedStore,
                    backupLocationResolver: null,
                    currentAppVersion: "0.1.0",
                    localBackupFallbackRoot: backupRoot,
                    persistBackupsToDisk: false,
                    startupHealthCheck: CheckStorage,
                    profileDirectoryForRecovery: profileDir);

                // Auto-discovered verified snapshot enables Restore from Backup with zero Archive controls
                Assert.Equal(InnvtStartupStage.StartupRecovery, vm.ActiveStartupStage);
                Assert.True(vm.CanRestoreFromBackup);
                Assert.NotNull(vm.BackupSummaryPreview);

                var view = new MainShellView { DataContext = vm };

                using (var darkBmp = HeadlessAvaloniaHarness.RenderRetina2xToPng(
                    view, 1280, 800, ThemeVariant.Dark, Path.Combine(outDir, "15-desktop-wave35-restore-backup-dark-2x.png")))
                {
                    Assert.Equal(2560, darkBmp.Width);
                    AssertNonBlankVisual(darkBmp, "Wave 36 Desktop Dark Restore from Backup");
                }

                var recoveryHost = view.StartupRecoveryHostControl;
                var restoreBtn = recoveryHost.GetVisualDescendants().OfType<Button>().First(b => b.Name == "PART_RestoreBackupButton");
                var retryBtn = recoveryHost.GetVisualDescendants().OfType<Button>().First(b => b.Name == "PART_RetryButton");
                var quitBtn = recoveryHost.GetVisualDescendants().OfType<Button>().First(b => b.Name == "PART_QuitButton");
                var backupBanner = recoveryHost.GetVisualDescendants().OfType<Border>().First(b => b.Name == "PART_BackupSummaryBanner");
                var errorTitle = recoveryHost.GetVisualDescendants().OfType<TextBlock>().First(t => t.Name == "PART_ErrorTitle");
                var errorSummary = recoveryHost.GetVisualDescendants().OfType<TextBlock>().First(t => t.Name == "PART_ErrorSummary");

                // Calmer Wave 36 zero-garbage hierarchy: Restore from Backup (.primary), Try Again (.secondary), Quit (.secondary), ZERO Archive button
                Assert.True(backupBanner.IsVisible);
                Assert.True(restoreBtn.IsVisible);
                Assert.Contains("primary", restoreBtn.Classes);
                Assert.Contains("secondary", retryBtn.Classes);
                Assert.True(quitBtn.IsVisible);
                Assert.DoesNotContain(recoveryHost.GetVisualDescendants().OfType<Button>(), b =>
                    string.Equals(b.Name, "PART_ArchiveButton", StringComparison.Ordinal));

                foreach (var jargon in new[] { "keychain", "sqlcipher", "vault", "archive" })
                {
                    Assert.DoesNotContain(jargon, errorTitle.Text ?? string.Empty, StringComparison.OrdinalIgnoreCase);
                    Assert.DoesNotContain(jargon, errorSummary.Text ?? string.Empty, StringComparison.OrdinalIgnoreCase);
                    Assert.DoesNotContain(jargon, vm.BackupSummaryPreview ?? string.Empty, StringComparison.OrdinalIgnoreCase);
                }

                using (var lightBmp = HeadlessAvaloniaHarness.RenderRetina2xToPng(
                    view, 1280, 800, ThemeVariant.Light, Path.Combine(outDir, "16-desktop-wave35-restore-backup-light-2x.png")))
                {
                    Assert.Equal(2560, lightBmp.Width);
                    AssertNonBlankVisual(lightBmp, "Wave 36 Desktop Light Restore from Backup");
                }

                using (var mobileBmp = HeadlessAvaloniaHarness.RenderRetina2xToPng(
                    view, 393, 852, ThemeVariant.Dark, Path.Combine(outDir, "17-mobile-wave35-restore-backup-dark-2x.png")))
                {
                    Assert.Equal(786, mobileBmp.Width);
                    AssertNonBlankVisual(mobileBmp, "Wave 36 Mobile Dark Restore from Backup");
                }

                // Executing RestoreFromBackup verifies SHA-384, restores exact bytes, and transitions cleanly to Workspace
                dbHealthy = true;
                vm.RestoreFromBackupCommand.Execute(null);
                Assert.NotNull(vm.LastRestoreOutcome);
                Assert.True(vm.LastRestoreOutcome!.Succeeded);
                Assert.Equal(goodBytes, File.ReadAllBytes(dbPath));
                Assert.Equal(InnvtStartupStage.Workspace, vm.ActiveStartupStage);
                Assert.True(vm.IsWorkspaceVisible);

                // 3. DowngradeRequired hides Try Again & Restore from Backup -> shows ONLY calm Quit + Technical details
                using var vmDowngrade = new GodhaShellViewModel(
                    onboardingStateStore: completedStore,
                    backupLocationResolver: null,
                    currentAppVersion: "0.1.0",
                    localBackupFallbackRoot: backupRoot,
                    persistBackupsToDisk: false,
                    startupHealthCheck: () => new GodhaStartupStorageFailure(
                        Reason: InnvtStartupRecoveryReason.DowngradeRequired,
                        Diagnostics: "Database schema v99 is newer than max supported v2 in com.godha.app.",
                        ProfileDirectory: profileDir),
                    profileDirectoryForRecovery: profileDir);

                Assert.Equal(InnvtStartupStage.StartupRecovery, vmDowngrade.ActiveStartupStage);
                Assert.False(vmDowngrade.CanRetryStartupRecovery);
                Assert.False(vmDowngrade.CanRestoreFromBackup);

                var downgradeView = new MainShellView { DataContext = vmDowngrade };
                using (var dgBmp = HeadlessAvaloniaHarness.RenderRetina2xToPng(
                    downgradeView, 1280, 800, ThemeVariant.Dark, Path.Combine(outDir, "18-desktop-wave35-downgrade-protection-dark-2x.png")))
                {
                    Assert.Equal(2560, dgBmp.Width);
                    AssertNonBlankVisual(dgBmp, "Wave 36 Desktop Dark Downgrade Protection");
                }

                var dgHost = downgradeView.StartupRecoveryHostControl;
                var dgRetryBtn = dgHost.GetVisualDescendants().OfType<Button>().First(b => b.Name == "PART_RetryButton");
                var dgQuitBtn = dgHost.GetVisualDescendants().OfType<Button>().First(b => b.Name == "PART_QuitButton");
                var dgTitle = dgHost.GetVisualDescendants().OfType<TextBlock>().First(t => t.Name == "PART_ErrorTitle");
                Assert.False(dgRetryBtn.IsVisible);
                Assert.True(dgQuitBtn.IsVisible);
                Assert.Contains("Update Godha", dgTitle.Text ?? string.Empty, StringComparison.Ordinal);

                // 4. MigrationFailedRestored displays calm zero-data-loss copy with ZERO Archive buttons
                using var vmFailedRestored = new GodhaShellViewModel(
                    onboardingStateStore: completedStore,
                    backupLocationResolver: null,
                    currentAppVersion: "0.1.0",
                    localBackupFallbackRoot: backupRoot,
                    persistBackupsToDisk: false,
                    startupHealthCheck: () => new GodhaStartupStorageFailure(
                        Reason: InnvtStartupRecoveryReason.MigrationFailedRestored,
                        Diagnostics: "Database update failed; automatically restored pre-update snapshot.",
                        ProfileDirectory: profileDir),
                    profileDirectoryForRecovery: profileDir);

                var frView = new MainShellView { DataContext = vmFailedRestored };
                using (var frBmp = HeadlessAvaloniaHarness.RenderRetina2xToPng(
                    frView, 1280, 800, ThemeVariant.Dark, Path.Combine(outDir, "19-desktop-wave35-migration-failed-restored-dark-2x.png")))
                {
                    Assert.Equal(2560, frBmp.Width);
                    AssertNonBlankVisual(frBmp, "Wave 36 Desktop Dark Migration Failed Restored");
                }
                var frHost = frView.StartupRecoveryHostControl;
                var frTitle = frHost.GetVisualDescendants().OfType<TextBlock>().First(t => t.Name == "PART_ErrorTitle");
                Assert.Contains("data is safe", frTitle.Text ?? string.Empty, StringComparison.OrdinalIgnoreCase);
                Assert.DoesNotContain(frHost.GetVisualDescendants().OfType<Button>(), b =>
                    string.Equals(b.Name, "PART_ArchiveButton", StringComparison.Ordinal));
            });
        }
        finally
        {
            if (Directory.Exists(tempRoot))
                Directory.Delete(tempRoot, recursive: true);
        }
    }

    private static void AssertNotFluentBlue(IBrush? brush)
    {
        if (brush is ISolidColorBrush solid)
        {
            var c = solid.Color;
            var isFluentBlue = c.A > 180 && c.R < 50 && c.B > 170;
            Assert.False(isFluentBlue, $"Unexpected Avalonia Fluent checked blue #{c.A:X2}{c.R:X2}{c.G:X2}{c.B:X2}");
        }
    }

    private static void AssertValidDragStrip(Border dragStrip, string ownerLabel)
    {
        Assert.True(dragStrip.IsHitTestVisible, $"{ownerLabel} PART_WindowDragStrip must be hit-test visible.");
        Assert.True(dragStrip.Height >= 44d, $"{ownerLabel} PART_WindowDragStrip height must be >= 44px.");
        Assert.Equal(Brushes.Transparent, dragStrip.Background);
        if (OperatingSystem.IsMacOS())
        {
            Assert.True(dragStrip.Margin.Left >= 78d, $"{ownerLabel} PART_WindowDragStrip must clear 78px macOS traffic lights.");
        }
    }

    [Fact]
    public void Wave37_Draggable_Overlay_Chrome_Calm_Terms_Accordion_ZeroFluentBlue_And_FullTermsSheet_Pass_And_Render_2x()
    {
        var tempRoot = Path.Combine(Path.GetTempPath(), $"godha-wave37-ui-{Guid.NewGuid():N}");
        var stateDir = Path.Combine(tempRoot, "state");
        var backupRoot = Path.Combine(tempRoot, "backups");
        Directory.CreateDirectory(tempRoot);

        try
        {
            HeadlessAvaloniaHarness.RunOnUiThread(() =>
            {
                var outDir = ResolveArtifactsParityDir();

                foreach (var theme in new[] { ThemeVariant.Dark, ThemeVariant.Light })
                {
                    var store = new InMemoryGodhaOnboardingStateStore(InnvtOnboardingState.Empty);
                    using var vm = new GodhaShellViewModel(
                        onboardingStateStore: store,
                        backupLocationResolver: null,
                        currentAppVersion: "0.1.0",
                        localBackupFallbackRoot: backupRoot,
                        persistBackupsToDisk: false);

                    Assert.Equal(InnvtStartupStage.FirstTimeOnboarding, vm.ActiveStartupStage);

                    // Headless Test Tip: set IsReducedMotion at construction time BEFORE first Show()/layout.
                    var view = new MainShellView(isReducedMotion: true) { DataContext = vm };

                    if (Application.Current is not null)
                        Application.Current.RequestedThemeVariant = theme;

                    var window = new Window
                    {
                        Width = 1280,
                        Height = 800,
                        RequestedThemeVariant = theme,
                        Content = view,
                    };

                    try
                    {
                        window.Show();
                        Dispatcher.UIThread.RunJobs();
                        window.UpdateLayout();
                        Dispatcher.UIThread.RunJobs();

                        // 1. Draggable 44px PART_WindowDragStrip present on StartupGateHost & OnboardingHost
                        var gateStrip = view.StartupGateHostControl.GetVisualDescendants()
                            .OfType<Border>()
                            .First(b => b.Name == "PART_WindowDragStrip");
                        AssertValidDragStrip(gateStrip, "StartupGateHost");

                        var onboardingStrip = view.OnboardingFlowHost.GetVisualDescendants()
                            .OfType<Border>()
                            .First(b => b.Name == "PART_WindowDragStrip");
                        AssertValidDragStrip(onboardingStrip, "OnboardingFlowHost");

                        // 2. Google-style calm Terms & Privacy accordion expands without Fluent #0078D4 blue
                        var toggle = view.OnboardingFlowHost.GetVisualDescendants()
                            .OfType<ToggleButton>()
                            .First(t => t.Name == "PART_AgreementToggle");
                        var body = view.OnboardingFlowHost.GetVisualDescendants()
                            .OfType<Border>()
                            .First(b => b.Name == "PART_AgreementBody");
                        var fullTermsOverlay = view.OnboardingFlowHost.GetVisualDescendants()
                            .OfType<Grid>()
                            .First(g => g.Name == "PART_FullTermsOverlay");

                        Assert.False(body.IsVisible);
                        Assert.False(fullTermsOverlay.IsVisible);

                        toggle.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                        Dispatcher.UIThread.RunJobs();
                        window.UpdateLayout();

                        Assert.True(toggle.IsChecked);
                        Assert.True(body.IsVisible);

                        var toggleBorder = toggle.GetVisualDescendants()
                            .OfType<Border>()
                            .FirstOrDefault(b => b.Name == "PART_DisclosureToggleBorder");
                        Assert.NotNull(toggleBorder);
                        AssertNotFluentBlue(toggle.Background);
                        AssertNotFluentBlue(toggleBorder!.Background);

                        // All 4 structured plain-English InnvtTermsHighlight rows + rotated chevron rendered
                        for (var i = 0; i < 4; i++)
                        {
                            Assert.NotNull(view.OnboardingFlowHost.GetVisualDescendants()
                                .OfType<Grid>()
                                .FirstOrDefault(g => g.Name == $"PART_TermsHighlight_{i}"));
                        }

                        var chevron = view.OnboardingFlowHost.GetVisualDescendants()
                            .OfType<IconView>()
                            .First(i => i.Name == "PART_AgreementChevron");
                        var rot = Assert.IsType<RotateTransform>(chevron.RenderTransform);
                        Assert.Equal(180d, rot.Angle);

                        // 3. PART_ReadFullTermsButton -> frosted scrollable PART_FullTermsSheet with godha.innvt.in URL
                        var readMoreBtn = view.OnboardingFlowHost.GetVisualDescendants()
                            .OfType<Button>()
                            .First(b => b.Name == "PART_ReadFullTermsButton");
                        readMoreBtn.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                        Dispatcher.UIThread.RunJobs();
                        window.UpdateLayout();

                        Assert.True(view.OnboardingFlowHost.IsFullTermsOpen);
                        Assert.True(fullTermsOverlay.IsVisible);

                        var openUrlBtn = view.OnboardingFlowHost.GetVisualDescendants()
                            .OfType<Button>()
                            .First(b => b.Name == "PART_OpenFullTermsUrlButton");
                        Assert.True(openUrlBtn.IsVisible);

                        var docText = view.OnboardingFlowHost.GetVisualDescendants()
                            .OfType<TextBlock>()
                            .First(t => t.Name == "PART_FullTermsDocumentText");
                        Assert.Contains("https://godha.innvt.in/legal/terms", docText.Text ?? string.Empty, StringComparison.Ordinal);
                        Assert.Contains("Godha Connect", docText.Text ?? string.Empty, StringComparison.Ordinal);
                        Assert.DoesNotContain("Pre-Release Template", docText.Text ?? string.Empty, StringComparison.OrdinalIgnoreCase);

                        var closeBtn = view.OnboardingFlowHost.GetVisualDescendants()
                            .OfType<Button>()
                            .First(b => b.Name == "PART_CloseFullTermsButton");
                        closeBtn.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                        Dispatcher.UIThread.RunJobs();
                        window.UpdateLayout();
                        Assert.False(view.OnboardingFlowHost.IsFullTermsOpen);
                        Assert.False(fullTermsOverlay.IsVisible);

                        // 3b. Wave 37.1: post-Show() live IsReducedMotion toggle (true -> false -> true) MUST NOT throw InvalidOperationException
                        Assert.True(view.OnboardingFlowHost.IsReducedMotion);
                        view.OnboardingFlowHost.IsReducedMotion = false;
                        Dispatcher.UIThread.RunJobs();
                        window.UpdateLayout();
                        Assert.False(view.OnboardingFlowHost.IsReducedMotion);
                        AssertNotFluentBlue(toggle.Background);

                        view.OnboardingFlowHost.IsReducedMotion = true;
                        Dispatcher.UIThread.RunJobs();
                        window.UpdateLayout();
                        Assert.True(view.OnboardingFlowHost.IsReducedMotion);
                        AssertNotFluentBlue(toggle.Background);

                        // 4. Verify What's New, Recovery, TermsSettings, and BackupSettings overlays expose PART_WindowDragStrip
                        vm.CompleteOnboardingCommand.Execute(new InnvtOnboardingCompletionArgs(
                            InnvtBackupProvider.LocalOnly, null, InnvtBackupCadence.Daily, TermsAccepted: true));
                        vm.ReopenWhatsNewCommand.Execute(null);
                        Dispatcher.UIThread.RunJobs();
                        window.UpdateLayout();

                        view.WhatsNewDialogOverlay.IsReducedMotion = false;
                        Dispatcher.UIThread.RunJobs();
                        window.UpdateLayout();
                        view.WhatsNewDialogOverlay.IsReducedMotion = true;
                        Dispatcher.UIThread.RunJobs();
                        window.UpdateLayout();

                        var whatsNewStrip = view.WhatsNewDialogOverlay.GetVisualDescendants()
                            .OfType<Border>()
                            .First(b => b.Name == "PART_WindowDragStrip");
                        AssertValidDragStrip(whatsNewStrip, "WhatsNewDialog");
                        vm.DismissWhatsNewCommand.Execute(null);

                        vm.OpenTermsSettingsCommand.Execute(null);
                        Dispatcher.UIThread.RunJobs();
                        window.UpdateLayout();

                        view.SettingsTermsCardControl.IsReducedMotion = false;
                        Dispatcher.UIThread.RunJobs();
                        window.UpdateLayout();
                        view.SettingsTermsCardControl.IsReducedMotion = true;
                        Dispatcher.UIThread.RunJobs();
                        window.UpdateLayout();

                        var termsOverlayStrip = view.TermsSettingsOverlayHost.GetVisualDescendants()
                            .OfType<Border>()
                            .First(b => b.Name == "PART_WindowDragStrip");
                        AssertValidDragStrip(termsOverlayStrip, "TermsSettingsOverlay");

                        var settingsReadFullBtn = view.SettingsTermsCardControl.GetVisualDescendants()
                            .OfType<Button>()
                            .First(b => b.Name == "PART_ReadFullTermsButton");
                        settingsReadFullBtn.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                        Dispatcher.UIThread.RunJobs();
                        window.UpdateLayout();
                        Assert.True(vm.IsSettingsFullTermsOpen);
                        vm.CloseSettingsFullTermsCommand.Execute(null);
                        Assert.False(vm.IsSettingsFullTermsOpen);
                        vm.CloseTermsSettingsOverlayCommand.Execute(null);

                        vm.OpenBackupSettingsCommand.Execute(null);
                        Dispatcher.UIThread.RunJobs();
                        window.UpdateLayout();

                        var backupOverlayStrip = view.BackupSettingsOverlayHost.GetVisualDescendants()
                            .OfType<Border>()
                            .First(b => b.Name == "PART_WindowDragStrip");
                        AssertValidDragStrip(backupOverlayStrip, "BackupSettingsOverlay");
                        vm.CloseBackupSettingsOverlayCommand.Execute(null);
                    }
                    finally
                    {
                        window.Content = null;
                        window.Close();
                        Dispatcher.UIThread.RunJobs();
                    }
                }

                // 5. Verify StartupRecoveryHost PART_WindowDragStrip & calm technical details toggle (zero Fluent blue)
                var completedStore = InMemoryGodhaOnboardingStateStore.CreateCompleted();
                using var recoveryVm = new GodhaShellViewModel(
                    onboardingStateStore: completedStore,
                    backupLocationResolver: null,
                    currentAppVersion: "0.1.0",
                    localBackupFallbackRoot: backupRoot,
                    persistBackupsToDisk: false,
                    startupHealthCheck: () => new GodhaStartupStorageFailure(
                        Reason: InnvtStartupRecoveryReason.ProfileCorruptOrLocked,
                        Diagnostics: "Simulated locked storage check for Wave 37 drag-strip test",
                        ProfileDirectory: stateDir),
                    profileDirectoryForRecovery: stateDir);
                var recoveryView = new MainShellView(isReducedMotion: true) { DataContext = recoveryVm };
                var recWindow = new Window { Width = 1280, Height = 800, RequestedThemeVariant = ThemeVariant.Dark, Content = recoveryView };
                try
                {
                    recWindow.Show();
                    Dispatcher.UIThread.RunJobs();
                    recWindow.UpdateLayout();
                    var recStrip = recoveryView.StartupRecoveryHostControl.GetVisualDescendants()
                        .OfType<Border>()
                        .First(b => b.Name == "PART_WindowDragStrip");
                    AssertValidDragStrip(recStrip, "StartupRecoveryHost");

                    var techToggle = recoveryView.StartupRecoveryHostControl.GetVisualDescendants()
                        .OfType<ToggleButton>()
                        .First(t => t.Name == "PART_TechnicalDetailsToggle");
                    techToggle.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                    Dispatcher.UIThread.RunJobs();
                    var techBorder = techToggle.GetVisualDescendants()
                        .OfType<Border>()
                        .FirstOrDefault(b => b.Name == "PART_DisclosureToggleBorder");
                    Assert.NotNull(techBorder);
                    AssertNotFluentBlue(techBorder!.Background);
                }
                finally
                {
                    recWindow.Content = null;
                    recWindow.Close();
                    Dispatcher.UIThread.RunJobs();
                }

                // 6. Render Retina 2x Wave 37 visual parity PNGs (Dark & Light expanded Terms + Full Terms modal sheet)
                var renderStore = new InMemoryGodhaOnboardingStateStore(InnvtOnboardingState.Empty);
                using var renderVm = new GodhaShellViewModel(renderStore, null, "0.1.0", backupRoot, persistBackupsToDisk: false);
                var renderView = new MainShellView(isReducedMotion: true) { DataContext = renderVm };
                var welcomeStep = renderView.OnboardingFlowHost.GetLogicalDescendants()
                    .OfType<InnvtVisualWelcomeStep>()
                    .FirstOrDefault();
                if (welcomeStep is not null)
                    welcomeStep.IsAgreementExpanded = true;

                using (var darkTermsBmp = HeadlessAvaloniaHarness.RenderRetina2xToPng(
                    renderView, 1280, 800, ThemeVariant.Dark, Path.Combine(outDir, "20-desktop-wave37-onboarding-terms-expanded-dark-2x.png")))
                {
                    Assert.Equal(2560, darkTermsBmp.Width);
                    AssertNonBlankVisual(darkTermsBmp, "Wave 37 Desktop Dark Onboarding Terms Expanded");
                }

                using (var lightTermsBmp = HeadlessAvaloniaHarness.RenderRetina2xToPng(
                    renderView, 1280, 800, ThemeVariant.Light, Path.Combine(outDir, "21-desktop-wave37-onboarding-terms-expanded-light-2x.png")))
                {
                    Assert.Equal(2560, lightTermsBmp.Width);
                    AssertNonBlankVisual(lightTermsBmp, "Wave 37 Desktop Light Onboarding Terms Expanded");
                }

                renderView.OnboardingFlowHost.IsFullTermsOpen = true;
                using (var modalBmp = HeadlessAvaloniaHarness.RenderRetina2xToPng(
                    renderView, 1280, 800, ThemeVariant.Dark, Path.Combine(outDir, "22-desktop-wave37-full-terms-modal-dark-2x.png")))
                {
                    Assert.Equal(2560, modalBmp.Width);
                    AssertNonBlankVisual(modalBmp, "Wave 37 Desktop Dark Full Terms Modal Sheet");
                }
            });
        }
        finally
        {
            if (Directory.Exists(tempRoot))
                Directory.Delete(tempRoot, recursive: true);
        }
    }

    [Fact]
    public void Wave38_And_38_1_SplitBackFooter_LiveSettingsMigrationUi_ConflictSheet_And_TilingSafeMainWindow_Pass_And_Render_2x()
    {
        var tempRoot = Path.Combine(Path.GetTempPath(), $"godha-wave38-ui-{Guid.NewGuid():N}");
        var liveVault = Path.Combine(tempRoot, "LiveVault");
        var localBackupsRoot = Path.Combine(tempRoot, "LocalBackups");
        var stateDir = Path.Combine(tempRoot, "Onboarding");
        var fakeGDriveRoot = Path.Combine(tempRoot, "Library", "CloudStorage", "GoogleDrive-coach", "My Drive");
        Directory.CreateDirectory(liveVault);
        Directory.CreateDirectory(localBackupsRoot);
        Directory.CreateDirectory(stateDir);
        Directory.CreateDirectory(fakeGDriveRoot);

        try
        {
            const string testPassphrase = "godha-wave38-ui-passphrase-2027!";
            var probe = new StubBackupProbe(
                tempRoot,
                Path.Combine(tempRoot, "Library", "CloudStorage"),
                Path.Combine(tempRoot, "Library", "CloudStorage", "GoogleDrive-coach"),
                fakeGDriveRoot);
            var resolver = new InnvtBackupLocationResolver(probe);
            var localBackupsDir = resolver.ResolveBackupDirectory(
                InnvtBackupProvider.LocalOnly,
                GodhaOnboardingContentCatalog.AppFolderName,
                localBackupsRoot,
                null);
            var fakeGDriveGodha = resolver.ResolveBackupDirectory(
                InnvtBackupProvider.GoogleDrive,
                GodhaOnboardingContentCatalog.AppFolderName,
                localBackupsRoot,
                null);
            Directory.CreateDirectory(localBackupsDir);
            Directory.CreateDirectory(fakeGDriveGodha);

            // Seed real encrypted SQLCipher database in liveVault
            using (var seededVault = Godha.Infrastructure.Storage.GodhaVaultStore.OpenEncrypted(
                       Path.Combine(liveVault, Godha.Infrastructure.Storage.GodhaVaultBackupTransferAdapter.VaultDatabaseFileName),
                       testPassphrase))
            {
                seededVault.SetRecoveryMetadata("wave38_ui_test", "live-ok");
            }

            // Seed foreign-key encrypted backup at GoogleDrive destination to exercise Wave 38 3-way conflict sheet
            var foreignBytes = System.Text.Encoding.UTF8.GetBytes("foreign-godha-backup-payload");
            var foreignDbPath = Path.Combine(fakeGDriveGodha, Godha.Infrastructure.Storage.GodhaVaultBackupTransferAdapter.VaultDatabaseFileName);
            File.WriteAllBytes(foreignDbPath, foreignBytes);
            var foreignSha = Convert.ToHexStringLower(System.Security.Cryptography.SHA256.HashData(foreignBytes));
            var conflictManifest = new InnvtBackupArchiveManifest
            {
                AppId = "com.godha.app",
                AppVersion = "0.1.0",
                DatabaseSchemaVersion = GodhaDatabaseSchemaCatalog.CurrentSchemaVersion,
                KeyFingerprintSha256 = Godha.Infrastructure.Storage.GodhaVaultBackupTransferAdapter.ComputeKeyFingerprintSha256("other-device-key"),
                CreatedUtc = DateTimeOffset.UtcNow.AddHours(-3),
                Provider = InnvtBackupProvider.GoogleDrive,
                Cadence = InnvtBackupCadence.Daily,
                Files = [new InnvtBackupFileDigest(Godha.Infrastructure.Storage.GodhaVaultBackupTransferAdapter.VaultDatabaseFileName, foreignBytes.Length, foreignSha)],
            };
            File.WriteAllBytes(
                Path.Combine(fakeGDriveGodha, InnvtBackupArchiveManifest.FileName),
                System.Text.Json.JsonSerializer.SerializeToUtf8Bytes(
                    conflictManifest,
                    new System.Text.Json.JsonSerializerOptions { PropertyNamingPolicy = System.Text.Json.JsonNamingPolicy.CamelCase }));

            HeadlessAvaloniaHarness.RunOnUiThread(() =>
            {
                var outDir = ResolveArtifactsParityDir();

                // 1. Wave 38.1: MainWindow enforces tiling-safe MinWidth<=480, MinHeight<=480, CanResize=true, extended chrome
                using var tileVm = new GodhaShellViewModel();
                var mainWin = new MainWindow(tileVm);
                try
                {
                    Assert.True(mainWin.CanResize);
                    Assert.True(mainWin.MinWidth <= 480d, $"MainWindow.MinWidth {mainWin.MinWidth} exceeds tiling-safe 480px");
                    Assert.True(mainWin.MinHeight <= 480d, $"MainWindow.MinHeight {mainWin.MinHeight} exceeds tiling-safe 480px");
                    Assert.Equal(WindowDecorations.Full, mainWin.WindowDecorations);
                    Assert.True(mainWin.ExtendClientAreaToDecorationsHint);
                }
                finally
                {
                    mainWin.Close();
                    Dispatcher.UIThread.RunJobs();
                }

                // 2. Wave 38 Pillar A: Split ← Back Footer on Onboarding Step 2 (Backup) & Step 3 (Quick Start)
                var onboardingStore = new InMemoryGodhaOnboardingStateStore(InnvtOnboardingState.Empty);
                using var obVm = new GodhaShellViewModel(
                    onboardingStateStore: onboardingStore,
                    backupLocationResolver: resolver,
                    currentAppVersion: "0.1.0",
                    localBackupFallbackRoot: localBackupsRoot,
                    persistBackupsToDisk: false,
                    liveVaultDirectory: liveVault,
                    migrationStateDirectory: stateDir,
                    vaultKeyPassphrase: testPassphrase);

                var obView = new MainShellView(isReducedMotion: true) { DataContext = obVm };
                obView.OnboardingFlowHost.CurrentStep = InnvtOnboardingStep.Backup;

                var obWin = new Window { Width = 1280, Height = 800, RequestedThemeVariant = ThemeVariant.Dark, Content = obView };
                try
                {
                    obWin.Show();
                    Dispatcher.UIThread.RunJobs();
                    obWin.UpdateLayout();

                    var backBtn = obView.OnboardingFlowHost.GetVisualDescendants().OfType<Button>().First(b => b.Name == "PART_BackupBackButton");
                    var backIcon = backBtn.GetVisualDescendants().OfType<IconView>().First(i => i.Name == "PART_BackupBackButton_Icon");
                    var setupLaterBtn = obView.OnboardingFlowHost.GetVisualDescendants().OfType<Button>().First(b => b.Name == "PART_SetupLaterButton");
                    var continueBtn = obView.OnboardingFlowHost.GetVisualDescendants().OfType<Button>().First(b => b.Name == "PART_BackupContinueButton");

                    Assert.Equal("chevron-left", backIcon.IconId);
                    Assert.True(backBtn.Bounds.Width >= 96d, $"Step 2 Back button too narrow: {backBtn.Bounds.Width:F1}");
                    Assert.True(backBtn.Bounds.Height >= 40d, $"Step 2 Back button too short: {backBtn.Bounds.Height:F1}");
                    AssertNotFluentBlue(backBtn.Background);

                    var backPos = backBtn.TranslatePoint(new Point(0, 0), obView.OnboardingFlowHost);
                    var laterPos = setupLaterBtn.TranslatePoint(new Point(0, 0), obView.OnboardingFlowHost);
                    var contPos = continueBtn.TranslatePoint(new Point(0, 0), obView.OnboardingFlowHost);
                    Assert.True(backPos!.Value.X < laterPos!.Value.X && laterPos.Value.X < contPos!.Value.X);

                    // Post-Show live IsReducedMotion toggle preserves single ControlTheme
                    var initialBackTheme = backBtn.Theme;
                    obView.OnboardingFlowHost.IsReducedMotion = false;
                    Dispatcher.UIThread.RunJobs();
                    Assert.Same(initialBackTheme, backBtn.Theme);
                    obView.OnboardingFlowHost.IsReducedMotion = true;
                    Dispatcher.UIThread.RunJobs();
                    Assert.Same(initialBackTheme, backBtn.Theme);

                    // Advance to Step 3 Quick Start -> verify split ← Back / Finish footer
                    continueBtn.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                    Dispatcher.UIThread.RunJobs();
                    obWin.UpdateLayout();
                    Assert.Equal(InnvtOnboardingStep.ProductQuickStart, obView.OnboardingFlowHost.CurrentStep);
                    var qBack = obView.OnboardingFlowHost.GetVisualDescendants().OfType<Button>().First(b => b.Name == "PART_QuickStartBackButton");
                    Assert.Equal("chevron-left", qBack.GetVisualDescendants().OfType<IconView>().First(i => i.Name == "PART_QuickStartBackButton_Icon").IconId);
                    Assert.True(qBack.Bounds.Width >= 96d);
                }
                finally
                {
                    obWin.Content = null;
                    obWin.Close();
                    Dispatcher.UIThread.RunJobs();
                }

                obView.OnboardingFlowHost.CurrentStep = InnvtOnboardingStep.Backup;
                using (var step2Bmp = HeadlessAvaloniaHarness.RenderRetina2xToPng(
                    obView, 1280, 800, ThemeVariant.Dark, Path.Combine(outDir, "23-desktop-wave38-onboarding-step2-split-back-footer-dark-2x.png")))
                {
                    Assert.Equal(2560, step2Bmp.Width);
                    AssertNonBlankVisual(step2Bmp, "Wave 38 Onboarding Step 2 Split Back Footer");
                }

                // 3. Wave 38 Pillar B: Live Settings Backup Destination Switching + Conflict Sheet + TitleBar Drag Strip
                var completedStore = new InnvtOnboardingStateStore(stateDir);
                completedStore.Save(new InnvtOnboardingState
                {
                    SchemaVersion = InnvtOnboardingState.CurrentSchemaVersion,
                    OnboardingCompleted = true,
                    TermsAcceptedVersion = GodhaOnboardingContentCatalog.CurrentTermsVersion,
                    TermsAcceptedUtc = DateTimeOffset.UtcNow,
                    LastSeenAppVersion = "0.1.0",
                    BackupProvider = InnvtBackupProvider.LocalOnly,
                    BackupCadence = InnvtBackupCadence.Daily,
                });

                using var settingsVm = new GodhaShellViewModel(
                    onboardingStateStore: completedStore,
                    backupLocationResolver: resolver,
                    currentAppVersion: "0.1.0",
                    localBackupFallbackRoot: localBackupsRoot,
                    persistBackupsToDisk: true,
                    liveVaultDirectory: liveVault,
                    migrationStateDirectory: stateDir,
                    vaultKeyPassphrase: testPassphrase);

                Assert.NotNull(settingsVm.LastBackupRecoveryReport);
                settingsVm.OpenBackupSettingsCommand.Execute(null);
                Assert.True(settingsVm.IsBackupSettingsOverlayVisible);

                var settingsView = new MainShellView(isReducedMotion: true) { DataContext = settingsVm };
                var backupHost = settingsView.SettingsBackupDestinationHost;
                backupHost.IsDestinationPickerOpen = true;
                backupHost.PendingProvider = InnvtBackupProvider.GoogleDrive;

                using (var pickerBmp = HeadlessAvaloniaHarness.RenderRetina2xToPng(
                    settingsView, 1280, 800, ThemeVariant.Dark, Path.Combine(outDir, "24-desktop-wave38-settings-backup-picker-dark-2x.png")))
                {
                    Assert.Equal(2560, pickerBmp.Width);
                    AssertNonBlankVisual(pickerBmp, "Wave 38 Settings Backup Destination Picker");
                }

                // Verify public InnvtOverlayDragHelper TitleBar role on Settings overlays
                var sWin = new Window { Width = 1280, Height = 800, RequestedThemeVariant = ThemeVariant.Dark, Content = settingsView };
                try
                {
                    sWin.Show();
                    Dispatcher.UIThread.RunJobs();
                    sWin.UpdateLayout();

                    var backupStrip = settingsView.BackupSettingsOverlayHost.GetVisualDescendants()
                        .OfType<Border>()
                        .First(b => b.Name == "PART_WindowDragStrip");
                    AssertValidDragStrip(backupStrip, "BackupSettingsOverlay");
                    Assert.Equal(WindowDecorationsElementRole.TitleBar, WindowDecorationProperties.GetElementRole(backupStrip));
                    Assert.False(InnvtOverlayDragHelper.IsFromInteractiveDescendant(backupStrip));
                    var settingsCloseBtn = settingsView.BackupSettingsOverlayHost.GetVisualDescendants()
                        .OfType<Button>()
                        .First();
                    Assert.True(InnvtOverlayDragHelper.IsFromInteractiveDescendant(settingsCloseBtn));

                    // Trigger live migration -> hits foreign-key TargetBackupConflict -> opens ConflictResolution sheet
                    var migReq = settingsVm.BuildBackupMigrationRequest(new InnvtBackupDestinationChangeRequestedArgs(
                        InnvtBackupProvider.GoogleDrive,
                        null,
                        InnvtBackupCadence.Daily,
                        InnvtBackupOldDestinationDisposition.RemoveAfterVerifiedCommit)) with
                    {
                        FreeSpaceSafetyBufferBytes = 1024,
                    };

                    var conflictResult = AwaitOnUiThread(
                        backupHost.RunMigrationAsync(settingsVm.BackupMigrationCoordinator, migReq));
                    Dispatcher.UIThread.RunJobs();
                    sWin.UpdateLayout();

                    Assert.Equal(InnvtBackupMigrationStatus.TargetBackupConflict, conflictResult.Status);
                    Assert.True(backupHost.MigrationSheet.IsOpen);
                    Assert.Equal(InnvtBackupMigrationSheetMode.ConflictResolution, backupHost.MigrationSheet.Mode);
                    Assert.False(backupHost.MigrationSheet.GetVisualDescendants().OfType<Button>().First(b => b.Name == "PART_ConflictRestoreButton").IsEnabled);

                    // Live IsReducedMotion toggle post-Show on SettingsBackupDestinationView
                    var changeBtn = backupHost.GetVisualDescendants().OfType<Button>().First(b => b.Name == "PART_ChangeDestinationButton");
                    var changeTheme = changeBtn.Theme;
                    backupHost.IsReducedMotion = false;
                    Dispatcher.UIThread.RunJobs();
                    Assert.Same(changeTheme, changeBtn.Theme);
                    backupHost.IsReducedMotion = true;
                    Dispatcher.UIThread.RunJobs();
                    Assert.Same(changeTheme, changeBtn.Theme);
                }
                finally
                {
                    sWin.Content = null;
                    sWin.Close();
                    Dispatcher.UIThread.RunJobs();
                }

                // Render Conflict Sheet at Retina 2x
                using (var conflictBmp = HeadlessAvaloniaHarness.RenderRetina2xToPng(
                    settingsView, 1280, 800, ThemeVariant.Dark, Path.Combine(outDir, "25-desktop-wave38-settings-backup-conflict-modal-dark-2x.png")))
                {
                    Assert.Equal(2560, conflictBmp.Width);
                    AssertNonBlankVisual(conflictBmp, "Wave 38 Settings Backup Conflict Modal");
                }

                // Resolve conflict with OverwriteTargetWithCurrent -> commits encrypted SQLCipher backup to GoogleDrive & updates VM
                var overwriteReq = settingsVm.BuildBackupMigrationRequest(
                    new InnvtBackupDestinationChangeRequestedArgs(
                        InnvtBackupProvider.GoogleDrive,
                        null,
                        InnvtBackupCadence.Daily,
                        InnvtBackupOldDestinationDisposition.RemoveAfterVerifiedCommit),
                    InnvtBackupTargetConflictResolution.OverwriteTargetWithCurrent) with
                {
                    FreeSpaceSafetyBufferBytes = 1024,
                };
                var finalRes = AwaitOnUiThread(
                    backupHost.RunMigrationAsync(settingsVm.BackupMigrationCoordinator, overwriteReq));
                settingsVm.ApplyBackupMigrationResult(finalRes);

                Assert.Equal(InnvtBackupMigrationStatus.Succeeded, finalRes.Status);
                Assert.Equal(InnvtBackupProvider.GoogleDrive, settingsVm.SelectedBackupProvider);
                Assert.Equal(InnvtBackupProvider.GoogleDrive, backupHost.ActiveProvider);
                Assert.True(File.Exists(Path.Combine(fakeGDriveGodha, Godha.Infrastructure.Storage.GodhaVaultBackupTransferAdapter.VaultDatabaseFileName)));
                Assert.True(File.Exists(Path.Combine(fakeGDriveGodha, InnvtBackupArchiveManifest.FileName)));
            });
        }
        finally
        {
            if (Directory.Exists(tempRoot))
                Directory.Delete(tempRoot, recursive: true);
        }
    }

    private static T AwaitOnUiThread<T>(Task<T> task, int timeoutMs = 15_000)
    {
        var sw = Stopwatch.StartNew();
        while (!task.IsCompleted)
        {
            Dispatcher.UIThread.RunJobs();
            if (task.IsCompleted)
                break;
            if (sw.ElapsedMilliseconds > timeoutMs)
                throw new TimeoutException($"UI-thread async task did not complete within {timeoutMs}ms.");
            Thread.Sleep(5);
        }

        return task.GetAwaiter().GetResult();
    }
}
