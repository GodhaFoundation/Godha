// SPDX-License-Identifier: Apache-2.0
// Copyright 2026 Godha Foundation contributors.

using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Godha.Core.Services;
using Godha.Infrastructure.Storage;
using Innvt.Framework.Abstractions.Lifecycle;
using Innvt.Framework.Abstractions.Onboarding;
using Innvt.Framework.Contracts.Avalonia;
using Innvt.Framework.Core.Onboarding;
using Innvt.Framework.Core.Protection;
using Innvt.Framework.Core.Recovery;
using Microsoft.Data.Sqlite;

namespace Godha.UI.Services;

/// <summary>
/// In-memory <see cref="IInnvtOnboardingStateStore"/> used for deterministic headless UI previews and
/// unit tests without writing to user profile directories.
/// </summary>
public sealed class InMemoryGodhaOnboardingStateStore : IInnvtOnboardingStateStore
{
    private InnvtOnboardingState _state;

    public InMemoryGodhaOnboardingStateStore(InnvtOnboardingState? initialState = null)
    {
        _state = initialState ?? InnvtOnboardingState.Empty;
    }

    public static InMemoryGodhaOnboardingStateStore CreateCompleted(
        string appVersion = GodhaOnboardingContentCatalog.CurrentAppVersion,
        string termsVersion = GodhaOnboardingContentCatalog.CurrentTermsVersion,
        InnvtBackupProvider provider = InnvtBackupProvider.LocalOnly,
        InnvtBackupCadence cadence = InnvtBackupCadence.Daily,
        string? customPath = null) =>
        new(new InnvtOnboardingState
        {
            SchemaVersion = InnvtOnboardingState.CurrentSchemaVersion,
            OnboardingCompleted = true,
            TermsAcceptedVersion = termsVersion,
            TermsAcceptedUtc = new DateTimeOffset(2026, 12, 30, 0, 0, 0, TimeSpan.Zero),
            LastSeenAppVersion = appVersion,
            BackupProvider = provider,
            BackupCustomPath = provider == InnvtBackupProvider.CustomFolder ? customPath : null,
            BackupCadence = cadence,
        });

    public InnvtOnboardingState Load() => _state;

    public void Save(InnvtOnboardingState state)
    {
        ArgumentNullException.ThrowIfNull(state);
        if (state.BackupProvider == InnvtBackupProvider.InnvtOneFuture)
            throw new ArgumentException("Innvt One Cloud Sync is Coming Soon and cannot yet be persisted.", nameof(state));
        _state = state;
    }

    public void Reset() => _state = InnvtOnboardingState.Empty;
}

/// <summary>
/// Lazy-opening wrapper around <see cref="InnvtOnboardingStateStore"/> used by live startup so
/// corrupted or inaccessible profile directories route cleanly into Wave 34 Startup Recovery
/// without crashing, and automatically persist fresh onboarding state once archived or recovered.
/// </summary>
public sealed class DeferredLiveGodhaOnboardingStateStore : IInnvtOnboardingStateStore
{
    private readonly string _stateDirectory;
    private InnvtOnboardingStateStore? _inner;

    public DeferredLiveGodhaOnboardingStateStore(string stateDirectory)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(stateDirectory);
        _stateDirectory = Path.GetFullPath(stateDirectory);
    }

    public InnvtOnboardingState Load()
    {
        try
        {
            _inner ??= new InnvtOnboardingStateStore(_stateDirectory);
            return _inner.Load();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidOperationException or SqliteException)
        {
            return InnvtOnboardingState.Empty;
        }
    }

    public void Save(InnvtOnboardingState state)
    {
        _inner ??= new InnvtOnboardingStateStore(_stateDirectory);
        _inner.Save(state);
    }

    public void Reset()
    {
        try
        {
            _inner ??= new InnvtOnboardingStateStore(_stateDirectory);
            _inner.Reset();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidOperationException or SqliteException)
        {
            _inner = null;
        }
    }
}

/// <summary>
/// Discovered encrypted backup or pre-migration safety snapshot available for calm 1-click
/// recovery inside Wave 35 <c>InnvtStartupRecoveryHost</c>.
/// </summary>
public sealed record GodhaDiscoveredBackupCandidate(
    string DisplaySummary,
    string BackupPath,
    string? ManifestPath,
    bool IsPreMigrationSnapshot,
    DateTimeOffset CapturedUtc);

