// SPDX-License-Identifier: MIT
// Copyright 2026 Godha / Innvt contributors.

using System.Collections.Immutable;
using System.Globalization;

namespace Godha.Core.Domain;

public enum TenantHierarchyMode
{
    AssociationToBranchDirect = 0,
    AssociationToRegionToBranch = 1,
}

public enum OrganizationRole
{
    OrgOwner = 0,
    ChiefInstructor = 1,
    BranchSensei = 2,
    Coach = 3,
    GradingExaminer = 4,
    Referee = 5,
    RangeOfficer = 6,
    JuryChair = 7,
    CentreAdmin = 8,
    AdultAthlete = 9,
    MinorAthlete = 10,
    Guardian = 11,
}

/// <summary>
/// India DPDP Act 2023 privacy tier governing public display formatting on external partner websites.
/// Minors (&lt;18) strictly default to <see cref="InitialsOnly"/> unless revocable [U] Guardian Consent elevates it.
/// </summary>
public enum PublicDisplayNameMode
{
    InitialsOnly = 0,
    FirstNameOnly = 1,
    FullNameWithGuardianConsent = 2,
    FullNameAdult = 3,
}

public enum ConnectApiKeyScope
{
    PublishableReadAndIntake = 0,
    SecretServerFull = 1,
}

public enum EnrollmentMode
{
    Trial = 0,
    Admission = 1,
    GradingCamp = 2,
}

public enum CredentialVerificationStatus
{
    Valid = 0,
    Revoked = 1,
    NotFound = 2,
}

public enum BeltSchemePreset
{
    TenKyuTenDan = 0,
    EightBeltKyuTenDan = 1,
    CustomKyuDan = 2,
}

public enum KarateRulesetFlag
{
    Wkf = 0,
    Jka = 1,
    HybridWkfJka = 2,
}

public enum KataScoringMode
{
    WkfFixedPointTenths = 0,
    FlagSystem = 1,
    BothSelectablePerEvent = 2,
}

public enum KumiteScoringModel
{
    WkfThreeTierPoints = 0,
    JkaShobuIppon = 1,
    JkaShobuSanbon = 2,
}

public enum KumitePenaltyLevel
{
    None = 0,
    Chukoku = 1,
    Keikoku = 2,
    HansokuChui = 3,
    Hansoku = 4,
}

public enum GodhaWebhookEventType
{
    BranchDirectoryUpdated = 0,
    BranchScheduleUpdated = 1,
    GradingRatified = 2,
    CertificateIssued = 3,
    CertificateRevoked = 4,
    TournamentBracketPublished = 5,
    TournamentResultsRatified = 6,
    EnrollmentSubmitted = 7,
}

/// <summary>Level 0 Tenant Root (Association / Federation).</summary>
public sealed record TenantOrganizationRecord(
    string TenantId,
    string TenantSlug,
    string OrganizationName,
    string? NativeName,
    string? Tagline,
    string? RegistrationNumber,
    ImmutableArray<string> Affiliations,
    ImmutableArray<string> ActiveDisciplines,
    string IssuerDidWeb,
    TenantHierarchyMode HierarchyMode,
    ImmutableArray<string> AllowedCorsOrigins,
    DateTimeOffset UpdatedAtUtc);

/// <summary>Optional Level 1 Region / State Council / Zone (bypassable in v1 per A1).</summary>
public sealed record TenantRegionRecord(
    string TenantId,
    string RegionCode,
    string DisplayName);

/// <summary>Level 2 Branch / Dojo / Training Centre / Range.</summary>
public sealed record TenantBranchRecord(
    string TenantId,
    string BranchId,
    string Name,
    string? RegionCode,
    string AddressLine,
    string City,
    string State,
    string? PostalCode,
    string CountryCode,
    string? LeadInstructorName,
    ImmutableArray<string> Disciplines,
    bool IsAcceptingEnrollments,
    string? PublicContactPhone);

/// <summary>Level 3 Staff / Sensei / Instructor / Coach (publicly visible ONLY when OptedInPublic == true).</summary>
public sealed record TenantInstructorRecord(
    string TenantId,
    string InstructorId,
    string DisplayName,
    string RoleTitle,
    string RankTitle,
    ImmutableArray<string> BranchIds,
    ImmutableArray<string> DisciplinePackIds,
    bool OptedInPublic,
    string? VerifiedCredentialCode = null,
    string? BioSummary = null);

public sealed record TenantBatchScheduleRecord(
    string TenantId,
    string ScheduleId,
    string BranchId,
    string DisciplinePackId,
    string BatchTitle,
    string AgeGroup,
    string? BeltBand,
    ImmutableArray<string> DaysOfWeek,
    string StartTimeLocal,
    string EndTimeLocal,
    string Timezone,
    string? InstructorDisplayName,
    string AvailabilityStatus);

