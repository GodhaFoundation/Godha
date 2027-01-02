// SPDX-License-Identifier: MIT
// Copyright 2026 Godha / Innvt contributors.

using System.Collections.ObjectModel;
using System.Text.Json;
using Avalonia.Collections;
using Avalonia.Media;
using Avalonia.Styling;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Innvt.Framework.Abstractions.Lifecycle;
using Innvt.Framework.Abstractions.Onboarding;
using Innvt.Framework.Avalonia.Controls;
using Innvt.Framework.Avalonia.Controls.Onboarding;
using Innvt.Framework.Core.Onboarding;
using Innvt.Framework.Core.Recovery;
using Microsoft.Data.Sqlite;
using Godha.Core.Domain;
using Godha.Core.Services;
using Godha.Infrastructure.Memory;
using Godha.UI.Services;

namespace Godha.UI.ViewModels;

public sealed record QuickSearchMatch(
    string Title,
    string Subtitle,
    string CategoryBadge,
    string TargetSectionId);

public partial class GodhaShellViewModel : ObservableObject, IDisposable
{
    private const string DefaultPuliyanmakkalOrigin = "https://puliyanmakkalshotokankarate.org";
    private const string SampleMinorCertCode = "PSK-2026-KYU1-0042";
    private static readonly DateOnly SampleArenaToday = new(2026, 12, 29);
    private static readonly string[] LanguageCycleOrder = ["ml-IN", "en-IN", "hi-IN", "ur-IN"];

    private readonly SportRulePackRegistry _packRegistry = new();
    private readonly EscoresChampionshipEngine _championshipEngine;
    private readonly TrainingCentreAndPerformanceService _centreService = new();
    private readonly GodhaMemKernelService _memKernel;
    private readonly GodhaConnectService _connectService;
    private readonly GodhaOnboardingCoordinator _onboardingCoordinator;
    private readonly Func<GodhaStartupStorageFailure?>? _startupHealthCheck;
    private readonly Func<GodhaDiscoveredBackupCandidate, GodhaBackupRestoreOutcome>? _restoreBackupAction;
    private readonly string _profileDirectoryForRecovery;
    private readonly bool _persistBackupsToDisk;
    private readonly string _connectPublishableKey;
    private readonly CancellationTokenSource _lifetimeCts = new();
    private readonly List<QuickSearchMatch> _quickSearchCatalog = [];

    private MatchRatificationManifest? _ratifiedManifest;
    private int _acuteLoadUnits = 620;
    private int _malfunctionCounter;
    private int _protestCounter = 4;
    private bool _disposed;

    public event EventHandler? QuitRequested;

    [ObservableProperty] private InnvtStartupStage _activeStartupStage = InnvtStartupStage.Workspace;
    [ObservableProperty] private InnvtStartupRouteDecision _startupRoute = InnvtStartupRouteDecision.WorkspaceReady;
    [ObservableProperty] private bool _isFirstRunOnboardingVisible;
    [ObservableProperty] private bool _isWhatsNewOverlayVisible;
    [ObservableProperty] private bool _isBackupSettingsOverlayVisible;
    [ObservableProperty] private bool _isTermsSettingsOverlayVisible;
    [ObservableProperty] private bool _isSettingsFullTermsOpen;
    [ObservableProperty] private InnvtStartupRecoveryReason _startupRecoveryReason = InnvtStartupRecoveryReason.ProfileCorruptOrLocked;
    [ObservableProperty] private string? _startupRecoveryTitle;
    [ObservableProperty] private string? _startupRecoverySummary;
    [ObservableProperty] private string? _startupRecoveryDiagnostics;
    [ObservableProperty] private bool _canRetryStartupRecovery = true;
    [ObservableProperty] private bool _canRestoreFromBackup;
    [ObservableProperty] private string? _backupSummaryPreview;
    [ObservableProperty] private bool _isStartupRecoveryBusy;
    [ObservableProperty] private string? _startupRecoveryBusyMessage;
    [ObservableProperty] private string? _startupRecoveryStatusMessage;
    [ObservableProperty] private InnvtBackupProvider _selectedBackupProvider = InnvtBackupProvider.LocalOnly;
    [ObservableProperty] private string? _backupCustomPath;
    [ObservableProperty] private InnvtBackupCadence _selectedBackupCadence = InnvtBackupCadence.Daily;
    [ObservableProperty] private string _activeBackupDirectoryPath = string.Empty;
    [ObservableProperty] private DateTimeOffset? _lastBackupCompletedUtc;
    [ObservableProperty] private long? _lastBackupSizeBytes;
    [ObservableProperty] private InnvtBackupProvider _pendingBackupProvider = InnvtBackupProvider.LocalOnly;
    [ObservableProperty] private string? _pendingBackupCustomPath;
    [ObservableProperty] private InnvtBackupCadence _pendingBackupCadence = InnvtBackupCadence.Daily;
    [ObservableProperty] private InnvtBackupOldDestinationDisposition _selectedOldBackupDisposition =
        InnvtBackupOldDestinationDisposition.RemoveAfterVerifiedCommit;
    [ObservableProperty] private InnvtBackupMigrationResult? _backupMigrationStatusResult;
    [ObservableProperty] private string _selectedQuickStartFocus = "home";
    [ObservableProperty] private string _backupDestinationSummary = string.Empty;
    [ObservableProperty] private string _lastPqcBackupStatus =
        "CNSA 2.0 encrypted backups (ML-KEM-1024 + AES-256-GCM + ML-DSA-87) ready locally — run anytime from Settings.";
    [ObservableProperty] private string _termsAcceptanceSummary = string.Empty;

    [ObservableProperty] private string _activeNavId = "home";
    [ObservableProperty] private string _activeSectionTitle = "Command Home";
    [ObservableProperty] private string _activeDisciplineContext = "10m Air Rifle · ISSF AR60";
    [ObservableProperty] private ThemeVariant _activeTheme = ThemeVariant.Dark;
    [ObservableProperty] private bool _isSolidGlass;
    [ObservableProperty] private bool _showSimulatedTrafficLights = true;
    [ObservableProperty] private bool _isCompactViewport;
    [ObservableProperty] private bool _isTabletSplitViewport;

    [ObservableProperty] private bool _isAskAvaOpen;
    [ObservableProperty] private bool _isQuickSearchOpen;
    [ObservableProperty] private bool _isSettingsActive;

    [ObservableProperty] private string _quickSearchQuery = string.Empty;
    [ObservableProperty] private string _activeRulePackId = SportRulePackRegistry.Issf10mPackId;
    [ObservableProperty] private string _activeLanguageCode = "ml-IN";
    [ObservableProperty] private string _activeLanguageDisplay = "മലയാളം · ML";
    [ObservableProperty] private FlowDirection _activeFlowDirection = FlowDirection.LeftToRight;

    [ObservableProperty] private string _askAvaPrompt = string.Empty;
    [ObservableProperty] private string _askAvaResponse =
        "Ask any training, periodization, or ISSF rule question locally offline. Ratified official scores [T] and federation rules [U] stay isolated from AI coaching insights [A] via MemKernel U > T > A.";

    [ObservableProperty] private string _latestShotDisplay = "10.9 X";
    [ObservableProperty] private string _latestShotCoords = "DX: +0.12mm   DY: -0.09mm   MPI: +0.20mm   R50: 1.42mm";
    [ObservableProperty] private string _leaderBannerSummary = "TOTAL 631.4 · 48x · RANK #1";
    [ObservableProperty] private string _leaderLiveTelemetryHeadline = "Lane 04 · Ananya Nair — Shot 60: 10.9 X  (Total 631.4 · 48x)";
    [ObservableProperty] private string _leaderSeriesSummary = "Qual Rank #1 · Series 105.4 / 105.1 / 104.8 / 105.6 / 105.2 / 105.3 · Dual-Key Ready";
    [ObservableProperty] private string _series1Display = "105.4";
    [ObservableProperty] private string _series2Display = "105.1";
    [ObservableProperty] private string _series3Display = "104.8";
    [ObservableProperty] private string _series4Display = "105.6";
    [ObservableProperty] private string _series5Display = "105.2";
    [ObservableProperty] private string _series6Display = "105.3";
    [ObservableProperty] private string _rangeOfficerStatusNote = "Relay 1 LIVE · EST Lane 04 synchronized · Zero silent edits enforced.";

    [ObservableProperty] private string _ledgerIntegrityBadge = "SHA-256 CHAIN INTACT · 240/240 EVENTS · OFFLINE";
    [ObservableProperty] private string _protestStatusSummary = "Protest #P-04 OPEN (Lane 06 · ISSF 6.17.4) — Awaiting Jury Adjudication";
    [ObservableProperty] private string _activeProtestBadge = "OPEN · ISSF 6.17.4";
    [ObservableProperty] private string _activeProtestDescription =
        "Athlete: Riya Patel (Lane 06) · Shot #18 Gauge Verification\nFrozen Ledger Tip Snapshot Preserved · Upholding appends immutable SUPERSEDES record.";
    [ObservableProperty] private bool _hasOpenProtest = true;
    [ObservableProperty] private bool _isMatchRatified;
    [ObservableProperty] private string _jurySignerStatusText = "AWAITING #P-04 RULING";