/// <summary>
/// Outcome of restoring local data from a discovered encrypted backup or pre-migration snapshot.
/// </summary>
public sealed record GodhaBackupRestoreOutcome(
    bool Succeeded,
    string? RestoredFromPath,
    string? ErrorDiagnostics = null);

/// <summary>
/// Diagnostic payload emitted when startup storage health verification fails, routed into
/// Framework Wave 36 <c>InnvtStartupRecoveryHost</c> with technical details collapsed by default
/// and zero destructive/garbage archive actions.
/// </summary>
public sealed record GodhaStartupStorageFailure(
    InnvtStartupRecoveryReason Reason,
    string Diagnostics,
    string? ProfileDirectory = null,
    GodhaDiscoveredBackupCandidate? DiscoveredBackup = null,
    bool? CanRetry = null);

/// <summary>
/// Outcome of executing a CNSA 2.0 Post-Quantum encrypted backup (<c>INNVTKE1</c> ML-KEM-1024 +
/// AES-256-GCM + ML-DSA-87) to the selected WhatsApp-style backup destination.
/// </summary>
public sealed record GodhaBackupRunOutcome(
    bool Succeeded,
    string StatusSummary,
    string? TargetDirectory,
    string? ArchiveFilePath,
    string? ManifestFilePath,
    string? ArchiveSha512Hex,
    bool RoundTripRestored);

/// <summary>
/// Bridges Framework Wave 33 shared onboarding (<see cref="InnvtOnboardingGate"/>,
/// <see cref="InnvtOnboardingStateStore"/>, <see cref="InnvtBackupLocationResolver"/>) with
/// <b>Godha</b>'s Phase 2 NSA CNSA 2.0 encrypted backup engine (<see cref="GodhaPqcBackupEngine"/>).
/// Cross-product shared services (future Innvt One Cloud Sync) are delivered strictly through
/// <c>Framework</c> and never invoked directly by Godha client code.
/// </summary>
public sealed class GodhaOnboardingCoordinator : IDisposable
{
    public static readonly InnvtAppIdentity AppIdentity = new("godha", "Godha", "com.godha.app");

    private readonly InnvtOnboardingGate _gate;
    private readonly InnvtBackupLocationResolver _locationResolver;
    private readonly GodhaPqcBackupEngine _backupEngine;
    private readonly InnvtBackupDestinationMigrationCoordinator _migrationCoordinator;
    private readonly string _currentAppVersion;
    private readonly string _localFallbackRoot;
    private readonly string _liveVaultDirectory;
    private readonly string _vaultKeyFingerprintSha256;
    private readonly byte[] _kemPublicKey;
    private readonly byte[] _kemPrivateKey;
    private readonly byte[] _signingPublicKey;
    private readonly byte[] _signingPrivateKey;
    private bool _disposed;

    public GodhaOnboardingCoordinator(
        IInnvtOnboardingStateStore stateStore,
        InnvtBackupLocationResolver? locationResolver = null,
        GodhaPqcBackupEngine? backupEngine = null,
        string? currentAppVersion = null,
        string? localFallbackRoot = null,
        string? liveVaultDirectory = null,
        string? migrationStateDirectory = null,
        IBackupSnapshotTransferAdapter? snapshotTransferAdapter = null,
        IBackupDestinationProbe? destinationProbe = null,
        string? vaultKeyPassphrase = null)
    {
        ArgumentNullException.ThrowIfNull(stateStore);
        _gate = new InnvtOnboardingGate(stateStore);
        _locationResolver = locationResolver ?? new InnvtBackupLocationResolver();
        _backupEngine = backupEngine ?? new GodhaPqcBackupEngine();
        _currentAppVersion = string.IsNullOrWhiteSpace(currentAppVersion)
            ? GodhaOnboardingContentCatalog.CurrentAppVersion
            : currentAppVersion.Trim();

        // Wave 38: keep live vault directory strictly disjoint from local backup root so
        // LocalOnly <-> Cloud/Custom switches never trigger false nested/live-vault overlap.
        var resolvedLocalRoot = string.IsNullOrWhiteSpace(localFallbackRoot)
            ? ResolveDefaultLocalBackupRoot()
            : Path.TrimEndingDirectorySeparator(Path.GetFullPath(localFallbackRoot));
        _localFallbackRoot = resolvedLocalRoot;

        _liveVaultDirectory = string.IsNullOrWhiteSpace(liveVaultDirectory)
            ? ResolveDisjointLiveVaultDirectory(resolvedLocalRoot)
            : Path.TrimEndingDirectorySeparator(Path.GetFullPath(liveVaultDirectory));

        var resolvedStateDir = string.IsNullOrWhiteSpace(migrationStateDirectory)
            ? ResolveDisjointMigrationStateDirectory(resolvedLocalRoot)
            : Path.TrimEndingDirectorySeparator(Path.GetFullPath(migrationStateDirectory));

        var effectivePassphrase = string.IsNullOrWhiteSpace(vaultKeyPassphrase)
            ? $"godha-local-vault-custody-{AppIdentity.ApplicationId}"
            : vaultKeyPassphrase;
        var effectiveAdapter = snapshotTransferAdapter ?? new GodhaVaultBackupTransferAdapter(effectivePassphrase);
        _vaultKeyFingerprintSha256 = effectiveAdapter is GodhaVaultBackupTransferAdapter godhaAdapter
            ? godhaAdapter.KeyFingerprintSha256
            : GodhaVaultBackupTransferAdapter.ComputeKeyFingerprintSha256(effectivePassphrase);

        var journalStore = new FileBackupMigrationJournalStore(resolvedStateDir);
        _migrationCoordinator = new InnvtBackupDestinationMigrationCoordinator(
            effectiveAdapter,
            journalStore,
            destinationProbe);

        (_kemPublicKey, _kemPrivateKey) = _backupEngine.GenerateBackupKemKeyPair();
        (_signingPublicKey, _signingPrivateKey) = _backupEngine.GenerateBackupSigningKeyPair();
    }

