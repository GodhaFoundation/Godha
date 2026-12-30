// SPDX-License-Identifier: MIT
// Copyright 2026 Godha / Innvt contributors.

using System.Collections.Immutable;
using System.Globalization;

namespace Godha.Core.Domain;

public enum GodhaTrustRing
{
    UserFederationRule = 0,
    RatifiedOfficialRecord = 1,
    CoachingOrProvisionalNote = 2,
}

public enum GodhaLanguageTrack
{
    Global = 0,
    Indic = 1,
}

public enum ScoreEventSourceKind
{
    ElectronicTarget = 0,
    ManualRangeOfficer = 1,
    JurySupersedes = 2,
}

public enum JuryProtestStatus
{
    Open = 0,
    Upheld = 1,
    Dismissed = 2,
}

public enum MatchLifecycleState
{
    LiveProvisional = 0,
    ProtestWindow = 1,
    RatifiedOfficial = 2,
}

public enum EquipmentSafetyStatus
{
    Valid = 0,
    DueSoon = 1,
    ExpiredSafetyHold = 2,
}

public enum AcwrWorkloadZone
{
    Detraining = 0,
    Optimal = 1,
    ElevatedCaution = 2,
    OverloadAlert = 3,
}

/// <summary>
/// Exact fixed-point tenths representation for ISSF/NRAI decimal scoring (e.g. 109 == "10.9").
/// Prohibits binary floating-point drift across 60-shot qualification and 24-shot finals totals.
/// </summary>
public readonly record struct FixedPointTenths(int Tenths) : IComparable<FixedPointTenths>
{
    public const int MinShotTenths = 0;
    public const int MaxShotTenths = 109;

    public static FixedPointTenths FromShotTenths(int tenths)
    {
        if (tenths is < MinShotTenths or > MaxShotTenths)
            throw new ArgumentOutOfRangeException(nameof(tenths), tenths, "ISSF decimal shot tenths must be within [0, 109].");
        return new FixedPointTenths(tenths);
    }

    public static FixedPointTenths FromTotalTenths(int totalTenths)
    {
        if (totalTenths < 0)
            throw new ArgumentOutOfRangeException(nameof(totalTenths), totalTenths, "Total score tenths cannot be negative.");
        return new FixedPointTenths(totalTenths);
    }

    public string ToDecimalString()
    {
        var sign = Tenths < 0 ? "-" : string.Empty;
        var abs = Math.Abs(Tenths);
        return string.Format(CultureInfo.InvariantCulture, "{0}{1}.{2}", sign, abs / 10, abs % 10);
    }

    public override string ToString() => ToDecimalString();

    public int CompareTo(FixedPointTenths other) => Tenths.CompareTo(other.Tenths);

    public static FixedPointTenths operator +(FixedPointTenths a, FixedPointTenths b) => new(a.Tenths + b.Tenths);
    public static FixedPointTenths operator -(FixedPointTenths a, FixedPointTenths b) => new(a.Tenths - b.Tenths);
}

public sealed record SportLanguageDescriptor(
    string Code,
    string Name,
    string NativeName,
    bool IsRtl);

public sealed record MultiSportDisciplineDescriptor(
    string Code,
    string Name,
    string Unit,
    string Federation);

public sealed record SportRulePack(
    string SchemaVersion,
    string PackId,
    string Version,
    string DisplayName,
    string GoverningBody,
    string DisciplineCode,
    string ScoringKind,
    int ScaleDivisor,
    int MinScoreFixed,
    int MaxScoreFixed,
    bool SupportsInnerTen,
    int InnerTenThresholdFixed,
    int PelletDiameterUm,
    int TenRingDiameterUm,
    int QualificationSeriesCount,
    int ShotsPerSeries,
    int QualificationTotalShots,
    int QualificationTimeLimitMinutes,
    int FinalsQualifiersCount,
    int FinalsTotalShots,
    ImmutableArray<int> FinalsEliminationAfterShots,
    ImmutableArray<string> TieBreakerCascade,
    int ProtestWindowMinutes,
    string ProtestRuleReference,
    bool DualKeyRatificationRequired,
    ImmutableArray<SportLanguageDescriptor> Languages,
    ImmutableArray<MultiSportDisciplineDescriptor> SupportedDisciplines,
    string PackSha256Hex);

public sealed record ScoreLedgerEvent(
    string EventId,
    string MatchId,
    string RelayId,
    int LaneNumber,
    string AthleteId,
    int SequenceNumber,
    int ScoreTenths,
    bool IsInnerTen,
    int XMicrometers,
    int YMicrometers,
    ScoreEventSourceKind SourceKind,
    string ActorId,
    string? RuleCitation,
    string? SupersedesEventId,
    DateTimeOffset RecordedAtUtc,
    string PrevHashHex,
    string EntryHashHex)
{
    public string FormattedScore => new FixedPointTenths(ScoreTenths).ToDecimalString() + (IsInnerTen ? " X" : string.Empty);
}