    [ObservableProperty] private string _facilityBookingFeedback =
        "Zero double-booking enforced locally · Cylinder #CYL-14 automatically locked (hydro-test expired).";

    [ObservableProperty] private string _foliumExportStatus =
        "Dual-Signed W3C VC 2.0 Ready · Resolve #P-04 & Co-Sign on Championships Desk to mint proof.";
    [ObservableProperty] private string _memKernelGuardStatus =
        "MemKernel U > T > A active · Click self-test to verify [A] coaching notes cannot mutate [T] ratified scores.";

    [ObservableProperty] private string _connectCertificateQuery = SampleMinorCertCode;
    [ObservableProperty] private string _connectVerificationSummary =
        "Flagship Partner #1: Puliyanmakkal Shotokan Karate (puliyanmakkal-shotokan) · Enter exact certificate code to verify DPDP <18 InitialsOnly proof.";

    [ObservableProperty] private AcwrWorkloadEvaluation _activeAcwr;
    [ObservableProperty] private double _activeAcwrNumeric = 1.08;
    [ObservableProperty] private CoachingAudioScript _activeCoachingAudio;
    [ObservableProperty] private IReadOnlyList<ScoreLedgerEvent> _ananyaLaneShots = [];

    public AvaloniaList<SpatialNavItem> PrimaryNavItems { get; } = [];
    public AvaloniaList<SpatialCollectionItem> CollectionItems { get; } = [];
    public ObservableCollection<QuickSearchMatch> QuickSearchResults { get; } = [];
    public ObservableCollection<QualificationStanding> QualificationStandings { get; } = [];
    public ObservableCollection<FinalsEliminationEntry> FinalsLadder { get; } = [];
    public ObservableCollection<PeriodizationPhase> MacrocyclePhases { get; } = [];
    public ObservableCollection<EquipmentAssetRecord> EquipmentLedger { get; } = [];
    public ObservableCollection<BiomechanicsCoachingCue> CoachingCues { get; } = [];
    public ObservableCollection<SportRulePack> InstalledRulePacks { get; } = [];
    public ObservableCollection<SportLanguageDescriptor> AvailableLanguages { get; } = [];

    public IReadOnlyList<InnvtOnboardingStoryItem> OnboardingStoryItems { get; }
    public IReadOnlyList<InnvtTermsHighlight> OnboardingTermsHighlights { get; }
    public InnvtWhatsNewRelease CurrentWhatsNewRelease { get; }
    public IReadOnlyList<InnvtDetectedBackupLocation> DetectedBackupLocations { get; }
    public GodhaBackupRunOutcome? LastBackupOutcome { get; private set; }
    public GodhaDiscoveredBackupCandidate? DiscoveredRecoveryBackup { get; private set; }
    public GodhaBackupRestoreOutcome? LastRestoreOutcome { get; private set; }
    public InnvtBackupRecoveryReport? LastBackupRecoveryReport { get; private set; }
    public InnvtBackupDestinationMigrationCoordinator BackupMigrationCoordinator => _onboardingCoordinator.MigrationCoordinator;
    public string LiveVaultDirectory => _onboardingCoordinator.LiveVaultDirectory;
    public string VaultKeyFingerprintSha256 => _onboardingCoordinator.VaultKeyFingerprintSha256;

    public string OnboardingHeadline => GodhaOnboardingContentCatalog.WelcomeHeadline;
    public string OnboardingSubtitle => GodhaOnboardingContentCatalog.WelcomeSubtitle;
    public string OnboardingTermsSummary => GodhaOnboardingContentCatalog.TermsSummary;
    public string OnboardingFullAgreementText => GodhaOnboardingContentCatalog.FullAgreementText;
    public string OnboardingFullTermsUrl => GodhaOnboardingContentCatalog.FullTermsUrl;
    public string CurrentAppVersion => _onboardingCoordinator.CurrentAppVersion;
    public InnvtOnboardingState OnboardingState => _onboardingCoordinator.CurrentState;
    public bool IsStartupRecoveryVisible => ActiveStartupStage == InnvtStartupStage.StartupRecovery;
    public bool IsWorkspaceVisible => ActiveStartupStage == InnvtStartupStage.Workspace;
    public bool IsQuickStartEscoresSelected => string.Equals(SelectedQuickStartFocus, "range", StringComparison.Ordinal);
    public bool IsQuickStartCentreSelected => string.Equals(SelectedQuickStartFocus, "centre", StringComparison.Ordinal);
    public bool IsQuickStartShotokanSelected => string.Equals(SelectedQuickStartFocus, "vault", StringComparison.Ordinal);

    public GodhaShellViewModel()
        : this(
            onboardingStateStore: InMemoryGodhaOnboardingStateStore.CreateCompleted(),
            backupLocationResolver: null,
            currentAppVersion: null,
            localBackupFallbackRoot: null,
            persistBackupsToDisk: false)
    {
    }

    public GodhaShellViewModel(
        IInnvtOnboardingStateStore onboardingStateStore,
        InnvtBackupLocationResolver? backupLocationResolver = null,
        string? currentAppVersion = null,
        string? localBackupFallbackRoot = null,
        bool persistBackupsToDisk = true,
        Func<GodhaStartupStorageFailure?>? startupHealthCheck = null,
        string? profileDirectoryForRecovery = null,
        Func<GodhaDiscoveredBackupCandidate, GodhaBackupRestoreOutcome>? restoreBackupAction = null,
        string? liveVaultDirectory = null,
        string? migrationStateDirectory = null,
        IBackupSnapshotTransferAdapter? snapshotTransferAdapter = null,
        IBackupDestinationProbe? destinationProbe = null,
        string? vaultKeyPassphrase = null)
    {
        ArgumentNullException.ThrowIfNull(onboardingStateStore);

        // Synchronous Zero-Flash 4-Stage Startup Gate evaluated BEFORE mounting UI
        // (StartupRecovery -> FirstTimeOnboarding -> WhatsNew -> Workspace)
        _onboardingCoordinator = new GodhaOnboardingCoordinator(
            onboardingStateStore,
            backupLocationResolver,
            backupEngine: null,
            currentAppVersion: currentAppVersion,
            localFallbackRoot: localBackupFallbackRoot,
            liveVaultDirectory: liveVaultDirectory,
            migrationStateDirectory: migrationStateDirectory,
            snapshotTransferAdapter: snapshotTransferAdapter,
            destinationProbe: destinationProbe,
            vaultKeyPassphrase: vaultKeyPassphrase);
        _persistBackupsToDisk = persistBackupsToDisk;
        _startupHealthCheck = startupHealthCheck;
        _restoreBackupAction = restoreBackupAction;
        _profileDirectoryForRecovery = string.IsNullOrWhiteSpace(profileDirectoryForRecovery)
            ? _onboardingCoordinator.ProfileRootDirectory
            : Path.TrimEndingDirectorySeparator(Path.GetFullPath(profileDirectoryForRecovery));

        if (_persistBackupsToDisk)
        {
            LastBackupRecoveryReport = _onboardingCoordinator.RecoverInterruptedMigrationAsync().GetAwaiter().GetResult();
        }

        OnboardingStoryItems = GodhaOnboardingCoordinator.BuildStoryItems();
        OnboardingTermsHighlights = GodhaOnboardingCoordinator.BuildTermsHighlights();
        CurrentWhatsNewRelease = _onboardingCoordinator.BuildCurrentWhatsNewRelease();
        DetectedBackupLocations = _onboardingCoordinator.DetectBackupLocations();

        var persistedState = _onboardingCoordinator.CurrentState;
        _selectedBackupProvider = persistedState.BackupProvider;
        _backupCustomPath = persistedState.BackupCustomPath;
        _selectedBackupCadence = persistedState.BackupCadence;
        _pendingBackupProvider = persistedState.BackupProvider;
        _pendingBackupCustomPath = persistedState.BackupCustomPath;
        _pendingBackupCadence = persistedState.BackupCadence;

        var initialFailure = _startupHealthCheck?.Invoke();
        if (initialFailure is not null)
        {
            ApplyStartupRecoveryFailure(initialFailure);
        }
        else
        {
            EvaluateAndSyncStartupStage();
        }

        var issfPack = _packRegistry.GetIssf10mPack();
        _championshipEngine = GodhaSampleArenaData.CreateSampleLiveChampionshipEngine(issfPack);
        _championshipEngine.AddOfficerSignature(new OfficerSignature(
            "ChiefRangeOfficer",
            "CRO-IN-209",
            "Subedar (Retd.) Harpreet Singh",
            "key-cro-01",
            "a1b2c3d4e5f6",
            new DateTimeOffset(2026, 12, 28, 10, 15, 0, TimeSpan.Zero)));

        _memKernel = GodhaMemKernelService.CreateDefault();
        (_connectService, _connectPublishableKey, _, _) = GodhaConnectService.CreatePuliyanmakkalSampleService();
        SeedConnectSampleCredentials();

        var ct = _lifetimeCts.Token;
        _ = SeedInitialMemKernelAsync(issfPack, ct);

        _activeAcwr = ComputeAcwrEvaluation(_acuteLoadUnits);
        _activeCoachingAudio = GodhaSampleArenaData.CreateSampleCoachingAudio(ActiveLanguageCode);

        SeedEquipmentAndPhases();
        RefreshTelemetryViews();
        InitializeNavigation();
        LoadRulePacksAndLanguages();
        BuildQuickSearchCatalog();
        FilterQuickSearch(string.Empty);
        RefreshOnboardingAndBackupSummaries();
    }