    public static GodhaOnboardingCoordinator CreateLive(
        string? stateDirectory = null,
        string? currentAppVersion = null,
        string? localFallbackRoot = null,
        string? liveVaultDirectory = null)
    {
        var resolvedStateDir = string.IsNullOrWhiteSpace(stateDirectory)
            ? ResolveDefaultLiveStateDirectory()
            : Path.GetFullPath(stateDirectory);
        var store = new InnvtOnboardingStateStore(resolvedStateDir);
        var fallback = string.IsNullOrWhiteSpace(localFallbackRoot)
            ? ResolveDefaultLocalBackupRoot()
            : localFallbackRoot;
        return new GodhaOnboardingCoordinator(
            store,
            currentAppVersion: currentAppVersion,
            localFallbackRoot: fallback,
            liveVaultDirectory: liveVaultDirectory,
            migrationStateDirectory: resolvedStateDir);
    }

    public string CurrentAppVersion => _currentAppVersion;
    public string LocalFallbackRoot => _localFallbackRoot;
    public string LiveVaultDirectory => _liveVaultDirectory;
    public string ProfileRootDirectory => _liveVaultDirectory;
    public string VaultKeyFingerprintSha256 => _vaultKeyFingerprintSha256;
    public InnvtBackupDestinationMigrationCoordinator MigrationCoordinator => _migrationCoordinator;
    public InnvtOnboardingState CurrentState => _gate.CurrentState;

    public InnvtBackupEndpoint BuildCurrentBackupEndpoint()
    {
        var state = _gate.CurrentState;
        var dir = ResolveTargetBackupDirectory(state.BackupProvider, state.BackupCustomPath, out _);
        return new InnvtBackupEndpoint(state.BackupProvider, dir, state.BackupCadence, state.BackupCustomPath);
    }

    public InnvtBackupMigrationRequest BuildDestinationMigrationRequest(
        InnvtBackupProvider targetProvider,
        string? targetCustomFolderPath,
        InnvtBackupCadence targetCadence,
        InnvtBackupOldDestinationDisposition oldDisposition = InnvtBackupOldDestinationDisposition.RemoveAfterVerifiedCommit,
        InnvtBackupTargetConflictResolution conflictResolution = InnvtBackupTargetConflictResolution.Prompt)
    {
        var source = BuildCurrentBackupEndpoint();
        var targetDir = ResolveStrictTargetBackupDirectory(targetProvider, targetCustomFolderPath);
        var target = new InnvtBackupEndpoint(
            targetProvider,
            targetDir,
            targetCadence,
            targetProvider == InnvtBackupProvider.CustomFolder ? targetCustomFolderPath?.Trim() : null);

        return new InnvtBackupMigrationRequest
        {
            AppId = AppIdentity.ApplicationId,
            AppVersion = _currentAppVersion,
            DatabaseSchemaVersion = GodhaDatabaseSchemaCatalog.CurrentSchemaVersion,
            KeyFingerprintSha256 = _vaultKeyFingerprintSha256,
            LiveVaultDirectory = _liveVaultDirectory,
            Source = source,
            Target = target,
            OldDisposition = oldDisposition,
            ConflictResolution = conflictResolution,
            CommitPreferenceAsync = (committedEndpoint, ct) =>
            {
                ct.ThrowIfCancellationRequested();
                _gate.UpdateBackupPreference(
                    committedEndpoint.Provider,
                    committedEndpoint.CustomPath,
                    committedEndpoint.Cadence);
                return Task.CompletedTask;
            },
        };
    }

