// SPDX-License-Identifier: MIT
// Copyright 2026 Godha / Innvt contributors.

using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Styling;
using Godha.Core.Domain;
using Godha.Core.Services;
using Godha.Infrastructure.AI;
using Godha.Infrastructure.Storage;
using Godha.UI;
using Godha.UI.ViewModels;
using Innvt.Framework.Abstractions.Lifecycle;
using Innvt.Framework.Abstractions.Security;
using Innvt.Framework.Avalonia.Desktop;
using Innvt.Framework.Core.Lifecycle;
using Innvt.Framework.Profile.Desktop.Security;
using Microsoft.Data.Sqlite;

namespace Godha.Desktop;

internal static class Program
{
    [STAThread]
    public static int Main(string[] args)
    {
        if (args.Length > 0 && string.Equals(args[0], "--cold-launch-smoke", StringComparison.Ordinal))
        {
            return RunColdLaunchSmoke();
        }

        if (args.Length > 0 && string.Equals(args[0], "--export-folium-vc-fixture", StringComparison.Ordinal))
        {
            var outDir = args.Length > 1 && !string.IsNullOrWhiteSpace(args[1])
                ? args[1]
                : Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "folium-interop"));
            return RunExportFoliumVcFixture(outDir);
        }

        var drainCoordinator = new DesktopShutdownDrainCoordinator(DesktopShutdownDrainCoordinator.DefaultDrainBudget);
        return InnvtDesktopBootstrap.StartDesktopLifetime<GodhaDesktopApp>(
            GodhaDesktopApp.AppIdentity,
            args,
            onLifetimeCreated: (_, coordinator) => GodhaDesktopApp.AttachLifecycleCoordinator(coordinator),
            drainCoordinator: drainCoordinator,
            options: GodhaDesktopApp.BootstrapOptions);
    }

    private static int RunExportFoliumVcFixture(string outputDirectory)
    {
        var bundle = FoliumCredentialBridgeService.ExportPuliyanmakkalFoliumInteropFixtureBundle(outputDirectory);
        Console.WriteLine(
            $"FOLIUM_VC_FIXTURE_EXPORT_OK: code={bundle.CertificateCode} suite={bundle.Cryptosuite} pqcSuite={bundle.PqcCryptosuite} context={bundle.CompositeContext} issuer={bundle.IssuerDidWeb} sha256={bundle.CanonicalPayloadSha256Hex} dir={bundle.OutputDirectory}");
        return 0;
    }

    private static int RunColdLaunchSmoke()
    {
        GodhaSqlCipherRuntime.EnsureInitialized();
        var tempProfile = Path.Combine(Path.GetTempPath(), $"godha-smoke-{Guid.NewGuid():N}");
        Directory.CreateDirectory(tempProfile);
        try
        {
            // 1. Verify encrypted SQLCipher 4.19.0 vault + IMMUTABLE_SCORE_LEDGER triggers + wrong-passphrase rejection
            var pack = new SportRulePackRegistry().GetIssf10mPack();
            var engine = GodhaSampleArenaData.CreateSampleLiveChampionshipEngine(pack);
            var dbPath = Path.Combine(tempProfile, "godha-smoke-vault.db");
            var triggerBlockedUpdate = false;
            var triggerBlockedDelete = false;
            var wrongPassphraseRejected = false;

            using (var vault = GodhaVaultStore.OpenEncrypted(dbPath, "godha-smoke-passphrase-2026!"))
            {
                if (vault.SchemaVersion != GodhaDatabaseSchemaCatalog.CurrentSchemaVersion ||
                    !vault.LastMigrationReport.IntegrityCheckPassed)
                {
                    Console.Error.WriteLine($"COLD_LAUNCH_SMOKE_FAILED: schemaVersion={vault.SchemaVersion} integrity={vault.LastMigrationReport.IntegrityCheckPassed}");
                    return 1;
                }
                vault.AppendScoreEvent(engine.Events[0]);
                vault.AppendScoreEvent(engine.Events[1]);
                if (!vault.VerifyPersistedMatchLedger(GodhaSampleArenaData.SampleMatchId).IsIntact)
                {
                    Console.Error.WriteLine("COLD_LAUNCH_SMOKE_FAILED: persisted SQLCipher score ledger chain verification failed.");
                    return 1;
                }

                try
                {
                    vault.ExecuteRawSqlForIntegrityTest("UPDATE score_events_ledger SET score_tenths = 100 WHERE sequence_number = 1;");
                }
                catch (SqliteException ex) when (ex.Message.Contains("IMMUTABLE_SCORE_LEDGER", StringComparison.Ordinal))
                {
                    triggerBlockedUpdate = true;
                }

                try
                {
                    vault.ExecuteRawSqlForIntegrityTest("DELETE FROM score_events_ledger WHERE sequence_number = 1;");
                }
                catch (SqliteException ex) when (ex.Message.Contains("IMMUTABLE_SCORE_LEDGER", StringComparison.Ordinal))
                {
                    triggerBlockedDelete = true;
                }
            }

            try
            {
                using var bad = GodhaVaultStore.OpenEncrypted(dbPath, "wrong-smoke-passphrase");
            }
            catch (SqliteException)
            {
                wrongPassphraseRejected = true;
            }

            if (!triggerBlockedUpdate || !triggerBlockedDelete || !wrongPassphraseRejected)
            {
                Console.Error.WriteLine(
                    $"COLD_LAUNCH_SMOKE_FAILED: sqlcipherTriggers=({triggerBlockedUpdate},{triggerBlockedDelete}) wrongPassphraseRejected={wrongPassphraseRejected}");
                return 1;
            }

            // 2. Verify live fixed-point 10.9 ratification + Folium W3C VC 2.0 offline cryptographic verification
            engine.ResolveProtest("P-04", uphold: false, "JURY-KER-014", "Smoke check EST confirmation");
            engine.AddOfficerSignature(new OfficerSignature("ChiefRangeOfficer", "CRO-IN-209", "Subedar Harpreet Singh", "key-cro-01", "a1b2c3", DateTimeOffset.UtcNow));
            engine.AddOfficerSignature(new OfficerSignature("RtsJuryChair", "JURY-KER-014", "Dr. Arvind Kulkarni", "key-jury-02", "d4e5f6", DateTimeOffset.UtcNow));
            var manifest = engine.RatifyMatch(
                GodhaSampleArenaData.SampleMatchId,
                GodhaSampleArenaData.SampleChampionshipName,
                "10m Air Rifle Junior",
                GodhaSampleArenaData.SampleVenue);
            var standings = engine.ComputeQualificationStandings(GodhaSampleArenaData.SampleRoster());
            var winner = standings[0];
            var vcExport = FoliumCredentialBridgeService.ExportVerifiedAchievement(manifest, winner, 2528, "GOLD", "did:folium:ananya-ker-1042");
            var vcVerified = vcExport.Succeeded && vcExport.CredentialJson is not null && FoliumCredentialBridgeService.VerifyExportedCredentialOffline(vcExport.CredentialJson);
            var vcTamperRejected = vcExport.CredentialJson is not null &&
                !FoliumCredentialBridgeService.VerifyExportedCredentialOffline(vcExport.CredentialJson.Replace("631.4", "639.9", StringComparison.Ordinal));
            if (!vcVerified || !vcTamperRejected || winner.TotalDisplay != "631.4")
            {
                Console.Error.WriteLine($"COLD_LAUNCH_SMOKE_FAILED: total={winner.TotalDisplay} vcVerified={vcVerified} vcTamperRejected={vcTamperRejected}");
                return 1;
            }

            // 3. Verify live libava_mobile_ffi + live native Rust ava_memkernel_* U > T > A + Wave 4C Stage2ModelsCount == 6
            using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(15));
            var orchestrator = GodhaAvaOrchestrator.OpenAsync(
                profileRootDirectory: Path.Combine(tempProfile, "ava-profile"),
                initialPack: pack,
                allowStagedNativeOpen: true,
                stagedBaseDirectory: AppContext.BaseDirectory,
                ct: cts.Token).GetAwaiter().GetResult();
            try
            {
                var status = orchestrator.GetRuntimeStatusAsync(cts.Token).GetAwaiter().GetResult();
                var avail = orchestrator.GetAvailabilityAsync(cts.Token).GetAwaiter().GetResult();

                const string scoreKey = "smoke.state-68th.KER-1042.score";
                var toolWrite = orchestrator.MemKernel.RecordRatifiedMatchScoreAsync(scoreKey, "631.4 (48x) GOLD", "smoke:dual-key", cts.Token).GetAwaiter().GetResult();
                var attackWrite = orchestrator.MemKernel.RecordProvisionalCoachingNoteAsync(scoreKey, "Tamper 635.0", "smoke-assistant", cts.Token).GetAwaiter().GetResult();
                var trustEnforced = toolWrite.Accepted && !attackWrite.Accepted && string.Equals(attackWrite.RefusalCode, "trust_ring_violation", StringComparison.Ordinal);

                var vm = new GodhaShellViewModel();
                if (!status.IsNativeAvaReady ||
                    !status.IsMemKernelNativeActive ||
                    !status.IsOfflineOnlyDefault ||
                    !trustEnforced ||
                    avail.Stage2ModelsCount != 6 ||
                    avail.TotalCatalogModels < 6)
                {
                    Console.Error.WriteLine(
                        $"COLD_LAUNCH_SMOKE_FAILED: nativeAva={status.IsNativeAvaReady} memKernelNative={status.IsMemKernelNativeActive} trustEnforced={trustEnforced} refusal={attackWrite.RefusalCode} stage2={avail.Stage2ModelsCount} total={avail.TotalCatalogModels} offlineOnly={status.IsOfflineOnlyDefault}");
                    return 1;
                }

                Console.WriteLine(
                    $"COLD_LAUNCH_SMOKE_OK: sqlcipher={GodhaSqlCipherRuntime.LoadedSqliteVersion} immutableTriggers=True nativeAva={status.IsNativeAvaReady} memKernelNative={status.IsMemKernelNativeActive} memKernelRefusal={attackWrite.RefusalCode} stage2={avail.Stage2ModelsCount} liveCatalog={avail.TotalCatalogModels} escoresTop={winner.TotalDisplay} foliumVcVerified={vcVerified} languages={vm.AvailableLanguages.Count} offlineOnly={status.IsOfflineOnlyDefault}");
                return 0;
            }
            finally
            {
                orchestrator.DisposeAsync().AsTask().GetAwaiter().GetResult();
            }
        }
        finally
        {
            if (Directory.Exists(tempProfile))
                Directory.Delete(tempProfile, recursive: true);
        }
    }

    public static AppBuilder BuildAvaloniaApp() =>
        InnvtDesktopBootstrap.Build<GodhaDesktopApp>(
            GodhaDesktopApp.AppIdentity,
            options: GodhaDesktopApp.BootstrapOptions);
}

