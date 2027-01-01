// SPDX-License-Identifier: Apache-2.0
// Copyright 2026 Godha Foundation contributors.

using Innvt.Framework.Contracts.Onboarding;

namespace Godha.Core.Services;

/// <summary>
/// Canonical Wave 37 visual-first onboarding, Google-style calm Terms &amp; Fair-Play Privacy
/// highlights + legal document copy, and version-gated "What's New" content catalog for
/// <b>Godha</b> (*ഗോദ* — *"Achieve beyond your imagination."*).
/// Shared across both <c>LocalSource</c> (private Framework controls) and <c>OpenSource</c>
/// (Apache-2.0 <c>Innvt.Framework.Contracts</c> / <c>InnvtOssOnboardingView</c>) builds.
/// </summary>
public static class GodhaOnboardingContentCatalog
{
    public const string CurrentAppVersion = "0.1.0";
    public const string CurrentTermsVersion = "2027-01-01-v1";
    public const string AppDisplayName = "Godha";
    public const string AppFolderName = "Godha";
    public const string Tagline = "Achieve beyond your imagination.";
    public const string WelcomeHeadline = "Welcome to Godha";
    public const string WelcomeSubtitle =
        "Local-first sports training centres, precision 10.9 championships, and Godha Connect — encrypted on your device by default, with optional cloud sync whenever you choose.";

    public const string TermsSummary =
        "Local-first and encrypted on your device. Review Terms & Fair-Play Privacy.";

    public const string FullTermsUrl = "https://godha.innvt.in/legal/terms";
    public const string PrivacyUrl = "https://godha.innvt.in/legal/privacy";

    public const string FullAgreementText =
        "Godha Terms of Service, Athlete Data Protection & Fair-Play Privacy\n" +
        "Effective Version: 2027-01-01 · Official Legal Reference: https://godha.innvt.in/legal/terms\n\n" +
        "1. Local-First Athlete & Academy Ownership: Training logs, facility schedules, ACWR readiness metrics, SQLCipher 4.19.0 encrypted databases, and competition ledgers stay on devices you control by default with no forced cloud sign-in, no advertising, and no third-party data brokerage.\n\n" +
        "2. Fair-Play Competition Integrity (MemKernel U > T > A): Official qualification/finals scores and martial-arts grading ledgers use exact fixed-point integer arithmetic and append-only SHA-256 hash chains. On-device AI coaching insights [A] are strictly advisory and can never overwrite ratified official records [T] or federation rules [U].\n\n" +
        "3. India DPDP Act 2023 Minor Safeguards: Publicly verifiable credentials for athletes under 18 default fail-closed to InitialsOnly unless explicit, revocable guardian consent is recorded by the issuing academy or federation.\n\n" +
        "4. Optional Connected Services — Always Your Choice: Optional federation & academy publishing via Godha Connect (exact-code belt and podium verification) and upcoming optional Innvt One encrypted cloud sync (delivered exclusively through Innvt Framework) activate only when you explicitly turn them on.\n\n" +
        "5. User-Controlled Post-Quantum Backups & Portability: Encrypted backups (FIPS 203 ML-KEM-1024 + AES-256-GCM + FIPS 204 ML-DSA-87) remain free on This Device, Apple iCloud Drive, Google Drive, Microsoft OneDrive, or any folder you trust. You may export, verify, or remove your local data at any time.\n\n" +
        "6. Full Legal Documentation: Read the complete Terms of Service and Privacy Policy online anytime at https://godha.innvt.in/legal/terms and https://godha.innvt.in/legal/privacy.";