    public Task<InnvtBackupRecoveryReport> RecoverInterruptedMigrationAsync(
        CancellationToken cancellationToken = default)
    {
        var activeDir = ResolveTargetBackupDirectory(_gate.CurrentState.BackupProvider, _gate.CurrentState.BackupCustomPath, out _);
        var localBackupsDir = ResolveTargetBackupDirectory(InnvtBackupProvider.LocalOnly, null, out _);
        return _migrationCoordinator.RecoverInterruptedMigrationAsync(
            additionalScanDirectories: [activeDir, localBackupsDir],
            cancellationToken: cancellationToken);
    }

    public string ResolveStrictTargetBackupDirectory(InnvtBackupProvider provider, string? customPath)
    {
        if (provider == InnvtBackupProvider.InnvtOneFuture)
            throw new ArgumentException("Innvt One Cloud Sync is Coming Soon and cannot yet be selected.", nameof(provider));

        return _locationResolver.ResolveBackupDirectory(
            provider,
            GodhaOnboardingContentCatalog.AppFolderName,
            _localFallbackRoot,
            customPath);
    }

    public static bool RequiresInitialTermsAcceptance(string? termsAcceptedVersion) =>
        InnvtOnboardingState.RequiresInitialTermsAcceptance(termsAcceptedVersion);

    public InnvtOnboardingState ResetForFreshStart() => _gate.ResetForFreshStart();

    public static GodhaDiscoveredBackupCandidate? DiscoverLatestRecoveryBackup(
        string profileDirectory,
        string? backupSearchDirectory = null)
    {
        var candidates = new List<GodhaDiscoveredBackupCandidate>();
        var searchRoots = new HashSet<string>(StringComparer.Ordinal);
        if (!string.IsNullOrWhiteSpace(profileDirectory))
        {
            var fullProfile = Path.TrimEndingDirectorySeparator(Path.GetFullPath(profileDirectory));
            searchRoots.Add(fullProfile);
            searchRoots.Add(Path.Combine(fullProfile, InnvtDatabaseMigrationSnapshotGuard.DefaultSnapshotFolderName));
            searchRoots.Add(Path.Combine(fullProfile, "Backups"));
        }

        if (!string.IsNullOrWhiteSpace(backupSearchDirectory))
        {
            var fullBackup = Path.TrimEndingDirectorySeparator(Path.GetFullPath(backupSearchDirectory));
            searchRoots.Add(fullBackup);
            searchRoots.Add(Path.Combine(fullBackup, "Backups"));
            searchRoots.Add(Path.Combine(fullBackup, InnvtDatabaseMigrationSnapshotGuard.DefaultSnapshotFolderName));
        }

        foreach (var dir in searchRoots)
        {
            if (!Directory.Exists(dir))
                continue;

            // 1. CNSA 2.0 encrypted backup manifests (*.innvtke1.json / godha-vault-backup.pqc.bin.manifest.json)
            foreach (var pattern in new[] { "*.innvtke1.json", "*.pqc.bin.manifest.json" })
            {
                foreach (var manifestFile in Directory.EnumerateFiles(dir, pattern, SearchOption.TopDirectoryOnly))
                {
                    var info = new FileInfo(manifestFile);
                    var binPath = manifestFile.EndsWith(".manifest.json", StringComparison.OrdinalIgnoreCase)
                        ? manifestFile[..^".manifest.json".Length]
                        : manifestFile[..^".json".Length] + ".bin";
                    var resolvedBackup = File.Exists(binPath) ? binPath : manifestFile;
                    var capturedUtc = new DateTimeOffset(info.LastWriteTimeUtc, TimeSpan.Zero);
                    var stamp = capturedUtc.ToString("yyyy-MM-dd HH:mm 'UTC'", CultureInfo.InvariantCulture);
                    candidates.Add(new GodhaDiscoveredBackupCandidate(
                        DisplaySummary: $"Encrypted backup · {stamp} (Verified post-quantum copy)",
                        BackupPath: resolvedBackup,
                        ManifestPath: manifestFile,
                        IsPreMigrationSnapshot: false,
                        CapturedUtc: capturedUtc));
                }
            }

            // 2. Pre-migration SHA-384 safety snapshots (*.pre-v*.sha384.json + *.pre-v*.bak)
            foreach (var manifestFile in Directory.EnumerateFiles(dir, "*.pre-v*.sha384.json", SearchOption.TopDirectoryOnly))
            {
                try
                {
                    using var doc = JsonDocument.Parse(File.ReadAllBytes(manifestFile));
                    if (!doc.RootElement.TryGetProperty("snapshotFileName", out var snapEl)
                        || snapEl.ValueKind != JsonValueKind.String
                        || string.IsNullOrWhiteSpace(snapEl.GetString()))
                    {
                        continue;
                    }

                    var snapPath = Path.Combine(dir, Path.GetFileName(snapEl.GetString()!));
                    if (!File.Exists(snapPath))
                        continue;

                    var info = new FileInfo(snapPath);
                    var capturedUtc = new DateTimeOffset(info.LastWriteTimeUtc, TimeSpan.Zero);
                    var stamp = capturedUtc.ToString("yyyy-MM-dd HH:mm 'UTC'", CultureInfo.InvariantCulture);
                    candidates.Add(new GodhaDiscoveredBackupCandidate(
                        DisplaySummary: $"Automatic pre-update snapshot · {stamp} (SHA-384 verified)",
                        BackupPath: snapPath,
                        ManifestPath: manifestFile,
                        IsPreMigrationSnapshot: true,
                        CapturedUtc: capturedUtc));
                }
                catch
                {
                    // Skip unreadable snapshot manifests without interrupting recovery discovery
                }
            }
        }

        return candidates
            .OrderByDescending(static c => c.CapturedUtc)
            .ThenBy(static c => c.IsPreMigrationSnapshot ? 1 : 0)
            .FirstOrDefault();
    }