public sealed class GodhaDesktopApp : Application
{
    public static readonly InnvtAppIdentity AppIdentity = new("godha", "Godha", "com.godha.app");

    public static readonly InnvtDesktopBootstrapOptions BootstrapOptions = new(
        UseInterFont: true,
        ShowInDockOnMacOs: true,
        EnableTraceLogging: true,
        ShutdownMode: ShutdownMode.OnMainWindowClose);

    private static InnvtDesktopLifecycleCoordinator? _activeLifecycleCoordinator;
    private GodhaShellViewModel? _shellViewModel;
    private IDisposable? _shutdownParticipantRegistration;

    public GodhaDesktopApp()
    {
        Name = "Godha";
    }

    /// <summary>
    /// Creates Godha's shared Wave 35 desktop <see cref="IInnvtSecureStorageController"/> backed by
    /// <see cref="InnvtSecureStorage.Create"/> (which automatically wraps OS key custody with
    /// <c>CustodyUpgradeMasterKeyProvider</c> for seamless <c>ad-hoc -> Team-ID signed</c> upgrades).
    /// </summary>
    public static IInnvtSecureStorageController CreateSecureStorage(
        string? vaultDirectory = null,
        IMasterKeyProvider? overrideMasterKeyProvider = null)
    {
        var resolvedDir = string.IsNullOrWhiteSpace(vaultDirectory)
            ? Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData) is { Length: > 0 } localApp
                    ? localApp
                    : Path.GetTempPath(),
                "Godha",
                "Security")
            : Path.GetFullPath(vaultDirectory);

        return InnvtSecureStorage.Create(
            new InnvtSecureStorageOptions(
                AppIdentity: AppIdentity,
                VaultDirectory: resolvedDir,
                MasterKeyAccount: GodhaKeyCustodyCoordinator.DefaultMasterKeyAccountName,
                AllowPosixFallbackWhenDesktopKeyringUnavailable: true),
            overrideMasterKeyProvider: overrideMasterKeyProvider);
    }

    internal static void AttachLifecycleCoordinator(InnvtDesktopLifecycleCoordinator coordinator) =>
        _activeLifecycleCoordinator = coordinator;

    public override void Initialize()
    {
        Name = "Godha";
        InnvtDesktopBootstrap.ConfigureApplicationIdentity(this, AppIdentity);
        RequestedThemeVariant = ThemeVariant.Dark;
        GodhaApp.ApplySharedTheme(this);
    }

    public override void OnFrameworkInitializationCompleted()
    {
        if (ApplicationLifetime is IClassicDesktopStyleApplicationLifetime desktop)
        {
            desktop.ShutdownMode = ShutdownMode.OnMainWindowClose;
            _shellViewModel = GodhaShellViewModel.CreateForLiveApp();
            var window = new MainWindow(_shellViewModel);
            desktop.MainWindow = window;

            var coordinator = _activeLifecycleCoordinator;
            if (coordinator is not null)
            {
                _shutdownParticipantRegistration = coordinator.DrainCoordinator.RegisterParticipant(
                    "godha-shell-viewmodel",
                    ct => _shellViewModel.DrainForShutdownAsync(ct));
                coordinator.AttachWindow(window);
            }
            else
            {
                desktop.ShutdownRequested += (_, _) => _shellViewModel?.Dispose();
            }

            window.Closed += (_, _) =>
            {
                _shutdownParticipantRegistration?.Dispose();
                _shutdownParticipantRegistration = null;
            };
        }
        base.OnFrameworkInitializationCompleted();
    }
}