/// <summary>Revocable [U] Guardian Consent record under India DPDP Act 2023 for minors (&lt;18).</summary>
public sealed record DpdpGuardianConsentRecord(
    string GuardianFullName,
    string Relationship,
    string GuardianPhone,
    string? GuardianEmail,
    string DpdpNoticeVersion,
    bool ConsentGranted,
    PublicDisplayNameMode PublicDisplayNameMode,
    DateTimeOffset GrantedAtUtc,
    DateTimeOffset? RevokedAtUtc = null)
{
    public bool IsActive => ConsentGranted && RevokedAtUtc is null;
}

/// <summary>Level 4 Athlete / Student scoped strictly to (TenantId, BranchId).</summary>
public sealed record TenantAthleteRecord(
    string TenantId,
    string BranchId,
    string AthleteId,
    string FullName,
    bool IsMinor,
    DpdpGuardianConsentRecord? GuardianConsent,
    string CurrentRankCode,
    string? FoliumDid = null)
{
    public PublicDisplayNameMode ResolveEffectiveDisplayMode()
    {
        if (!IsMinor)
            return PublicDisplayNameMode.FullNameAdult;

        if (GuardianConsent is not { IsActive: true })
            return PublicDisplayNameMode.InitialsOnly;

        return GuardianConsent.PublicDisplayNameMode == PublicDisplayNameMode.FullNameAdult
            ? PublicDisplayNameMode.FullNameWithGuardianConsent
            : GuardianConsent.PublicDisplayNameMode;
    }
}

public sealed record EnrollmentIntakeRequest(
    EnrollmentMode Mode,
    string BranchId,
    string? ScheduleId,
    string DisciplinePackId,
    string PreferredLanguage,
    string ApplicantFullName,
    bool IsMinor,
    string AgeBand,
    string? ContactPhone,
    string? ContactEmail,
    string? PriorExperienceSummary,
    DpdpGuardianConsentRecord? GuardianConsent,
    bool DpdpNoticeAccepted);

public sealed record EnrollmentIntakeRecord(
    string EnrollmentId,
    string TenantId,
    string TenantSlug,
    string BranchId,
    string IdempotencyKey,
    EnrollmentMode Mode,
    string DisciplinePackId,
    string ApplicantFullName,
    bool IsMinor,
    bool GuardianConsentCaptured,
    PublicDisplayNameMode EffectiveDisplayMode,
    string Status,
    DateTimeOffset ReceivedAtUtc);

public sealed record BeltRankDefinition(
    int OrderIndex,
    string RankCode,
    string Tier,
    string DisplayName,
    string? JapaneseTitle,
    string BeltColorHex,
    string? StripeColorHex,
    int MinAgeYears,
    int MinTenureMonths,
    int MinMatHours,
    ImmutableArray<string> RequiredKatas,
    string KumiteRequirement,
    string MinimumExaminerRankCode,
    bool DualKeyExaminersRequired,
    bool EligibleForFoliumVcExport);

public sealed record ShotokanDisciplinePack(
    string SchemaVersion,
    string PackId,
    string Version,
    string DisciplineFamily,
    string TenantSlug,
    string OrganizationName,
    string? IssuerDidWeb,
    string RatificationStatus,
    string LineageStyle,
    bool DualKeyRatificationRequired,
    int MinimumExaminerSigners,
    ImmutableArray<string> RequiredDistinctExaminerRoles,
    BeltSchemePreset SchemePreset,
    ImmutableArray<BeltRankDefinition> Ranks,
    KarateRulesetFlag RulesetFlag,
    KataScoringMode KataMode,
    int KataJudgeCount,
    bool KataDropHighLow,
    int KataMinTenths,
    int KataMaxTenths,
    KumiteScoringModel KumiteModel,
    int BoutDurationSeconds,
    int JuniorBoutDurationSeconds,
    int IpponPoints,
    int WazaAriPoints,
    int YukoPoints,
    int? MercyGapPoints,
    bool SenshuEnabled,
    ImmutableArray<string> PenaltyLadder,
    bool RepechageEnabled,
    string PackSha256Hex);

/// <summary>
/// Append-only SHA-256 hash-chained official belt grading event (<c>[T]</c>).
/// Strictly integer fixed-point tenths (zero float/double).
/// </summary>
public sealed record GradingLedgerEvent(
    string EventId,
    string TenantId,
    string BranchId,
    string GradingSessionId,
    string AthleteId,
    string FromRankCode,
    string ToRankCode,
    int KihonTenths,
    int KataTenths,
    int KumiteTenths,
    bool Passed,
    string RulePackId,
    string RulePackSha256Hex,
    ImmutableArray<OfficerSignature> ExaminerSignatures,
    DateTimeOffset RecordedAtUtc,
    string PrevHashHex,
    string EntryHashHex)
{
    public int CompositeTenths => (KihonTenths + KataTenths + KumiteTenths) / 3;
    public string CompositeDisplay => new FixedPointTenths(CompositeTenths).ToDecimalString();
}