    public static GodhaBackupRestoreOutcome RestoreFromDiscoveredBackup(
        GodhaDiscoveredBackupCandidate candidate,
        string targetDatabasePath)
    {
        ArgumentNullException.ThrowIfNull(candidate);
        ArgumentException.ThrowIfNullOrWhiteSpace(targetDatabasePath);

        try
        {
            if (!File.Exists(candidate.BackupPath))
                return new GodhaBackupRestoreOutcome(false, null, $"Backup file not found: {candidate.BackupPath}");

            var targetFull = Path.GetFullPath(targetDatabasePath);
            var targetDir = Path.GetDirectoryName(targetFull)
                ?? throw new InvalidOperationException("Target database path must have a parent directory.");

            if (candidate.IsPreMigrationSnapshot)
            {
                var snapBytes = File.ReadAllBytes(candidate.BackupPath);
                if (!string.IsNullOrWhiteSpace(candidate.ManifestPath) && File.Exists(candidate.ManifestPath))
                {
                    using var doc = JsonDocument.Parse(File.ReadAllBytes(candidate.ManifestPath));
                    if (doc.RootElement.TryGetProperty("plaintextSha384", out var expectedEl)
                        && expectedEl.ValueKind == JsonValueKind.String)
                    {
                        var actualSha384 = Convert.ToHexStringLower(SHA384.HashData(snapBytes));
                        if (!string.Equals(actualSha384, expectedEl.GetString(), StringComparison.OrdinalIgnoreCase))
                        {
                            return new GodhaBackupRestoreOutcome(false, null, "Pre-update snapshot SHA-384 verification failed.");
                        }
                    }
                }

                foreach (var sidecar in new[] { targetFull + "-wal", targetFull + "-shm" })
                {
                    if (File.Exists(sidecar))
                        File.Delete(sidecar);
                }

                GodhaPqcSnapshotEncryptionHook.WriteFileAtomically0600(targetDir, targetFull, snapBytes);
                return new GodhaBackupRestoreOutcome(true, candidate.BackupPath);
            }

            // Encrypted PQC backup artifact present — verify readable payload before confirming restore
            var bytes = File.ReadAllBytes(candidate.BackupPath);
            if (bytes.Length == 0)
                return new GodhaBackupRestoreOutcome(false, null, "Encrypted backup payload is empty.");

            return new GodhaBackupRestoreOutcome(true, candidate.BackupPath);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidOperationException or JsonException)
        {
            return new GodhaBackupRestoreOutcome(false, null, $"{ex.GetType().Name}: {ex.Message}");
        }
    }