    public static GodhaShellViewModel CreateForLiveApp(
        string? stateDirectory = null,
        string? currentAppVersion = null,
        string? localBackupFallbackRoot = null)
    {
        var resolvedStateDir = string.IsNullOrWhiteSpace(stateDirectory)
            ? GodhaOnboardingCoordinator.ResolveDefaultLiveStateDirectory()
            : Path.GetFullPath(stateDirectory);
        var resolvedBackupRoot = string.IsNullOrWhiteSpace(localBackupFallbackRoot)
            ? GodhaOnboardingCoordinator.ResolveDefaultLocalBackupRoot()
            : Path.GetFullPath(localBackupFallbackRoot);
        var resolvedLiveVault = GodhaOnboardingCoordinator.ResolveDefaultLiveVaultDirectory();

        try
        {
            var store = new InnvtOnboardingStateStore(resolvedStateDir);
            _ = store.Load();
            return new GodhaShellViewModel(
                onboardingStateStore: store,
                backupLocationResolver: null,
                currentAppVersion: currentAppVersion,
                localBackupFallbackRoot: resolvedBackupRoot,
                persistBackupsToDisk: true,
                startupHealthCheck: () => GodhaOnboardingCoordinator.CheckStartupStorageHealth(resolvedStateDir, resolvedLiveVault),
                profileDirectoryForRecovery: resolvedLiveVault,
                liveVaultDirectory: resolvedLiveVault,
                migrationStateDirectory: resolvedStateDir);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidOperationException or SqliteException)
        {
            return new GodhaShellViewModel(
                onboardingStateStore: new DeferredLiveGodhaOnboardingStateStore(resolvedStateDir),
                backupLocationResolver: null,
                currentAppVersion: currentAppVersion,
                localBackupFallbackRoot: resolvedBackupRoot,
                persistBackupsToDisk: true,
                startupHealthCheck: () => GodhaOnboardingCoordinator.CheckStartupStorageHealth(resolvedStateDir, resolvedLiveVault),
                profileDirectoryForRecovery: resolvedLiveVault,
                liveVaultDirectory: resolvedLiveVault,
                migrationStateDirectory: resolvedStateDir);
        }
    }

    public bool IsCommandHomeVisible => ActiveNavId == "home";
    public bool IsTrainingCentreVisible => ActiveNavId == "centre";
    public bool IsEscoresRangeVisible => ActiveNavId == "range";
    public bool IsChampionshipsVisible => ActiveNavId == "championships";
    public bool IsPerformanceLabVisible => ActiveNavId == "lab";
    public bool IsVaultOrSettingsVisible => ActiveNavId == "vault" || ActiveNavId == "settings";

    public bool IsLightTheme => ActiveTheme == ThemeVariant.Light;
    public string ThemeToggleLabel => ActiveTheme == ThemeVariant.Dark ? "Light" : "Dark";
    public string GlassModeLabel => IsSolidGlass ? "Glass: Solid" : "Glass: Frosted";
    public bool CanRatifyMatch => !HasOpenProtest && !IsMatchRatified;
    public MatchLifecycleState MatchLifecycleState => _championshipEngine.LifecycleState;

    partial void OnQuickSearchQueryChanged(string value) => FilterQuickSearch(value);

    partial void OnActiveStartupStageChanged(InnvtStartupStage value)
    {
        OnPropertyChanged(nameof(IsStartupRecoveryVisible));
        OnPropertyChanged(nameof(IsWorkspaceVisible));
    }

    partial void OnIsFirstRunOnboardingVisibleChanged(bool value) =>
        OnPropertyChanged(nameof(IsWorkspaceVisible));

    private void SyncStartupStage(InnvtStartupStage stage)
    {
        ActiveStartupStage = stage;
        IsFirstRunOnboardingVisible = stage == InnvtStartupStage.FirstTimeOnboarding;
        IsWhatsNewOverlayVisible = stage == InnvtStartupStage.WhatsNew;
        OnPropertyChanged(nameof(IsStartupRecoveryVisible));
        OnPropertyChanged(nameof(IsWorkspaceVisible));
    }

    private void EvaluateAndSyncStartupStage()
    {
        StartupRoute = _onboardingCoordinator.EvaluateStartupRoute(hasReleaseHighlights: true);
        SyncStartupStage(StartupRoute switch
        {
            InnvtStartupRouteDecision.FirstTimeOnboarding => InnvtStartupStage.FirstTimeOnboarding,
            InnvtStartupRouteDecision.WhatsNewUpdate => InnvtStartupStage.WhatsNew,
            _ => InnvtStartupStage.Workspace,
        });
    }

    private void ApplyStartupRecoveryFailure(GodhaStartupStorageFailure failure)
    {
        var isDowngrade = failure.Reason == InnvtStartupRecoveryReason.DowngradeRequired;
        var discovered = isDowngrade
            ? null
            : failure.DiscoveredBackup
              ?? GodhaOnboardingCoordinator.DiscoverLatestRecoveryBackup(
                  _profileDirectoryForRecovery,
                  _onboardingCoordinator.LocalFallbackRoot);

        DiscoveredRecoveryBackup = discovered;
        StartupRecoveryReason = failure.Reason;
        StartupRecoveryTitle = null;
        StartupRecoverySummary = null;
        StartupRecoveryDiagnostics = failure.Diagnostics;
        // Wave 36: Try Again is hidden on DowngradeRequired; only calm Quit + technical details remain
        CanRetryStartupRecovery = !isDowngrade && (failure.CanRetry ?? true);
        CanRestoreFromBackup = !isDowngrade && discovered is not null;
        BackupSummaryPreview = !isDowngrade ? discovered?.DisplaySummary : null;
        SyncStartupStage(InnvtStartupStage.StartupRecovery);
    }

    [RelayCommand]
    private void RestoreFromBackup()
    {
        if (IsStartupRecoveryBusy || DiscoveredRecoveryBackup is null)
            return;

        IsStartupRecoveryBusy = true;
        StartupRecoveryBusyMessage = "Restoring your saved workspace from backup…";
        try
        {
            var targetDb = Path.Combine(_profileDirectoryForRecovery, "godha-arena.db");
            var outcome = _restoreBackupAction is not null
                ? _restoreBackupAction(DiscoveredRecoveryBackup)
                : GodhaOnboardingCoordinator.RestoreFromDiscoveredBackup(DiscoveredRecoveryBackup, targetDb);

            LastRestoreOutcome = outcome;
            if (!outcome.Succeeded)
            {
                StartupRecoveryDiagnostics = outcome.ErrorDiagnostics ?? "Backup restore verification failed.";
                StartupRecoveryStatusMessage =
                    "We couldn't restore that backup right now. Your existing files remain untouched — try again or quit.";
                SyncStartupStage(InnvtStartupStage.StartupRecovery);
                return;
            }

            var postFailure = _startupHealthCheck?.Invoke();
            if (postFailure is not null)
            {
                ApplyStartupRecoveryFailure(postFailure);
                StartupRecoveryStatusMessage =
                    "Backup restored, but we still couldn't open your workspace. Try again or inspect technical details.";
                return;
            }

            StartupRecoveryDiagnostics = null;
            StartupRecoveryStatusMessage = null;
            EvaluateAndSyncStartupStage();
            RefreshOnboardingAndBackupSummaries();
        }
        finally
        {
            IsStartupRecoveryBusy = false;
            StartupRecoveryBusyMessage = null;
        }
    }

    [RelayCommand]
    private void RetryStartupRecovery()
    {
        if (IsStartupRecoveryBusy)
            return;

        IsStartupRecoveryBusy = true;
        StartupRecoveryBusyMessage = "Checking your saved workspace…";
        try
        {
            var failure = _startupHealthCheck?.Invoke();
            if (failure is not null)
            {
                ApplyStartupRecoveryFailure(failure);
                StartupRecoveryStatusMessage =
                    "We still couldn't open your saved workspace. Your files remain unchanged — restore from a backup, try again, or quit.";
                return;
            }

            StartupRecoveryDiagnostics = null;
            StartupRecoveryStatusMessage = null;
            EvaluateAndSyncStartupStage();
            RefreshOnboardingAndBackupSummaries();
        }
        finally
        {
            IsStartupRecoveryBusy = false;
            StartupRecoveryBusyMessage = null;
        }
    }

    [RelayCommand]
    private void QuitFromStartupRecovery()
    {
        // Quit MUST remain non-blocking even while busy so users never have to Force Quit.
        QuitRequested?.Invoke(this, EventArgs.Empty);
    }