/// <summary>
/// Deterministic integer fixed-point tenths WKF Kata evaluation (0..100 per judge, zero float/double).
/// </summary>
public sealed record KataScoreEvaluation(
    string AthleteId,
    string KataName,
    ImmutableArray<int> JudgeScoresTenths,
    int? DroppedHighTenths,
    int? DroppedLowTenths,
    int CountedTotalTenths,
    int AverageTenths)
{
    public string TotalDisplay => new FixedPointTenths(CountedTotalTenths).ToDecimalString();
    public string AverageDisplay => new FixedPointTenths(AverageTenths).ToDecimalString();
}

/// <summary>
/// Deterministic Kumite bout state (zero float/double).
/// </summary>
public sealed record KumiteBoutState(
    string BoutId,
    string AkaAthleteId,
    string AoAthleteId,
    int AkaPoints,
    int AoPoints,
    string? SenshuHolderId,
    KumitePenaltyLevel AkaPenalty,
    KumitePenaltyLevel AoPenalty,
    bool IsFinished,
    string? WinnerAthleteId,
    string ResolutionReason);

public sealed record ConnectApiKeyRecord(
    string KeyId,
    string TenantSlug,
    string RawKeyValue,
    ConnectApiKeyScope Scope,
    ImmutableArray<string> AllowedOrigins);

public sealed record ConnectHttpResponse<T>(
    int StatusCode,
    T? Body,
    string? ETag = null,
    string? CacheControl = null,
    string? CacheTags = null,
    string? AccessControlAllowOrigin = null,
    string? ErrorCode = null,
    string? ErrorDetail = null);

public sealed record RatifiedBeltCredentialRecord(
    string CertificateCode,
    string TenantId,
    string TenantSlug,
    string BranchId,
    string BranchName,
    string AthleteId,
    string AthleteFullName,
    bool IsMinor,
    PublicDisplayNameMode DisplayNameMode,
    string RankCode,
    string RankDisplayTitle,
    string DisciplinePackId,
    string SyllabusPackSha256,
    string LedgerRootSha256,
    string IssuerDidWeb,
    string BitstringStatusListUrl,
    int BitstringStatusListIndex,
    string BitstringStatusListVersion,
    ImmutableArray<OfficerSignature> ExaminerSignatures,
    DateTimeOffset RatifiedAtUtc,
    DateTimeOffset? RevokedAtUtc = null,
    string? RevocationReasonCode = null,
    string? FoliumVcJson = null);

public sealed record PublicExaminerWitness(
    string Role,
    string OfficerDisplayName,
    string KeyFingerprint);

public sealed record CredentialVerificationResponse(
    CredentialVerificationStatus Status,
    string CertificateCode,
    string? TenantSlug,
    string? CredentialType,
    string? DisplayName,
    PublicDisplayNameMode? DisplayNameMode,
    string? RankOrAwardTitle,
    string? BranchName,
    string? DisciplinePackId,
    string? SyllabusPackSha256,
    DateTimeOffset? RatifiedAtUtc,
    DateTimeOffset? RevokedAtUtc,
    string? RevocationReasonCode,
    string? LedgerRootSha256,
    string? IssuerDidWeb,
    string? BitstringStatusListUrl,
    int? BitstringStatusListIndex,
    string? FoliumVc20ProofSuite,
    ImmutableArray<PublicExaminerWitness> ExaminerSigners);

public sealed record TournamentStandingRecord(
    int Rank,
    string DisplayName,
    PublicDisplayNameMode DisplayNameMode,
    string? BranchName,
    string ScoreDisplay,
    string StatusLabel);

public sealed record TournamentDivisionRecord(
    string DivisionId,
    string DivisionTitle,
    string Format,
    ImmutableArray<TournamentStandingRecord> Standings);

public sealed record TournamentBracketRecord(
    string TenantId,
    string TenantSlug,
    string EventId,
    string EventTitle,
    string DisciplinePackId,
    MatchLifecycleState LifecycleState,
    string LedgerRootSha256,
    ImmutableArray<TournamentDivisionRecord> Divisions,
    DateTimeOffset UpdatedAtUtc);

public sealed record SignedWebhookDelivery(
    string DeliveryId,
    GodhaWebhookEventType EventType,
    string EventName,
    string TenantSlug,
    long TimestampUnixSeconds,
    string Signature256Header,
    string RawJsonBody,
    ImmutableArray<string> CacheTags,
    bool ForceBitstringRefresh);