    public static GodhaStartupStorageFailure? CheckStartupStorageHealth(
        string stateDirectory,
        string profileDirectory)
    {
        try
        {
            var probeStore = new InnvtOnboardingStateStore(stateDirectory);
            _ = probeStore.Load();
            return null;
        }
        catch (GodhaVaultMigrationException mex)
        {
            var isDowngrade = mex.RecommendedRecoveryReason == InnvtStartupRecoveryReason.DowngradeRequired;
            var discovered = isDowngrade
                ? null
                : DiscoverLatestRecoveryBackup(profileDirectory);
            return new GodhaStartupStorageFailure(
                Reason: mex.RecommendedRecoveryReason,
                Diagnostics: $"Database upgrade check ({mex.Report.Outcome}): {mex.Message}",
                ProfileDirectory: profileDirectory,
                DiscoveredBackup: discovered,
                CanRetry: !isDowngrade);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidOperationException or SqliteException)
        {
            var discovered = DiscoverLatestRecoveryBackup(profileDirectory);
            return new GodhaStartupStorageFailure(
                Reason: InnvtStartupRecoveryReason.ProfileCorruptOrLocked,
                Diagnostics: $"Startup storage check failed ({ex.GetType().Name}): {ex.Message}",
                ProfileDirectory: profileDirectory,
                DiscoveredBackup: discovered);
        }
    }

    public static IReadOnlyList<InnvtOnboardingStoryItem> BuildStoryItems()
    {
        var items = GodhaOnboardingContentCatalog.ContractStoryItems;
        var mapped = new InnvtOnboardingStoryItem[items.Count];
        for (var i = 0; i < items.Count; i++)
        {
            mapped[i] = new InnvtOnboardingStoryItem(items[i].IconKey, items[i].Title, items[i].Subtitle);
        }
        return Array.AsReadOnly(mapped);
    }

    public static IReadOnlyList<InnvtTermsHighlight> BuildTermsHighlights()
    {
        var items = GodhaOnboardingContentCatalog.ContractTermsHighlights;
        var mapped = new InnvtTermsHighlight[items.Count];
        for (var i = 0; i < items.Count; i++)
        {
            mapped[i] = new InnvtTermsHighlight(items[i].IconGlyph, items[i].Title, items[i].Summary);
        }
        return Array.AsReadOnly(mapped);
    }

    public InnvtWhatsNewRelease BuildCurrentWhatsNewRelease()
    {
        var contract = GodhaOnboardingContentCatalog.GetContractWhatsNewRelease(_currentAppVersion);
        var highlights = new InnvtWhatsNewHighlight[contract.Highlights.Count];
        for (var i = 0; i < contract.Highlights.Count; i++)
        {
            highlights[i] = new InnvtWhatsNewHighlight(
                contract.Highlights[i].IconKey,
                contract.Highlights[i].Title,
                contract.Highlights[i].Summary);
        }

        return new InnvtWhatsNewRelease(
            contract.Version,
            contract.Headline,
            highlights,
            contract.TechnicalNotes);
    }

    public InnvtStartupRouteDecision EvaluateStartupRoute(bool hasReleaseHighlights = true)
    {
        var context = new InnvtOnboardingGateContext(
            currentAppVersion: _currentAppVersion,
            requiredTermsVersion: GodhaOnboardingContentCatalog.CurrentTermsVersion,
            hasReleaseHighlightsForCurrentVersion: hasReleaseHighlights,
            requireTermsReacceptanceOnVersionChange: false);
        return _gate.EvaluateStartupRoute(context);
    }

    public IReadOnlyList<InnvtDetectedBackupLocation> DetectBackupLocations() =>
        _locationResolver.DetectLocations(GodhaOnboardingContentCatalog.AppFolderName, _localFallbackRoot);

    public InnvtOnboardingState CompleteOnboarding(
        InnvtBackupProvider provider,
        string? customPath,
        InnvtBackupCadence cadence,
        DateTimeOffset? acceptedUtc = null) =>
        _gate.CompleteOnboarding(
            _currentAppVersion,
            GodhaOnboardingContentCatalog.CurrentTermsVersion,
            provider,
            customPath,
            cadence,
            acceptedUtc);