public sealed record LedgerVerificationResult(
    bool IsIntact,
    int VerifiedEventCount,
    string TipHashHex,
    int? FirstCorruptedIndex = null,
    string? FailureReason = null);

public sealed record JuryProtestRecord(
    string ProtestId,
    string MatchId,
    string AthleteId,
    int LaneNumber,
    string ContestedEventId,
    string RuleClause,
    string ClaimedSummary,
    string FrozenChainTipHash,
    JuryProtestStatus Status,
    string? AdjudicatorId,
    string? SupersedingEventId,
    string? ResolutionNote,
    DateTimeOffset OpenedAtUtc,
    DateTimeOffset? ResolvedAtUtc);

public sealed record OfficerSignature(
    string Role,
    string OfficerId,
    string OfficerName,
    string PublicKeyId,
    string SignatureHex,
    DateTimeOffset SignedAtUtc);

public sealed record MatchRatificationManifest(
    string MatchId,
    string ChampionshipName,
    string Category,
    string Venue,
    string RulePackId,
    string RulePackSha256Hex,
    MatchLifecycleState LifecycleState,
    string ScoreLedgerRootSha256Hex,
    int VerifiedEventCount,
    ImmutableArray<OfficerSignature> OfficerSignatures,
    DateTimeOffset RatifiedAtUtc);

public sealed record QualificationStanding(
    int Rank,
    string AthleteId,
    string AthleteName,
    string CentreName,
    int TotalTenths,
    int InnerTens,
    ImmutableArray<int> SeriesTotalsTenths,
    string TieBreakTrace)
{
    public string TotalDisplay => new FixedPointTenths(TotalTenths).ToDecimalString();
    public string SummaryDisplay => $"{TotalDisplay} ({InnerTens}x)";
}

public sealed record FinalsEliminationEntry(
    int Rank,
    string AthleteId,
    string AthleteName,
    string CentreName,
    int Stage1Series1Tenths,
    int Stage1Series2Tenths,
    int LastShotTenths,
    int TotalTenths,
    int ShotsFired,
    bool IsEliminated,
    int? EliminatedAfterShot,
    bool RequiresShootOff,
    int DeltaFromCutTenths,
    string StatusLabel)
{
    public string Stage1Series1Display => new FixedPointTenths(Stage1Series1Tenths).ToDecimalString();
    public string Stage1Series2Display => new FixedPointTenths(Stage1Series2Tenths).ToDecimalString();
    public string LastShotDisplay => new FixedPointTenths(LastShotTenths).ToDecimalString();
    public string TotalDisplay => new FixedPointTenths(TotalTenths).ToDecimalString();
}

public sealed record FacilitySlotBooking(
    string BookingId,
    string FacilityId,
    string FacilityLabel,
    string CohortOrRelayName,
    DateTimeOffset StartUtc,
    DateTimeOffset EndUtc,
    string StatusTag,
    string? AssignedEquipmentId = null);

public sealed record EquipmentAssetRecord(
    string AssetId,
    string SerialNumber,
    string DisplayName,
    string Category,
    DateOnly SafetyOrHydroTestExpiry,
    string CalibrationNote,
    EquipmentSafetyStatus Status);

public sealed record PeriodizationPhase(
    string PhaseId,
    string WeekRange,
    string Title,
    string FocusSummary,
    bool IsActive,
    bool IsCompleted);

public sealed record AthleteReadinessSnapshot(
    string AthleteId,
    string AthleteName,
    int Acute7DayLoadUnits,
    int Chronic28DayWeeklyAverageUnits,
    int SleepMinutes,
    int HydrationPercent,
    int SelfReportedSorenessOutOf10);

public sealed record AcwrWorkloadEvaluation(
    string AthleteId,
    int AcwrHundredths,
    AcwrWorkloadZone Zone,
    string ZoneLabel,
    string AdvisoryGuidance)
{
    public string AcwrDisplay => string.Format(CultureInfo.InvariantCulture, "{0}.{1:D2}", AcwrHundredths / 100, AcwrHundredths % 100);
}

public sealed record BiomechanicsCoachingCue(
    string CueId,
    string Title,
    string Observation,
    string DrillRecommendation,
    GodhaTrustRing TrustRing,
    string ModelProvenance);

public sealed record CoachingAudioScript(
    string ScriptId,
    string AthleteName,
    string LanguageCode,
    string LanguageNativeName,
    string SpokenText,
    string DurationLabel,
    string EngineLabel);

public sealed record FoliumCredentialExportResult(
    bool Succeeded,
    string? CredentialJson,
    string? CredentialId,
    string? PayloadSha256Hex,
    string? SignatureBase64,
    string? VerificationPublicKeySpkiBase64,
    string? RefusalCode = null,
    string? RefusalReason = null);

public sealed record GodhaRuntimeStatus(
    bool IsNativeAvaReady,
    bool IsMemKernelNativeActive,
    bool IsOfflineOnlyDefault,
    GodhaLanguageTrack ActiveLanguageTrack,
    string ActiveEngineSummary,
    long MemKernelUsedBytes,
    long MemKernelCapacityBytes);