    public static IReadOnlyList<InnvtContractTermsHighlight> ContractTermsHighlights { get; } = Array.AsReadOnly(
    [
        new InnvtContractTermsHighlight(
            IconGlyph: "lock-filled",
            Title: "Local-first & encrypted by default",
            Summary: "Training logs, athlete readiness, and official 10.9 ledgers stay encrypted on your device with no forced sign-in."),
        new InnvtContractTermsHighlight(
            IconGlyph: "verified-user-filled",
            Title: "Fair-play & minor athlete safeguards",
            Summary: "Official scores stay isolated from advisory AI (U > T > A), and minor credentials default to InitialsOnly under DPDP."),
        new InnvtContractTermsHighlight(
            IconGlyph: "devices",
            Title: "Optional Godha Connect & Innvt One",
            Summary: "Federation verification via Godha Connect and upcoming Innvt One encrypted cloud sync activate only when you choose them."),
        new InnvtContractTermsHighlight(
            IconGlyph: "save",
            Title: "Encrypted backups you control",
            Summary: "Keep free CNSA 2.0 encrypted backups on this device, iCloud Drive, Google Drive, OneDrive, or any folder you trust."),
    ]);

    public static InnvtContractTermsSummaryOptions ContractTermsSummaryOptions { get; } = new(
        SummaryText: TermsSummary,
        FullTermsBody: FullAgreementText,
        FullTermsUrl: FullTermsUrl,
        Highlights: ContractTermsHighlights);

    public static IReadOnlyList<InnvtContractStoryItem> ContractStoryItems { get; } = Array.AsReadOnly(
    [
        new InnvtContractStoryItem(
            Title: "Training Centres & Athlete Dev",
            Subtitle: "Zero double-booking, equipment safety holds, and ACWR workload corridors — local-first by default.",
            IconKey: "calendar"),
        new InnvtContractStoryItem(
            Title: "Escores 10.9 & Dual-Key Jury",
            Subtitle: "Fixed-point tenths scoring, SHA-256 ledgers, and immutable championship protest adjudication.",
            IconKey: "focus"),
        new InnvtContractStoryItem(
            Title: "Godha Connect & Folium Proofs",
            Subtitle: "Composite Ed25519 + ML-DSA-87 belt & podium credentials, plus optional cloud sync and PQC backups.",
            IconKey: "shield"),
    ]);

    public static InnvtContractWhatsNewRelease GetContractWhatsNewRelease(string appVersion = CurrentAppVersion)
    {
        var version = string.IsNullOrWhiteSpace(appVersion) ? CurrentAppVersion : appVersion.Trim();
        return new InnvtContractWhatsNewRelease(
            Version: version,
            Headline: "Calm championship setup, draggable glass overlays, post-quantum backups, and verified athlete credentials.",
            Highlights: Array.AsReadOnly(
            [
                new InnvtContractWhatsNewHighlight(
                    Title: "Calm Setup & Clear Privacy Sheet",
                    Summary: "Move setup, recovery, and update windows freely and scan plain-English Terms & Fair-Play Privacy highlights anytime.",
                    IconKey: "focus"),
                new InnvtContractWhatsNewHighlight(
                    Title: "User-Controlled CNSA 2.0 Backups",
                    Summary: "Back up encrypted vaults on this device or via iCloud Drive, Google Drive, OneDrive, or any folder with ML-KEM-1024 + ML-DSA-87.",
                    IconKey: "storage"),
                new InnvtContractWhatsNewHighlight(
                    Title: "Godha Connect & Folium Proofs",
                    Summary: "Mint and verify dual-signed Ed25519 + ML-DSA-87 W3C VC 2.0 championship and Shotokan belt credentials locally or via Godha Connect.",
                    IconKey: "shield"),
            ]),
            TechnicalNotes:
                "• Shared 4-stage zero-flash startup gate (StartupRecovery → FirstTimeOnboarding → WhatsNew → Workspace) with draggable overlay chrome.\n" +
                "• Automatic zero-loss SQLCipher migrations with verified temporary snapshot cleanup and CNSA 2.0 hybrid backups (INNVTKE1: ML-KEM-1024 + HKDF-SHA-512 + AES-256-GCM + ML-DSA-87).\n" +
                "• SNV-207 hardened unbound athlete subject URIs (urn:godha:athlete:{tenantSlug}:{athleteId}) and explicit CSPRNG examiner key guards.");
    }
}