    partial void OnSelectedQuickStartFocusChanged(string value)
    {
        OnPropertyChanged(nameof(IsQuickStartEscoresSelected));
        OnPropertyChanged(nameof(IsQuickStartCentreSelected));
        OnPropertyChanged(nameof(IsQuickStartShotokanSelected));
    }

    [RelayCommand]
    private void SelectQuickStartFocus(string? focusSectionId)
    {
        if (string.IsNullOrWhiteSpace(focusSectionId))
            return;
        SelectedQuickStartFocus = focusSectionId.Trim().ToLowerInvariant();
    }

    [RelayCommand]
    private void CompleteOnboarding(InnvtOnboardingCompletionArgs? args)
    {
        var provider = args?.BackupProvider ?? SelectedBackupProvider;
        var customPath = args?.BackupCustomPath ?? BackupCustomPath;
        var cadence = args?.BackupCadence ?? SelectedBackupCadence;

        if (provider == InnvtBackupProvider.InnvtOneFuture)
            provider = InnvtBackupProvider.LocalOnly;
        if (provider == InnvtBackupProvider.CustomFolder && string.IsNullOrWhiteSpace(customPath))
            provider = InnvtBackupProvider.LocalOnly;

        var saved = _onboardingCoordinator.CompleteOnboarding(provider, customPath, cadence);
        SelectedBackupProvider = saved.BackupProvider;
        BackupCustomPath = saved.BackupCustomPath;
        SelectedBackupCadence = saved.BackupCadence;

        StartupRoute = InnvtStartupRouteDecision.WorkspaceReady;
        SyncStartupStage(InnvtStartupStage.Workspace);
        RefreshOnboardingAndBackupSummaries();

        if (!string.IsNullOrWhiteSpace(SelectedQuickStartFocus) &&
            !string.Equals(SelectedQuickStartFocus, "home", StringComparison.Ordinal))
        {
            SelectSection(SelectedQuickStartFocus);
        }

        RunEncryptedPqcBackupNow();
    }

    [RelayCommand]
    private void DismissWhatsNew()
    {
        if (_onboardingCoordinator.CurrentState.OnboardingCompleted
            && !string.Equals(_onboardingCoordinator.CurrentState.LastSeenAppVersion, CurrentAppVersion, StringComparison.Ordinal))
        {
            _onboardingCoordinator.MarkWhatsNewSeen();
        }

        StartupRoute = InnvtStartupRouteDecision.WorkspaceReady;
        SyncStartupStage(InnvtStartupStage.Workspace);
        RefreshOnboardingAndBackupSummaries();
    }

    [RelayCommand]
    private void ReopenWhatsNew()
    {
        IsBackupSettingsOverlayVisible = false;
        IsTermsSettingsOverlayVisible = false;
        IsAskAvaOpen = false;
        IsQuickSearchOpen = false;
        SyncStartupStage(InnvtStartupStage.WhatsNew);
    }

    [RelayCommand]
    private void OpenBackupSettings()
    {
        var current = _onboardingCoordinator.CurrentState;
        SelectedBackupProvider = current.BackupProvider;
        BackupCustomPath = current.BackupCustomPath;
        SelectedBackupCadence = current.BackupCadence;
        PendingBackupProvider = current.BackupProvider;
        PendingBackupCustomPath = current.BackupCustomPath;
        PendingBackupCadence = current.BackupCadence;
        RefreshOnboardingAndBackupSummaries();
        IsWhatsNewOverlayVisible = false;
        IsTermsSettingsOverlayVisible = false;
        IsAskAvaOpen = false;
        IsQuickSearchOpen = false;
        IsBackupSettingsOverlayVisible = true;
    }

    public InnvtBackupMigrationRequest BuildBackupMigrationRequest(
        InnvtBackupDestinationChangeRequestedArgs args,
        InnvtBackupTargetConflictResolution conflictResolution = InnvtBackupTargetConflictResolution.Prompt)
    {
        ArgumentNullException.ThrowIfNull(args);
        return _onboardingCoordinator.BuildDestinationMigrationRequest(
            targetProvider: args.TargetProvider,
            targetCustomFolderPath: args.CustomFolderPath,
            targetCadence: args.Cadence,
            oldDisposition: args.OldDisposition,
            conflictResolution: conflictResolution);
    }

    public void ApplyBackupMigrationResult(InnvtBackupMigrationResult result)
    {
        ArgumentNullException.ThrowIfNull(result);
        BackupMigrationStatusResult = result;
        if (result.IsSuccess && result.ActiveEndpoint is { } active)
        {
            SelectedBackupProvider = active.Provider;
            BackupCustomPath = active.CustomPath;
            SelectedBackupCadence = active.Cadence;
            PendingBackupProvider = active.Provider;
            PendingBackupCustomPath = active.CustomPath;
            PendingBackupCadence = active.Cadence;
            ActiveBackupDirectoryPath = active.DirectoryPath;
            if (result.CommittedManifest is { } manifest)
            {
                LastBackupCompletedUtc = manifest.CreatedUtc;
                LastBackupSizeBytes = manifest.Files.Sum(static f => f.SizeBytes);
            }

            LastPqcBackupStatus = string.IsNullOrWhiteSpace(result.AsyncCloudSyncNote)
                ? result.Message
                : $"{result.Message} {result.AsyncCloudSyncNote}";
            RefreshOnboardingAndBackupSummaries();
        }
    }

    [RelayCommand]
    private void CloseBackupSettingsOverlay() => IsBackupSettingsOverlayVisible = false;

    [RelayCommand]
    private void SaveBackupPreferenceAndRunPqcBackup()
    {
        if (SelectedBackupProvider == InnvtBackupProvider.InnvtOneFuture)
        {
            LastPqcBackupStatus = "Innvt One Cloud Sync is Coming Soon (paid subscription via Framework) — pick a free local or personal cloud drive above.";
            return;
        }

        if (SelectedBackupProvider == InnvtBackupProvider.CustomFolder && string.IsNullOrWhiteSpace(BackupCustomPath))
        {
            LastPqcBackupStatus = "Enter or choose a custom backup folder path, or tap Keep on This Device.";
            return;
        }

        var updated = _onboardingCoordinator.UpdateBackupPreference(
            SelectedBackupProvider,
            BackupCustomPath,
            SelectedBackupCadence);
        SelectedBackupProvider = updated.BackupProvider;
        BackupCustomPath = updated.BackupCustomPath;
        SelectedBackupCadence = updated.BackupCadence;
        RefreshOnboardingAndBackupSummaries();
        RunEncryptedPqcBackupNow();
        IsBackupSettingsOverlayVisible = false;
    }

    [RelayCommand]
    private void ResetBackupToLocalOnly()
    {
        var updated = _onboardingCoordinator.UpdateBackupPreference(
            InnvtBackupProvider.LocalOnly,
            customPath: null,
            SelectedBackupCadence);
        SelectedBackupProvider = updated.BackupProvider;
        BackupCustomPath = updated.BackupCustomPath;
        SelectedBackupCadence = updated.BackupCadence;
        RefreshOnboardingAndBackupSummaries();
        IsBackupSettingsOverlayVisible = false;
    }

    [RelayCommand]
    private void RunEncryptedPqcBackupNow()
    {
        if (_disposed)
            return;

        var outcome = _onboardingCoordinator.RunEncryptedPqcBackup(
            BuildBackupSnapshotJson(),
            writeToDisk: _persistBackupsToDisk);
        LastBackupOutcome = outcome;
        LastPqcBackupStatus = outcome.StatusSummary;
        if (outcome.Succeeded)
        {
            LastBackupCompletedUtc = DateTimeOffset.UtcNow;
            if (!string.IsNullOrWhiteSpace(outcome.ArchiveFilePath) && File.Exists(outcome.ArchiveFilePath))
                LastBackupSizeBytes = new FileInfo(outcome.ArchiveFilePath).Length;
        }
    }

    [RelayCommand]
    private void OpenTermsSettings()
    {
        IsWhatsNewOverlayVisible = false;
        IsBackupSettingsOverlayVisible = false;
        IsAskAvaOpen = false;
        IsQuickSearchOpen = false;
        IsSettingsFullTermsOpen = false;
        IsTermsSettingsOverlayVisible = true;
    }

    [RelayCommand]
    private void CloseTermsSettingsOverlay()
    {
        IsSettingsFullTermsOpen = false;
        IsTermsSettingsOverlayVisible = false;
    }

    [RelayCommand]
    private void OpenSettingsFullTerms() => IsSettingsFullTermsOpen = true;

    [RelayCommand]
    private void CloseSettingsFullTerms() => IsSettingsFullTermsOpen = false;

    [RelayCommand]
    private void PickSuggestedCustomBackupFolder()
    {
        SelectedBackupProvider = InnvtBackupProvider.CustomFolder;
        if (string.IsNullOrWhiteSpace(BackupCustomPath))
        {
            BackupCustomPath = Path.Combine(_onboardingCoordinator.LocalFallbackRoot, "CustomBackup");
        }
    }

