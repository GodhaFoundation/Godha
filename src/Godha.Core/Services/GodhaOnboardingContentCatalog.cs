// SPDX-License-Identifier: Apache-2.0
// Copyright 2026 Godha Foundation contributors.

using Innvt.Framework.Contracts.Onboarding;

namespace Godha.Core.Services;

/// <summary>
/// Canonical Wave 33 visual-first onboarding, expandable Terms &amp; Fair-Play Privacy, and
/// version-gated "What's New" content catalog for <b>Godha</b> (*ഗോദ* — *"Achieve beyond your imagination."*).
/// Shared across both <c>LocalSource</c> (private Framework controls) and <c>OpenSource</c>
/// (Apache-2.0 <c>Innvt.Framework.Contracts</c> / <c>InnvtOssOnboardingView</c>) builds.
/// </summary>
public static class GodhaOnboardingContentCatalog
{
    public const string CurrentAppVersion = "0.1.0";
    public const string CurrentTermsVersion = "2026-12-30-v1";
    public const string AppDisplayName = "Godha";
    public const string AppFolderName = "Godha";
    public const string Tagline = "Achieve beyond your imagination.";
    public const string WelcomeHeadline = "Welcome to Godha";
    public const string WelcomeSubtitle =
        "Calm, offline-first training centres, athlete development, precision 10.9 scoring, and post-quantum verified credentials.";

    public const string TermsSummary =
        "Athlete data & official scores stay private on your device. Expand to read Terms & Fair-Play Privacy.";

    public const string FullAgreementText =
        "Godha Terms, Athlete Data Protection & Fair-Play Privacy (v2026-12-30)\n\n" +
        "1. Local-First Athlete & Academy Ownership: Training logs, ACWR readiness metrics, SQLCipher 4.19.0 encrypted vaults, and competition ledgers stay on devices you control with zero forced cloud sign-in or third-party tracking.\n\n" +
        "2. Fair-Play Competition Integrity (MemKernel U > T > A): Official qualification/finals scores and martial-arts grading ledgers use exact fixed-point integer arithmetic and append-only SHA-256 hash chains. AI coaching insights [A] are strictly advisory and can never overwrite ratified official records [T] or federation rules [U].\n\n" +
        "3. India DPDP Act 2023 Minor Safeguards: Publicly verifiable credentials for athletes under 18 default fail-closed to InitialsOnly unless explicit revocable guardian consent is recorded.\n\n" +
        "4. User-Controlled CNSA 2.0 Backups: Encrypted backups (FIPS 203 ML-KEM-1024 + AES-256-GCM + FIPS 204 ML-DSA-87) remain free on This Device, Apple iCloud Drive, Google Drive, Microsoft OneDrive, or any custom folder. Optional Innvt One Cloud Sync is Coming Soon as a future paid subscription delivered exclusively through Innvt Framework.";

    public static IReadOnlyList<InnvtContractStoryItem> ContractStoryItems { get; } = Array.AsReadOnly(
    [
        new InnvtContractStoryItem(
            Title: "Training Centres & Athlete Dev",
            Subtitle: "Zero double-booking, equipment safety holds, and ACWR workload corridors — 100% offline.",
            IconKey: "calendar"),
        new InnvtContractStoryItem(
            Title: "Escores 10.9 & Dual-Key Jury",
            Subtitle: "Fixed-point tenths scoring, SHA-256 ledgers, and immutable jury protests.",
            IconKey: "focus"),
        new InnvtContractStoryItem(
            Title: "Folium Verified & PQC Backups",
            Subtitle: "Composite Ed25519 + ML-DSA-87 credentials with encrypted backups you control.",
            IconKey: "shield"),
    ]);

    public static InnvtContractWhatsNewRelease GetContractWhatsNewRelease(string appVersion = CurrentAppVersion)
    {
        var version = string.IsNullOrWhiteSpace(appVersion) ? CurrentAppVersion : appVersion.Trim();
        return new InnvtContractWhatsNewRelease(
            Version: version,
            Headline: "Calm championship onboarding, post-quantum backups, and verified athlete portfolios.",
            Highlights: Array.AsReadOnly(
            [
                new InnvtContractWhatsNewHighlight(
                    Title: "Visual-First Championship Onboarding",
                    Summary: "Start calmly in seconds with Kinetic Volt Glassmorphism, visual feature cards, and collapsible Terms & Fair-Play Privacy.",
                    IconKey: "focus"),
                new InnvtContractWhatsNewHighlight(
                    Title: "WhatsApp-Style CNSA 2.0 Backups",
                    Summary: "Back up encrypted vaults locally or to iCloud Drive, Google Drive, OneDrive, or a custom folder with ML-KEM-1024 + ML-DSA-87.",
                    IconKey: "storage"),
                new InnvtContractWhatsNewHighlight(
                    Title: "Composite PQC Folium Credentials",
                    Summary: "Mint and offline-verify dual-signed Ed25519 + ML-DSA-87 W3C VC 2.0 championship and Shotokan belt proofs.",
                    IconKey: "shield"),
            ]),
            TechnicalNotes:
                "• Shared 3-state zero-flash startup gate (FirstRun → UpdateWhatsNew → Ready) backed by 0600 atomic state storage.\n" +
                "• CNSA 2.0 hybrid encrypted backup engine (INNVTKE1: ML-KEM-1024 + HKDF-SHA-512 + AES-256-GCM + ML-DSA-87 context 'godha-backup-v1').\n" +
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