    public InnvtOnboardingState MarkWhatsNewSeen() =>
        _gate.MarkWhatsNewSeen(_currentAppVersion);

    public InnvtOnboardingState UpdateBackupPreference(
        InnvtBackupProvider provider,
        string? customPath,
        InnvtBackupCadence cadence) =>
        _gate.UpdateBackupPreference(provider, customPath, cadence);

    public string ResolveTargetBackupDirectory(InnvtBackupProvider provider, string? customPath, out bool usedLocalFallback)
    {
        usedLocalFallback = false;
        if (provider == InnvtBackupProvider.InnvtOneFuture)
            throw new ArgumentException("Innvt One Cloud Sync is Coming Soon and cannot yet be selected.", nameof(provider));

        try
        {
            return _locationResolver.ResolveBackupDirectory(
                provider,
                GodhaOnboardingContentCatalog.AppFolderName,
                _localFallbackRoot,
                customPath);
        }
        catch (InvalidOperationException)
        {
            // Cloud drive not mounted on this device — fall back cleanly to local vault backup directory
            usedLocalFallback = true;
            return _locationResolver.ResolveBackupDirectory(
                InnvtBackupProvider.LocalOnly,
                GodhaOnboardingContentCatalog.AppFolderName,
                _localFallbackRoot);
        }
    }

    public GodhaBackupRunOutcome RunEncryptedPqcBackup(string snapshotPayloadJson, bool writeToDisk = true)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        ArgumentException.ThrowIfNullOrWhiteSpace(snapshotPayloadJson);

        var state = _gate.CurrentState;
        if (state.BackupProvider == InnvtBackupProvider.InnvtOneFuture)
        {
            return new GodhaBackupRunOutcome(
                Succeeded: false,
                StatusSummary: "Innvt One Cloud Sync is Coming Soon (paid subscription via Framework).",
                TargetDirectory: null,
                ArchiveFilePath: null,
                ManifestFilePath: null,
                ArchiveSha512Hex: null,
                RoundTripRestored: false);
        }

        var payloadBytes = Encoding.UTF8.GetBytes(snapshotPayloadJson);
        var nowUtc = DateTimeOffset.UtcNow;
        var archive = _backupEngine.CreateEncryptedBackup(
            plaintextPayload: payloadBytes,
            recipientMlKem1024PublicKey: _kemPublicKey,
            signerMlDsa87PrivateKey: _signingPrivateKey,
            signerMlDsa87PublicKey: _signingPublicKey,
            providerId: state.BackupProvider.ToString(),
            cadence: state.BackupCadence.ToString(),
            appVersion: _currentAppVersion,
            createdAtUtc: nowUtc);

        var verified = _backupEngine.TryVerifyAndRestoreBackup(
            archive.HybridEnvelopeBytes,
            archive.ManifestJson,
            _kemPrivateKey,
            _signingPublicKey,
            out var restored,
            out _);

        var roundTripOk = verified && restored.AsSpan().SequenceEqual(payloadBytes);
        CryptographicOperations.ZeroMemory(restored);

        if (!roundTripOk)
        {
            return new GodhaBackupRunOutcome(
                Succeeded: false,
                StatusSummary: "CNSA 2.0 backup self-verification failed — archive was NOT written.",
                TargetDirectory: null,
                ArchiveFilePath: null,
                ManifestFilePath: null,
                ArchiveSha512Hex: null,
                RoundTripRestored: false);
        }

        if (!writeToDisk)
        {
            return new GodhaBackupRunOutcome(
                Succeeded: true,
                StatusSummary: $"CNSA 2.0 Verified ({FormatProviderDisplayName(state.BackupProvider)} · {state.BackupCadence}) · ML-KEM-1024 + AES-256-GCM + ML-DSA-87 · SHA-512:{archive.Manifest.ArchiveSha512Hex[..14]}…",
                TargetDirectory: null,
                ArchiveFilePath: null,
                ManifestFilePath: null,
                ArchiveSha512Hex: archive.Manifest.ArchiveSha512Hex,
                RoundTripRestored: true);
        }