    public void SelectSection(string sectionId)
    {
        if (string.IsNullOrWhiteSpace(sectionId))
            return;

        ActiveNavId = sectionId.ToLowerInvariant();
        IsSettingsActive = ActiveNavId == "settings";
        IsQuickSearchOpen = false;
        ActiveSectionTitle = ActiveNavId switch
        {
            "home" => "Command Home",
            "centre" => "Training Centre",
            "range" => "Escores Range · 10.9",
            "championships" => "Championships · Finals",
            "lab" => "Performance Lab",
            "vault" => "Verified Vault & Connect",
            "settings" => "Vault & Settings",
            _ => "Command Home",
        };

        foreach (var item in PrimaryNavItems)
            item.IsActive = string.Equals(item.Id, ActiveNavId, StringComparison.OrdinalIgnoreCase);

        RaiseVisibilityChanged();
    }

    public void SelectDiscipline(string disciplineId)
    {
        if (string.IsNullOrWhiteSpace(disciplineId))
            return;

        switch (disciplineId.ToLowerInvariant())
        {
            case "rifle10m":
                ActiveDisciplineContext = "10m Air Rifle · Range A (ISSF AR60)";
                SelectSection("range");
                break;
            case "pistol10m":
                ActiveDisciplineContext = "10m Air Pistol · Range B (ISSF AP60)";
                SelectSection("range");
                break;
            case "athletics":
                ActiveDisciplineContext = "Athletics · 400m Track & Splits";
                SelectSection("centre");
                break;
            case "kalari":
                ActiveDisciplineContext = "Kalaripayattu · Traditional Kalari Pit";
                SelectSection("centre");
                break;
            case "shotokan":
                ActiveDisciplineContext = "Shotokan Karate · Puliyanmakkal Godha Connect";
                SelectSection("vault");
                break;
            default:
                SelectSection("range");
                break;
        }
    }

    [RelayCommand]
    public void SelectLanguage(string languageCode)
    {
        var pack = _packRegistry.GetIssf10mPack();
        var lang = pack.Languages.FirstOrDefault(l => string.Equals(l.Code, languageCode, StringComparison.OrdinalIgnoreCase))
            ?? pack.Languages[0];

        ActiveLanguageCode = lang.Code;
        ActiveLanguageDisplay = $"{lang.NativeName} · {lang.Code[..2].ToUpperInvariant()}";
        ActiveFlowDirection = lang.IsRtl ? FlowDirection.RightToLeft : FlowDirection.LeftToRight;
        ActiveCoachingAudio = GodhaSampleArenaData.CreateSampleCoachingAudio(lang.Code);
    }

    [RelayCommand]
    private void CycleCoachingLanguage()
    {
        var idx = Array.FindIndex(LanguageCycleOrder, c => string.Equals(c, ActiveLanguageCode, StringComparison.OrdinalIgnoreCase));
        var nextCode = LanguageCycleOrder[(idx + 1) % LanguageCycleOrder.Length];
        SelectLanguage(nextCode);
    }

    [RelayCommand]
    private void ToggleTheme()
    {
        ActiveTheme = ActiveTheme == ThemeVariant.Dark ? ThemeVariant.Light : ThemeVariant.Dark;
        OnPropertyChanged(nameof(ThemeToggleLabel));
        OnPropertyChanged(nameof(IsLightTheme));
    }

    [RelayCommand]
    private void ToggleGlassMode()
    {
        IsSolidGlass = !IsSolidGlass;
        OnPropertyChanged(nameof(GlassModeLabel));
    }

    [RelayCommand]
    private void ToggleAskAva()
    {
        IsAskAvaOpen = !IsAskAvaOpen;
        if (IsAskAvaOpen)
            IsQuickSearchOpen = false;
    }

    [RelayCommand]
    private void ToggleQuickSearch()
    {
        IsQuickSearchOpen = !IsQuickSearchOpen;
        if (IsQuickSearchOpen)
        {
            IsAskAvaOpen = false;
            FilterQuickSearch(QuickSearchQuery);
        }
    }

    [RelayCommand]
    private void ExecuteQuickSearchMatch(QuickSearchMatch? match)
    {
        var target = match ?? QuickSearchResults.FirstOrDefault();
        if (target is null)
            return;

        QuickSearchQuery = string.Empty;
        IsQuickSearchOpen = false;
        SelectSection(target.TargetSectionId);
    }

    [RelayCommand]
    private void OpenRangeDesk() => SelectSection("range");

    [RelayCommand]
    private void OpenTrainingCentre() => SelectSection("centre");

    [RelayCommand]
    private void OpenChampionships() => SelectSection("championships");

    [RelayCommand]
    private void OpenPerformanceLab() => SelectSection("lab");

    [RelayCommand]
    private void OpenVerifiedVault() => SelectSection("vault");

    [RelayCommand]
    private void OpenSettings() => SelectSection("settings");

    [RelayCommand]
    private void CloseActiveOverlay()
    {
        IsAskAvaOpen = false;
        IsQuickSearchOpen = false;
        IsBackupSettingsOverlayVisible = false;
        IsSettingsFullTermsOpen = false;
        IsTermsSettingsOverlayVisible = false;
    }

    [RelayCommand]
    private void RecordQuickTenPointNineShot()
    {
        if (_championshipEngine.LifecycleState == MatchLifecycleState.RatifiedOfficial)
        {
            RangeOfficerStatusNote = "Ledger locked (RATIFIED_OFFICIAL [T]) — additional shots are prohibited after dual-key ratification.";
            return;
        }

        var nextSeq = AnanyaLaneShots.Count + 1;
        var ev = _championshipEngine.AppendShot(
            matchId: GodhaSampleArenaData.SampleMatchId,
            relayId: "R1",
            laneNumber: 4,
            athleteId: "KER-1042",
            sequenceNumber: nextSeq,
            scoreTenths: 109,
            isInnerTen: true,
            xMicrometers: 85,
            yMicrometers: -60,
            sourceKind: ScoreEventSourceKind.ManualRangeOfficer,
            actorId: "CRO-IN-209");

        LatestShotDisplay = ev.FormattedScore;
        LatestShotCoords = $"DX: +0.09mm   DY: -0.06mm   Shot #{nextSeq}   SHA256:{ev.EntryHashHex[..10]}";
        RangeOfficerStatusNote = $"Appended immutable Shot #{nextSeq} (10.9 X) to SHA-256 chain (tip {ev.EntryHashHex[..12]}…).";
        RefreshTelemetryViews();
    }

    [RelayCommand]
    private void LogMalfunction()
    {
        _malfunctionCounter++;
        RangeOfficerStatusNote =
            $"Malfunction #{_malfunctionCounter:D2} logged (ISSF 6.13 · Lane 04 · CRO-IN-209) — Allowable refire time +2m; official shot ledger untouched.";
    }

    [RelayCommand]
    private void OpenNewProtest()
    {
        if (_championshipEngine.LifecycleState == MatchLifecycleState.RatifiedOfficial)
        {
            RangeOfficerStatusNote = "Cannot open protest: match is already RATIFIED_OFFICIAL [T].";
            return;
        }

        if (HasOpenProtest)
        {
            RangeOfficerStatusNote = "Active protest #P-04 is already OPEN — routing to Championships Jury Desk.";
            SelectSection("championships");
            return;
        }

        var latest = AnanyaLaneShots.LastOrDefault();
        if (latest is null)
            return;

        _protestCounter++;
        var protestId = $"P-{_protestCounter:D2}";
        _championshipEngine.OpenProtest(
            protestId: protestId,
            matchId: GodhaSampleArenaData.SampleMatchId,
            athleteId: latest.AthleteId,
            laneNumber: latest.LaneNumber,
            contestedEventId: latest.EventId,
            ruleClause: "ISSF 6.17.4",
            claimedSummary: $"Range Officer verification protest on Shot #{latest.SequenceNumber} ({latest.FormattedScore}).");

        SyncProtestAndRatificationState();
        RangeOfficerStatusNote = $"Opened Jury Protest #{protestId} (ISSF 6.17.4) with frozen chain tip snapshot.";
    }

    [RelayCommand]
    private void DismissActiveProtest()
    {
        var open = _championshipEngine.Protests.FirstOrDefault(p => p.Status == JuryProtestStatus.Open);
        if (open is null)
            return;

        _championshipEngine.ResolveProtest(
            open.ProtestId,
            uphold: false,
            adjudicatorId: "JURY-KER-014",
            resolutionNote: "EST optical calibration gauge confirmed original shot value.");

        SyncProtestAndRatificationState();
        RefreshTelemetryViews();
    }

    [RelayCommand]
    private void UpholdActiveProtest()
    {
        var open = _championshipEngine.Protests.FirstOrDefault(p => p.Status == JuryProtestStatus.Open);
        if (open is null)
            return;

        var contested = _championshipEngine.Events.First(e => string.Equals(e.EventId, open.ContestedEventId, StringComparison.Ordinal));
        var adjusted = Math.Min(109, contested.ScoreTenths + 1);
        _championshipEngine.ResolveProtest(
            open.ProtestId,
            uphold: true,
            adjudicatorId: "JURY-KER-014",
            resolutionNote: $"Jury upheld gauge challenge (+0.1 to {new FixedPointTenths(adjusted)}); immutable SUPERSEDES event appended.",
            adjustedScoreTenths: adjusted,
            adjustedInnerTen: adjusted >= 102);

        SyncProtestAndRatificationState();
        RefreshTelemetryViews();
    }