/// <summary>
/// Dual-key Composite <c>Ed25519 + ML-DSA-87</c> examiner signing descriptor anchored to a partner
/// <c>did:web</c> verification method fragment.
/// </summary>
public sealed record GodhaExaminerSigningKey(
    string Role,
    string OfficerDisplayName,
    string KeyFragment,
    byte[] Seed32,
    byte[] PublicKey32,
    string DidKey,
    byte[]? MlDsa87Seed32 = null,
    byte[]? MlDsa87PublicKey2592 = null);

/// <summary>
/// Individual examiner cryptographic co-signature entry in a Dual-Key Shotokan Belt W3C VC 2.0
/// carrying classical RFC 8032 Ed25519 (<c>eddsa-jcs-2022</c>) AND post-quantum FIPS 204
/// Composite <c>Ed25519 + ML-DSA-87</c> (<c>mldsa87-jcs-2026</c>, context <c>godha-folium-vc-v2</c>)
/// aligned byte-for-byte with <c>Folium.Core.Services.GodhaExaminerProof</c>.
/// </summary>
public sealed record GodhaExaminerProof(
    string Role,
    string OfficerDisplayName,
    string VerificationMethod,
    string PublicKeyDidKey,
    string SignatureBase64,
    string? PqcCryptosuite = null,
    string? CompositeContext = null,
    string? MlDsa87PublicKeyBase64 = null,
    string? CompositeSignatureBase64 = null,
    string? MlDsa87SignatureBase64 = null);

/// <summary>
/// Offline-pinned <c>did:web</c> key document carrying classical Ed25519 (32 B) and post-quantum
/// FIPS 204 ML-DSA-87 (2592 B) public keys aligned byte-for-byte with
/// <c>Folium.Core.Services.GodhaDidWebKeyDocument</c>.
/// </summary>
public sealed record GodhaDidWebKeyDocument(
    string DidWeb,
    ImmutableDictionary<string, byte[]> VerificationMethodPublicKeys,
    byte[]? StatusListPublicKey = null,
    ImmutableDictionary<string, byte[]>? VerificationMethodMlDsa87PublicKeys = null,
    byte[]? StatusListMlDsa87PublicKey = null);

/// <summary>
/// Canonical <c>Godha Connect v1</c> Dual-Key Composite <c>Ed25519 + ML-DSA-87</c> Shotokan Karate
/// Belt W3C Verifiable Credential 2.0 aligned byte-for-byte with
/// <c>Folium.Core.Services.GodhaShotokanBeltCredential</c>.
/// </summary>
public sealed record GodhaShotokanBeltCredential(
    string CredentialId,
    string CertificateCode,
    string TenantSlug,
    ImmutableArray<string> Context,
    ImmutableArray<string> Types,
    string IssuerDidWeb,
    string IssuerName,
    string HolderDid,
    string HolderDisplayName,
    PublicDisplayNameMode DisplayNameMode,
    bool IsMinor,
    bool HasRevocableGuardianConsent,
    string RankOrAwardTitle,
    string? BranchName,
    string DisciplinePackId,
    string SyllabusPackSha256,
    string LedgerRootSha256,
    string MemKernelTrustRingLabel,
    DateTimeOffset RatifiedAtUtc,
    DateTimeOffset? ValidUntilUtc,
    string? BitstringStatusListId,
    int? BitstringStatusListIndex,
    string Cryptosuite,
    ImmutableDictionary<string, string> AdditionalPublicMetadata,
    ImmutableArray<GodhaExaminerProof> ExaminerProofs,
    string? PqcCryptosuite = null,
    string? CompositeContext = null);

/// <summary>
/// Signed W3C Bitstring Status List v1.0 aligned byte-for-byte with
/// <c>Folium.Core.Domain.BitstringStatusListV1</c>.
/// </summary>
public sealed record GodhaBitstringStatusListV1(
    string StatusListId,
    string IssuerDid,
    string StatusPurpose,
    DateTimeOffset CapturedAtUtc,
    int BitLength,
    string CompressedBitstringBase64,
    string IssuerSignatureBase64);

/// <summary>
/// Deterministic cross-app Track A / Step 15 <c>Godha &lt;-&gt; Folium</c> W3C VC 2.0 dual-key
/// Composite <c>Ed25519 + ML-DSA-87</c> (<c>eddsa-jcs-2022</c> + <c>mldsa87-jcs-2026</c>)
/// verification fixture bundle.
/// </summary>
public sealed record GodhaFoliumInteropFixtureBundle(
    string OutputDirectory,
    string CertificateCode,
    string IssuerDidWeb,
    string Cryptosuite,
    string PqcCryptosuite,
    string CompositeContext,
    string CanonicalPayloadSha256Hex,
    string ValidCredentialPath,
    string TamperedCredentialPath,
    string TamperedPqcCredentialPath,
    string DidWebKeyDocumentPath,
    string ActiveStatusListPath,
    string RevokedStatusListPath,
    string ChecksumsPath);