/// <summary>
/// Pure Apache-2.0 OpenSource-mode onboarding gate &amp; backup adapter backed directly by
/// <see cref="InnvtContractOnboardingGate"/> and <see cref="FileInnvtContractOnboardingStore"/>,
/// guaranteeing <c>InnvtFrameworkMode=OpenSource</c> builds and executes cleanly without private Framework assemblies.
/// </summary>
public sealed class GodhaOssOnboardingAdapter
{
    private readonly IInnvtContractOnboardingStore _store;
    private readonly InnvtContractOnboardingGate _gate;

    public GodhaOssOnboardingAdapter(IInnvtContractOnboardingStore store)
    {
        ArgumentNullException.ThrowIfNull(store);
        _store = store;
        _gate = new InnvtContractOnboardingGate(store);
    }

    public static GodhaOssOnboardingAdapter CreateFileBacked(string stateDirectory) =>
        new(new FileInnvtContractOnboardingStore(stateDirectory));

    public static bool RequiresInitialTermsAcceptance(string? acceptedTermsVersion) =>
        InnvtContractOnboardingGate.RequiresInitialTermsAcceptance(acceptedTermsVersion);

    public InnvtContractStartupRoute EvaluateStartupRoute(
        string currentAppVersion = GodhaOnboardingContentCatalog.CurrentAppVersion,
        bool hasWhatsNewContent = true) =>
        _gate.EvaluateStartupRoute(currentAppVersion, hasWhatsNewContent);

    public void ResetForFreshStart() => _gate.ResetForFreshStart();

    public InnvtContractOnboardingState CompleteOnboarding(
        InnvtContractBackupProvider provider,
        InnvtContractBackupCadence cadence = InnvtContractBackupCadence.Daily,
        string? customBackupDirectory = null,
        string currentAppVersion = GodhaOnboardingContentCatalog.CurrentAppVersion,
        string acceptedTermsVersion = GodhaOnboardingContentCatalog.CurrentTermsVersion,
        DateTimeOffset? updatedAtUtc = null)
    {
        if (provider == InnvtContractBackupProvider.InnvtOneFuture)
            throw new ArgumentException("Innvt One Cloud Sync is Coming Soon and cannot yet be persisted.", nameof(provider));
        if (provider == InnvtContractBackupProvider.CustomFolder && string.IsNullOrWhiteSpace(customBackupDirectory))
            throw new ArgumentException("CustomFolder requires a non-empty backup directory.", nameof(customBackupDirectory));

        var state = new InnvtContractOnboardingState(
            HasCompletedOnboarding: true,
            AcceptedTermsVersion: acceptedTermsVersion.Trim(),
            LastSeenAppVersion: currentAppVersion.Trim(),
            SelectedBackupProvider: provider,
            BackupCadence: cadence,
            CustomBackupDirectory: provider == InnvtContractBackupProvider.CustomFolder ? customBackupDirectory!.Trim() : null,
            UpdatedAtUtc: (updatedAtUtc ?? DateTimeOffset.UtcNow).ToUniversalTime());
        _store.Save(state);
        return state;
    }

    public InnvtContractOnboardingState MarkWhatsNewSeen(
        string currentAppVersion = GodhaOnboardingContentCatalog.CurrentAppVersion,
        DateTimeOffset? updatedAtUtc = null)
    {
        var existing = _store.TryLoad()
            ?? new InnvtContractOnboardingState(
                HasCompletedOnboarding: true,
                AcceptedTermsVersion: GodhaOnboardingContentCatalog.CurrentTermsVersion,
                LastSeenAppVersion: null,
                SelectedBackupProvider: InnvtContractBackupProvider.LocalOnly,
                BackupCadence: InnvtContractBackupCadence.Daily,
                CustomBackupDirectory: null,
                UpdatedAtUtc: (updatedAtUtc ?? DateTimeOffset.UtcNow).ToUniversalTime());

        var updated = existing with
        {
            LastSeenAppVersion = currentAppVersion.Trim(),
            UpdatedAtUtc = (updatedAtUtc ?? DateTimeOffset.UtcNow).ToUniversalTime(),
        };
        _store.Save(updated);
        return updated;
    }

    public static IReadOnlyList<InnvtContractBackupLocation> DetectAvailableLocations(string? userProfilePath = null) =>
        InnvtContractBackupDetector.DetectAvailableLocations(userProfilePath);
}