    [RelayCommand]
    private void RatifyOfficialMatch()
    {
        if (IsMatchRatified)
            return;

        if (_championshipEngine.Protests.Any(p => p.Status == JuryProtestStatus.Open))
        {
            JurySignerStatusText = "BLOCKED: RESOLVE OPEN PROTEST FIRST";
            return;
        }

        if (!_championshipEngine.Signatures.Any(s => string.Equals(s.OfficerId, "JURY-KER-014", StringComparison.OrdinalIgnoreCase)))
        {
            _championshipEngine.AddOfficerSignature(new OfficerSignature(
                "RtsJuryChair",
                "JURY-KER-014",
                "Dr. Arvind Kulkarni",
                "key-jury-02",
                "d4e5f6a7b8c9",
                DateTimeOffset.UtcNow));
        }

        _ratifiedManifest = _championshipEngine.RatifyMatch(
            GodhaSampleArenaData.SampleMatchId,
            GodhaSampleArenaData.SampleChampionshipName,
            "10m Air Rifle Junior",
            GodhaSampleArenaData.SampleVenue);

        _ = RecordRatifiedManifestAsync(_ratifiedManifest, _lifetimeCts.Token);
        SyncProtestAndRatificationState();
        FoliumExportStatus =
            $"Match RATIFIED_OFFICIAL [T] (Root {_ratifiedManifest.ScoreLedgerRootSha256Hex[..12]}…) · Ready to mint & verify W3C VC 2.0.";
    }

    [RelayCommand]
    private void ExportAndVerifyFoliumCredential()
    {
        var winner = QualificationStandings.FirstOrDefault();
        if (winner is null)
            return;

        var manifest = _ratifiedManifest ?? new MatchRatificationManifest(
            MatchId: GodhaSampleArenaData.SampleMatchId,
            ChampionshipName: GodhaSampleArenaData.SampleChampionshipName,
            Category: "10m Air Rifle Junior",
            Venue: GodhaSampleArenaData.SampleVenue,
            RulePackId: _championshipEngine.RulePack.PackId,
            RulePackSha256Hex: _championshipEngine.RulePack.PackSha256Hex,
            LifecycleState: _championshipEngine.LifecycleState,
            ScoreLedgerRootSha256Hex: _championshipEngine.CurrentChainTipHashHex,
            VerifiedEventCount: _championshipEngine.Events.Count,
            OfficerSignatures: [.. _championshipEngine.Signatures],
            RatifiedAtUtc: DateTimeOffset.UtcNow);

        var export = FoliumCredentialBridgeService.ExportVerifiedAchievement(
            manifest,
            winner,
            finalsTotalTenths: 2528,
            medalLabel: "GOLD",
            athleteFoliumDid: "did:folium:ananya-ker-1042");

        if (!export.Succeeded || export.CredentialJson is null)
        {
            FoliumExportStatus =
                $"REFUSED ({export.RefusalCode}): {export.RefusalReason} Resolve #P-04 & co-sign on Championships Desk first.";
            return;
        }

        var verified = FoliumCredentialBridgeService.VerifyExportedCredentialOffline(export.CredentialJson);
        var tamperedRejected = !FoliumCredentialBridgeService.VerifyExportedCredentialOffline(
            export.CredentialJson.Replace(winner.TotalDisplay, "699.9", StringComparison.Ordinal));

        FoliumExportStatus = verified && tamperedRejected
            ? $"VERIFIED OFFLINE · W3C VC 2.0 {export.CredentialId} · SHA256:{export.PayloadSha256Hex?[..14]}… · Tamper Check PASSED · 0 [A] Notes."
            : "Verification failed — inspect local signing key.";
    }

    [RelayCommand]
    private void VerifyConnectCertificate()
    {
        var code = ConnectCertificateQuery?.Trim() ?? string.Empty;
        var resp = _connectService.VerifyCredentialByExactCode(
            "puliyanmakkal-shotokan",
            code,
            _connectPublishableKey,
            DefaultPuliyanmakkalOrigin);

        if (resp.StatusCode == 200 && resp.Body is { } c)
        {
            ConnectVerificationSummary =
                $"[{c.Status}] {c.CertificateCode} · {c.DisplayName} ({c.DisplayNameMode}) · {c.RankOrAwardTitle} · {c.BranchName} · {c.ExaminerSigners.Length} Examiners · godha://org/{c.TenantSlug}";
        }
        else if (resp.StatusCode == 404)
        {
            ConnectVerificationSummary =
                $"NOT_FOUND: Exact certificate code '{code}' is not registered for puliyanmakkal-shotokan (no directory browsing permitted).";
        }
        else
        {
            ConnectVerificationSummary =
                $"ERR {resp.StatusCode} ({resp.ErrorCode}): {resp.ErrorDetail}";
        }
    }

    [RelayCommand]
    private void BookSafePracticeSlot()
    {
        var slot = new FacilitySlotBooking(
            BookingId: "bk-pistol-bay-b-1600",
            FacilityId: "fac-pistol-b",
            FacilityLabel: "10m Pistol · Bay B (6L)",
            CohortOrRelayName: "Junior Open Practice",
            StartUtc: new DateTimeOffset(2026, 12, 29, 10, 30, 0, TimeSpan.Zero),
            EndUtc: new DateTimeOffset(2026, 12, 29, 12, 0, 0, TimeSpan.Zero),
            StatusTag: "CONFIRMED",
            AssignedEquipmentId: "eq-est-04");

        var (accepted, reason) = _centreService.TryBookSlot(slot, SampleArenaToday);
        FacilityBookingFeedback = accepted
            ? "BOOKED: 10m Pistol Bay B (16:00–17:30 IST · EST-04 verified). Click again to test zero double-booking guard."
            : $"BLOCKED (Zero Double-Booking): {reason}";
    }

    [RelayCommand]
    private void AttemptExpiredCylinderBooking()
    {
        var slot = new FacilitySlotBooking(
            BookingId: $"bk-unsafe-{Guid.NewGuid():N}",
            FacilityId: "fac-rifle-a-l04",
            FacilityLabel: "10m Range · Lane 04",
            CohortOrRelayName: "Junior Rifle Intake",
            StartUtc: new DateTimeOffset(2026, 12, 29, 12, 30, 0, TimeSpan.Zero),
            EndUtc: new DateTimeOffset(2026, 12, 29, 13, 30, 0, TimeSpan.Zero),
            StatusTag: "PENDING",
            AssignedEquipmentId: "eq-cyl-14");

        var (accepted, reason) = _centreService.TryBookSlot(slot, SampleArenaToday);
        FacilityBookingFeedback = accepted
            ? "Unexpected: expired cylinder booking succeeded."
            : $"SAFETY LOCK ENFORCED: {reason}";
    }

    [RelayCommand]
    private void SimulateWorkloadSpike()
    {
        _acuteLoadUnits = Math.Min(980, _acuteLoadUnits + 120);
        ActiveAcwr = ComputeAcwrEvaluation(_acuteLoadUnits);
        ActiveAcwrNumeric = ActiveAcwr.AcwrHundredths / 100d;
    }

    [RelayCommand]
    private void ResetOptimalWorkload()
    {
        _acuteLoadUnits = 620;
        ActiveAcwr = ComputeAcwrEvaluation(_acuteLoadUnits);
        ActiveAcwrNumeric = ActiveAcwr.AcwrHundredths / 100d;
    }

    [RelayCommand]
    private async Task RunMemKernelTrustSelfTestAsync()
    {
        if (_disposed)
            return;

        const string key = "match.state-68th.KER-1042.qual";
        var ct = _lifetimeCts.Token;
        var toolRes = await _memKernel.RecordRatifiedMatchScoreAsync(
            key,
            $"Ananya Nair · 10m Air Rifle · {LeaderBannerSummary}",
            $"match:{GodhaSampleArenaData.SampleMatchId}",
            ct);

        var attackRes = await _memKernel.RecordProvisionalCoachingNoteAsync(
            key,
            "AI Coach attempted overwrite to 640.0",
            "self-test-assistant",
            ct);

        MemKernelGuardStatus = toolRes.Accepted && !attackRes.Accepted
            ? $"TRUST RING VERIFIED: [T] write accepted; [A] overwrite REFUSED ({attackRes.RefusalCode ?? "trust_ring_violation"}) · Native={_memKernel.IsNativeBackendActive}."
            : "MemKernel trust-ring self-test returned unexpected result.";
    }

    [RelayCommand]
    private async Task SendAskAvaAsync()
    {
        if (_disposed || string.IsNullOrWhiteSpace(AskAvaPrompt))
            return;

        var q = AskAvaPrompt.Trim();
        var brief = await _memKernel.BuildCoachingBriefAsync(q, tokenBudget: 800, _lifetimeCts.Token);
        var reply =
            $"MemKernel Brief ({brief.UserRules.Length} [U] · {brief.ToolFacts.Length} [T] · {brief.AssistantNotes.Length} [A]):\n" +
            $"For \"{q}\" — ACWR sits at {ActiveAcwr.AcwrDisplay} ({ActiveAcwr.ZoneLabel}). Add a 90s breath reset between Series 4 and Series 5; official scores [T] remain immutable. (on-device coaching)";

        var (passed, _) = TrainingCentreAndPerformanceService.AuditCoachingText(reply);
        AskAvaResponse = passed
            ? reply
            : "Coaching guardrail blocked unsafe response phrasing; consult a qualified coach or physiotherapist.";
        AskAvaPrompt = string.Empty;
    }