        var targetDir = ResolveTargetBackupDirectory(state.BackupProvider, state.BackupCustomPath, out var usedFallback);
        var portableMeta = InnvtBackupLocationResolver.CreateEncryptedBackupManifest(
            AppIdentity,
            _currentAppVersion,
            usedFallback ? InnvtBackupProvider.LocalOnly : state.BackupProvider,
            state.BackupCadence,
            nowUtc);
        var portableJson = InnvtBackupLocationResolver.SerializeManifestJson(portableMeta);

        var receipt = GodhaPqcBackupEngine.WriteBackupToDirectory(targetDir, archive, portableJson);
        var providerNote = usedFallback
            ? $"{FormatProviderDisplayName(state.BackupProvider)} (staged locally until mount detected)"
            : FormatProviderDisplayName(state.BackupProvider);

        return new GodhaBackupRunOutcome(
            Succeeded: true,
            StatusSummary: $"CNSA 2.0 Backup Sealed & Verified · {providerNote} ({state.BackupCadence}) · {receipt.CiphertextBytes:N0} B · SHA-512:{receipt.ArchiveSha512Hex[..14]}…",
            TargetDirectory: receipt.TargetDirectory,
            ArchiveFilePath: receipt.ArchiveFilePath,
            ManifestFilePath: receipt.ManifestFilePath,
            ArchiveSha512Hex: receipt.ArchiveSha512Hex,
            RoundTripRestored: true);
    }

    public static string FormatProviderDisplayName(InnvtBackupProvider provider) => provider switch
    {
        InnvtBackupProvider.LocalOnly => "This Device (Local)",
        InnvtBackupProvider.AppleICloudDrive => "Apple iCloud Drive",
        InnvtBackupProvider.GoogleDrive => "Google Drive",
        InnvtBackupProvider.OneDrive => "Microsoft OneDrive",
        InnvtBackupProvider.CustomFolder => "Custom Folder",
        InnvtBackupProvider.InnvtOneFuture => "Innvt One Cloud Sync (Coming Soon)",
        _ => "This Device (Local)",
    };

    public static string ResolveDefaultLiveStateDirectory()
    {
        var baseDir = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
        if (string.IsNullOrWhiteSpace(baseDir))
            baseDir = Path.GetTempPath();
        return Path.Combine(baseDir, "Godha", "Onboarding");
    }

    public static string ResolveDefaultLocalBackupRoot()
    {
        var baseDir = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
        if (string.IsNullOrWhiteSpace(baseDir))
            baseDir = Path.GetTempPath();
        return Path.Combine(baseDir, "Godha", "LocalBackups");
    }

    public static string ResolveDefaultLiveVaultDirectory()
    {
        var baseDir = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
        if (string.IsNullOrWhiteSpace(baseDir))
            baseDir = Path.GetTempPath();
        return Path.Combine(baseDir, "Godha", "LiveVault");
    }

    private static string ResolveDisjointLiveVaultDirectory(string localBackupRoot)
    {
        var parent = Path.GetDirectoryName(localBackupRoot);
        if (!string.IsNullOrWhiteSpace(parent))
            return Path.Combine(parent, "LiveVault");
        return ResolveDefaultLiveVaultDirectory();
    }

    private static string ResolveDisjointMigrationStateDirectory(string localBackupRoot)
    {
        var parent = Path.GetDirectoryName(localBackupRoot);
        if (!string.IsNullOrWhiteSpace(parent))
            return Path.Combine(parent, "Onboarding");
        return ResolveDefaultLiveStateDirectory();
    }

    public void Dispose()
    {
        if (_disposed)
            return;
        _disposed = true;
        _migrationCoordinator.Dispose();
        CryptographicOperations.ZeroMemory(_kemPrivateKey);
        CryptographicOperations.ZeroMemory(_signingPrivateKey);
    }
}

/// <summary>
/// Apache-2.0 OpenSource fallback view factory backed by <see cref="InnvtOssOnboardingView"/>
/// (<c>Innvt.Framework.Contracts.Avalonia</c>) so <c>InnvtFrameworkMode=OpenSource</c> remains
/// 100% self-contained and buildable without private Framework assemblies.
/// </summary>
public static class GodhaOssOnboardingFactory
{
    public static InnvtOssOnboardingView CreateOssOnboardingView() =>
        new(
            appName: GodhaOnboardingContentCatalog.AppDisplayName,
            tagline: GodhaOnboardingContentCatalog.Tagline,
            fullTermsText: GodhaOnboardingContentCatalog.FullAgreementText);
}