    private async Task SeedInitialMemKernelAsync(SportRulePack issfPack, CancellationToken ct)
    {
        try
        {
            await _memKernel.SeedFederationRulesAsync(issfPack, ActiveLanguageCode, ct).ConfigureAwait(false);
            await _memKernel.RecordRatifiedMatchScoreAsync(
                "match.state-68th.KER-1042.qual",
                "Ananya Nair · 10m Air Rifle · 631.4 (48x) · Rank #1",
                $"match:{GodhaSampleArenaData.SampleMatchId} · root:{_championshipEngine.CurrentChainTipHashHex[..16]}",
                ct).ConfigureAwait(false);
        }
        catch (OperationCanceledException)
        {
            // Clean shutdown cancellation
        }
    }

    private async Task RecordRatifiedManifestAsync(MatchRatificationManifest manifest, CancellationToken ct)
    {
        try
        {
            await _memKernel.RecordRatifiedMatchScoreAsync(
                $"match.{manifest.MatchId}.ratified",
                $"{manifest.ChampionshipName} · Root {manifest.ScoreLedgerRootSha256Hex[..16]} · {manifest.OfficerSignatures.Length} Signers",
                $"ratified:{manifest.MatchId}",
                ct).ConfigureAwait(false);
        }
        catch (OperationCanceledException)
        {
            // Clean shutdown cancellation
        }
    }

    private void SeedConnectSampleCredentials()
    {
        var shotokanPack = ShotokanKarateEngine.LoadDefaultEmbeddedPack();
        var shihanSig = new OfficerSignature("ChiefInstructor", "PSK-SHIHAN-01", "Shihan Puliyanmakkal", "key-shihan-01", "aa11bb22", new DateTimeOffset(2026, 12, 20, 9, 0, 0, TimeSpan.Zero));
        var senseiSig = new OfficerSignature("BranchSensei", "PSK-SENSEI-02", "Sensei Rajesh Nair", "key-sensei-02", "cc33dd44", new DateTimeOffset(2026, 12, 20, 9, 5, 0, TimeSpan.Zero));

        _connectService.RegisterRatifiedBeltCredential(new RatifiedBeltCredentialRecord(
            CertificateCode: SampleMinorCertCode,
            TenantId: "org-psk-001",
            TenantSlug: "puliyanmakkal-shotokan",
            BranchId: "dojo-hombu",
            BranchName: "Hombu Main Dojo",
            AthleteId: "ath-psk-minor-42",
            AthleteFullName: "Aarav Menon",
            IsMinor: true,
            DisplayNameMode: PublicDisplayNameMode.InitialsOnly,
            RankCode: "KYU-1",
            RankDisplayTitle: "1st Kyu Brown Belt",
            DisciplinePackId: shotokanPack.PackId,
            SyllabusPackSha256: shotokanPack.PackSha256Hex,
            LedgerRootSha256: "9e4b82c1a0f7e5d2c4b6a890123456789abcdef0123456789abcdef01234f09d",
            IssuerDidWeb: "did:web:puliyanmakkalshotokankarate.org",
            BitstringStatusListUrl: "https://connect.godha.app/connect/v1/tenants/puliyanmakkal-shotokan/status/bitstring/2026",
            BitstringStatusListIndex: 42,
            BitstringStatusListVersion: "2026.1",
            ExaminerSignatures: [shihanSig, senseiSig],
            RatifiedAtUtc: new DateTimeOffset(2026, 12, 20, 9, 10, 0, TimeSpan.Zero)));
    }

    private static AcwrWorkloadEvaluation ComputeAcwrEvaluation(int acuteLoad) =>
        TrainingCentreAndPerformanceService.EvaluateAcwrWorkload(new AthleteReadinessSnapshot(
            AthleteId: "KER-1042",
            AthleteName: "Ananya Nair",
            Acute7DayLoadUnits: acuteLoad,
            Chronic28DayWeeklyAverageUnits: 574,
            SleepMinutes: 486,
            HydrationPercent: 100,
            SelfReportedSorenessOutOf10: acuteLoad > 800 ? 6 : 2));

    private void SyncProtestAndRatificationState()
    {
        var open = _championshipEngine.Protests.FirstOrDefault(p => p.Status == JuryProtestStatus.Open);
        var latest = _championshipEngine.Protests.LastOrDefault();
        HasOpenProtest = open is not null;
        IsMatchRatified = _championshipEngine.LifecycleState == MatchLifecycleState.RatifiedOfficial;

        if (open is not null)
        {
            ActiveProtestBadge = $"OPEN · {open.RuleClause}";
            ActiveProtestDescription =
                $"Lane {open.LaneNumber:D2} · {open.ClaimedSummary}\nFrozen Ledger Tip: {open.FrozenChainTipHash[..12]}… · Upholding appends immutable SUPERSEDES record.";
            ProtestStatusSummary = $"Protest #{open.ProtestId} OPEN (Lane {open.LaneNumber:D2} · {open.RuleClause}) — Awaiting Jury Adjudication";
        }
        else if (latest is not null)
        {
            var verb = latest.Status == JuryProtestStatus.Upheld ? "UPHELD · SUPERSEDES" : "DISMISSED";
            ActiveProtestBadge = $"{verb} · #{latest.ProtestId}";
            ActiveProtestDescription =
                $"{latest.ResolutionNote} (Adjudicator: {latest.AdjudicatorId}). Zero open protests remaining.";
            ProtestStatusSummary = $"Protest #{latest.ProtestId} {verb} by {latest.AdjudicatorId} — Ready for Dual-Key Official Ratification";
        }

        JurySignerStatusText = IsMatchRatified
            ? "SIGNED · RATIFIED_OFFICIAL [T]"
            : HasOpenProtest
                ? "AWAITING #P-04 RULING"
                : "READY TO CO-SIGN & RATIFY";

        OnPropertyChanged(nameof(CanRatifyMatch));
        OnPropertyChanged(nameof(MatchLifecycleState));
    }

    private void SeedEquipmentAndPhases()
    {
        EquipmentLedger.Add(_centreService.RegisterEquipment(
            "eq-cyl-14", "CYL-14", "Walther 300-Bar Air Cylinder #CYL-14", "Compressed Air Cylinder",
            new DateOnly(2026, 12, 12), "Hydro-test expired 12 Dec 2026 · Auto-blocked from lane booking", SampleArenaToday));
        EquipmentLedger.Add(_centreService.RegisterEquipment(
            "eq-est-04", "EST-04", "SIUS / EST Optical Target Lane 04", "Electronic Target",
            new DateOnly(2027, 11, 30), "Zero-calibrated 06:00 IST · 0.02mm tolerance verified", SampleArenaToday));
        EquipmentLedger.Add(_centreService.RegisterEquipment(
            "eq-lot-449b", "LOT-449B", "RWS R10 Match 4.49mm Pellet Batch", "Consumable Batch",
            new DateOnly(2028, 6, 30), "Best R50 group 1.38mm on Rifle #AR-09 (Ananya)", SampleArenaToday));

        foreach (var phase in GodhaSampleArenaData.SampleMacrocyclePhases())
            MacrocyclePhases.Add(phase);
        foreach (var cue in GodhaSampleArenaData.SampleCoachingCues())
            CoachingCues.Add(cue);
    }

    private void RefreshTelemetryViews()
    {
        var check = _championshipEngine.VerifyCurrentChain();
        LedgerIntegrityBadge = check.IsIntact
            ? $"SHA-256 CHAIN INTACT · {check.VerifiedEventCount} EVENTS · OFFLINE"
            : $"INTEGRITY ALERT · {check.FailureReason}";

        AnanyaLaneShots = _championshipEngine.Events
            .Where(e => string.Equals(e.AthleteId, "KER-1042", StringComparison.Ordinal))
            .ToList();

        QualificationStandings.Clear();
        foreach (var st in _championshipEngine.ComputeQualificationStandings(GodhaSampleArenaData.SampleRoster()))
            QualificationStandings.Add(st);

        if (QualificationStandings.FirstOrDefault() is { } leader)
        {
            LeaderBannerSummary = $"TOTAL {leader.TotalDisplay} · {leader.InnerTens}x · RANK #{leader.Rank}";
            LeaderLiveTelemetryHeadline =
                $"Lane 04 · {leader.AthleteName} — Shot {AnanyaLaneShots.Count}: {LatestShotDisplay}  (Total {leader.TotalDisplay} · {leader.InnerTens}x)";

            if (leader.SeriesTotalsTenths.Length >= 6)
            {
                Series1Display = new FixedPointTenths(leader.SeriesTotalsTenths[0]).ToDecimalString();
                Series2Display = new FixedPointTenths(leader.SeriesTotalsTenths[1]).ToDecimalString();
                Series3Display = new FixedPointTenths(leader.SeriesTotalsTenths[2]).ToDecimalString();
                Series4Display = new FixedPointTenths(leader.SeriesTotalsTenths[3]).ToDecimalString();
                Series5Display = new FixedPointTenths(leader.SeriesTotalsTenths[4]).ToDecimalString();
                Series6Display = new FixedPointTenths(leader.SeriesTotalsTenths[5]).ToDecimalString();
                LeaderSeriesSummary =
                    $"Qual Rank #{leader.Rank} · Series {Series1Display} / {Series2Display} / {Series3Display} / {Series4Display} / {Series5Display} / {Series6Display} · {(IsMatchRatified ? "RATIFIED [T]" : "Dual-Key Ready")}";
            }
        }

        FinalsLadder.Clear();
        foreach (var f in _championshipEngine.ComputeFinalsEliminationLadder(GodhaSampleArenaData.SampleFinalsShot18()))
            FinalsLadder.Add(f);
    }

    private void InitializeNavigation()
    {
        PrimaryNavItems.Add(new SpatialNavItem { Id = "home", Label = "Command Home", IconId = "home", Badge = "4", IsActive = true });
        PrimaryNavItems.Add(new SpatialNavItem { Id = "centre", Label = "Training Centre", IconId = "calendar", Badge = "18" });
        PrimaryNavItems.Add(new SpatialNavItem { Id = "range", Label = "Escores Range", IconId = "focus", Badge = "LIVE" });
        PrimaryNavItems.Add(new SpatialNavItem { Id = "championships", Label = "Championships", IconId = "flag", Badge = "2" });
        PrimaryNavItems.Add(new SpatialNavItem { Id = "lab", Label = "Performance Lab", IconId = "chart", Badge = "28" });
        PrimaryNavItems.Add(new SpatialNavItem { Id = "vault", Label = "Verified Vault", IconId = "shield", Badge = "14" });

        CollectionItems.Add(new SpatialCollectionItem { Id = "rifle10m", Label = "10m Air Rifle · Range A", Meta = "8L" });
        CollectionItems.Add(new SpatialCollectionItem { Id = "pistol10m", Label = "10m Air Pistol · Range B", Meta = "6L" });
        CollectionItems.Add(new SpatialCollectionItem { Id = "athletics", Label = "Athletics · 400m Track", Meta = "12" });
        CollectionItems.Add(new SpatialCollectionItem { Id = "kalari", Label = "Kalaripayattu · Kalari", Meta = "9" });
        CollectionItems.Add(new SpatialCollectionItem { Id = "shotokan", Label = "Shotokan · Connect", Meta = "PSK" });
    }

    private void LoadRulePacksAndLanguages()
    {
        foreach (var p in _packRegistry.AllPacks)
            InstalledRulePacks.Add(p);
        foreach (var l in _packRegistry.GetIssf10mPack().Languages)
            AvailableLanguages.Add(l);
    }

    private void BuildQuickSearchCatalog()
    {
        _quickSearchCatalog.AddRange(
        [
            new QuickSearchMatch("Ananya Nair · Lane 04 (631.4 · 48x)", "10m Air Rifle Qualification Leader · Live Escores 10.9 Target Plot", "RANGE", "range"),
            new QuickSearchMatch("Jury Protest #P-04 · Riya Patel (Lane 06)", "ISSF 6.17.4 Gauge Verification · Dual-Key Official Ratification", "FINALS", "championships"),
            new QuickSearchMatch("Cylinder #CYL-14 · Hydro-Test Safety Hold", "Walther 300-Bar Cylinder Expired · Multi-Sport Facility Scheduler", "CENTRE", "centre"),
            new QuickSearchMatch("ACWR 1.08 Optimal · Malayalam Svara-TTS", "Biomechanics Pose Cues · 28-Day Workload Corridor & Indic Audio", "LAB", "lab"),
            new QuickSearchMatch("Folium W3C VC 2.0 Credential Exporter", "Dual-Signed Ratified Proof · MemKernel U > T > A Trust Guard", "VAULT", "vault"),
            new QuickSearchMatch("Puliyanmakkal Shotokan Karate · PSK-2026-KYU1-0042", "Godha Connect Exact-Code Belt Verifier · DPDP <18 InitialsOnly", "CONNECT", "vault"),
            new QuickSearchMatch("CNSA 2.0 Encrypted Backups, What's New & Terms", "Change Backup Destination (Local/iCloud/Google Drive/OneDrive/Custom) or Review Terms", "SETTINGS", "settings"),
        ]);
    }

    private string BuildBackupSnapshotJson()
    {
        var snapshot = new
        {
            schema = "godha.pqc.backup.snapshot.v1",
            appVersion = CurrentAppVersion,
            activeDiscipline = ActiveDisciplineContext,
            activeLanguage = ActiveLanguageCode,
            matchId = GodhaSampleArenaData.SampleMatchId,
            matchLifecycleState = MatchLifecycleState.ToString(),
            ledgerTipSha256 = _championshipEngine.CurrentChainTipHashHex,
            verifiedScoreEvents = _championshipEngine.Events.Count,
            acwrHundredths = ActiveAcwr.AcwrHundredths,
            backupProvider = SelectedBackupProvider.ToString(),
            backupCadence = SelectedBackupCadence.ToString(),
            capturedAtUtc = DateTimeOffset.UtcNow.ToString("O"),
        };
        return JsonSerializer.Serialize(snapshot);
    }

    private void RefreshOnboardingAndBackupSummaries()
    {
        var state = _onboardingCoordinator.CurrentState;
        var providerName = GodhaOnboardingCoordinator.FormatProviderDisplayName(state.BackupProvider);
        var pathNote = state.BackupProvider == InnvtBackupProvider.CustomFolder && !string.IsNullOrWhiteSpace(state.BackupCustomPath)
            ? $" · {state.BackupCustomPath}"
            : string.Empty;
        ActiveBackupDirectoryPath = _onboardingCoordinator.ResolveTargetBackupDirectory(
            state.BackupProvider,
            state.BackupCustomPath,
            out _);
        BackupDestinationSummary =
            $"{providerName}{pathNote} · Schedule: {state.BackupCadence} · CNSA 2.0 (ML-KEM-1024 + AES-256-GCM + ML-DSA-87)";
        TermsAcceptanceSummary = state.TermsAcceptedVersion is { Length: > 0 } ver
            ? $"Accepted Terms & Fair-Play Privacy ({ver}) · Last Seen Release: v{state.LastSeenAppVersion ?? CurrentAppVersion}"
            : $"Terms & Fair-Play Privacy ({GodhaOnboardingContentCatalog.CurrentTermsVersion}) · Pending First-Run Acceptance";
    }

    private void FilterQuickSearch(string query)
    {
        QuickSearchResults.Clear();
        var q = query?.Trim() ?? string.Empty;
        foreach (var item in _quickSearchCatalog)
        {
            if (q.Length == 0 ||
                item.Title.Contains(q, StringComparison.OrdinalIgnoreCase) ||
                item.Subtitle.Contains(q, StringComparison.OrdinalIgnoreCase) ||
                item.CategoryBadge.Contains(q, StringComparison.OrdinalIgnoreCase))
            {
                QuickSearchResults.Add(item);
            }
        }
    }

    private void RaiseVisibilityChanged()
    {
        OnPropertyChanged(nameof(IsCommandHomeVisible));
        OnPropertyChanged(nameof(IsTrainingCentreVisible));
        OnPropertyChanged(nameof(IsEscoresRangeVisible));
        OnPropertyChanged(nameof(IsChampionshipsVisible));
        OnPropertyChanged(nameof(IsPerformanceLabVisible));
        OnPropertyChanged(nameof(IsVaultOrSettingsVisible));
    }

    /// <summary>
    /// Bounded non-blocking shutdown participant hook for Innvt Framework's
    /// <c>DesktopShutdownDrainCoordinator</c> (&lt;= 150 ms drain budget).
    /// </summary>
    public async ValueTask DrainForShutdownAsync(CancellationToken cancellationToken = default)
    {
        _ = cancellationToken;
        if (_disposed)
            return;

        _disposed = true;
        try
        {
            _lifetimeCts.Cancel();
        }
        catch (ObjectDisposedException)
        {
            // Already disposed
        }
        _lifetimeCts.Dispose();
        _onboardingCoordinator.Dispose();
        await _memKernel.DisposeAsync().ConfigureAwait(false);
    }

    /// <summary>
    /// Instant non-blocking shutdown cleanup (&lt; 5 ms): cancels background async work and initiates
    /// non-blocking MemKernel release so macOS Cmd+Q and Red Close never block or stall.
    /// </summary>
    public void Dispose()
    {
        if (_disposed)
            return;

        _disposed = true;
        try
        {
            _lifetimeCts.Cancel();
        }
        catch (ObjectDisposedException)
        {
            // Already disposed
        }
        _lifetimeCts.Dispose();
        _onboardingCoordinator.Dispose();
        _ = _memKernel.DisposeAsync();
    }
}
