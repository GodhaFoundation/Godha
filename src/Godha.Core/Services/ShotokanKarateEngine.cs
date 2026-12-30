// SPDX-License-Identifier: MIT
// Copyright 2026 Godha / Innvt contributors.

using System.Collections.Immutable;
using System.Globalization;
using System.Reflection;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Godha.Core.Domain;

namespace Godha.Core.Services;

/// <summary>
/// Declarative Shotokan Karate (<c>godha.discipline-pack.v2</c>) belt progression, append-only
/// SHA-256 grading ledger, fixed-point tenths Kata scoring, and deterministic Kumite bout engine.
/// Supports 10-kyu, 8-belt, and custom Kyu/Dan ladders with WKF / JKA ruleset flags and
/// mandatory dual-key examiner ratification (<c>BranchSensei</c> + <c>ChiefInstructor</c>/<c>GradingExaminer</c>).
/// </summary>
public sealed class ShotokanKarateEngine
{
    public const string ExpectedSchemaVersionV2 = "godha.discipline-pack.v2";
    public const string DefaultShotokanPackId = "shotokan-karate-kyu-dan-v1";
    public const string GenesisHashHex = EscoresChampionshipEngine.GenesisHashHex;

    private readonly ShotokanDisciplinePack _pack;
    private readonly List<GradingLedgerEvent> _gradingEvents = [];

    public ShotokanKarateEngine(ShotokanDisciplinePack pack)
    {
        ArgumentNullException.ThrowIfNull(pack);
        _pack = pack;
    }

    public ShotokanDisciplinePack Pack => _pack;
    public IReadOnlyList<GradingLedgerEvent> GradingEvents => _gradingEvents;
    public string CurrentGradingChainTipHashHex => _gradingEvents.Count == 0 ? GenesisHashHex : _gradingEvents[^1].EntryHashHex;

    public static ShotokanDisciplinePack LoadDefaultEmbeddedPack()
    {
        var assembly = Assembly.GetExecutingAssembly();
        const string resourceName = "Godha.Core.Packs.shotokan-karate-kyu-dan-v1.json";
        using var stream = assembly.GetManifestResourceStream(resourceName)
            ?? throw new InvalidOperationException($"Missing embedded Shotokan pack resource '{resourceName}'.");
        using var reader = new StreamReader(stream, Encoding.UTF8);
        return ParseAndValidatePackJson(reader.ReadToEnd());
    }

    public static ShotokanDisciplinePack ParseAndValidatePackJson(string rawJson)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(rawJson);
        using var doc = JsonDocument.Parse(rawJson);
        var root = doc.RootElement;

        var schemaVersion = root.GetProperty("schemaVersion").GetString() ?? string.Empty;
        if (!string.Equals(schemaVersion, ExpectedSchemaVersionV2, StringComparison.Ordinal))
            throw new InvalidDataException($"Unsupported discipline pack schema '{schemaVersion}'. Expected '{ExpectedSchemaVersionV2}'.");

        var packId = root.GetProperty("packId").GetString() ?? throw new InvalidDataException("packId is required.");
        var version = root.GetProperty("version").GetString() ?? throw new InvalidDataException("version is required.");
        var disciplineFamily = root.GetProperty("disciplineFamily").GetString() ?? throw new InvalidDataException("disciplineFamily is required.");
        var tenantSlug = root.GetProperty("tenantSlug").GetString() ?? throw new InvalidDataException("tenantSlug is required.");
        var orgName = root.GetProperty("organizationName").GetString() ?? throw new InvalidDataException("organizationName is required.");
        var issuerDid = root.TryGetProperty("issuerDidWeb", out var didEl) && didEl.ValueKind == JsonValueKind.String ? didEl.GetString() : null;
        var ratStatus = root.TryGetProperty("ratificationStatus", out var rsEl) ? rsEl.GetString() ?? "DraftPendingOrganizationApproval" : "DraftPendingOrganizationApproval";
        var lineage = root.GetProperty("lineageStyle").GetString() ?? "ShotokanTraditional";

        var gov = root.GetProperty("governance");
        var dualKey = gov.GetProperty("dualKeyRatificationRequired").GetBoolean();
        var minSigners = gov.GetProperty("minimumExaminerSigners").GetInt32();
        if (dualKey && minSigners < 2)
            throw new InvalidDataException("Dual-key examiner ratification requires minimumExaminerSigners >= 2.");

        var reqRoles = ImmutableArray.CreateBuilder<string>();
        foreach (var r in gov.GetProperty("requiredDistinctExaminerRoles").EnumerateArray())
            reqRoles.Add(r.GetString() ?? string.Empty);

        var bh = root.GetProperty("beltHierarchy");
        var preset = bh.GetProperty("schemePreset").GetString() switch
        {
            "TenKyuTenDan" => BeltSchemePreset.TenKyuTenDan,
            "EightBeltKyuTenDan" => BeltSchemePreset.EightBeltKyuTenDan,
            "CustomKyuDan" => BeltSchemePreset.CustomKyuDan,
            var other => throw new InvalidDataException($"Unsupported belt scheme preset '{other}'."),
        };

        var ranks = ImmutableArray.CreateBuilder<BeltRankDefinition>();
        foreach (var rk in bh.GetProperty("ranks").EnumerateArray())
        {
            var katas = ImmutableArray.CreateBuilder<string>();
            foreach (var k in rk.GetProperty("requiredKatas").EnumerateArray())
                katas.Add(k.GetString() ?? string.Empty);

            ranks.Add(new BeltRankDefinition(
                OrderIndex: rk.GetProperty("orderIndex").GetInt32(),
                RankCode: rk.GetProperty("rankCode").GetString() ?? string.Empty,
                Tier: rk.GetProperty("tier").GetString() ?? "Kyu",
                DisplayName: rk.GetProperty("displayName").GetString() ?? string.Empty,
                JapaneseTitle: rk.TryGetProperty("japaneseTitle", out var jt) && jt.ValueKind == JsonValueKind.String ? jt.GetString() : null,
                BeltColorHex: rk.GetProperty("beltColorHex").GetString() ?? "#F8FAFC",
                StripeColorHex: rk.TryGetProperty("stripeColorHex", out var sc) && sc.ValueKind == JsonValueKind.String ? sc.GetString() : null,
                MinAgeYears: rk.TryGetProperty("minAgeYears", out var ma) ? ma.GetInt32() : 5,
                MinTenureMonths: rk.GetProperty("minTenureMonths").GetInt32(),
                MinMatHours: rk.GetProperty("minMatHours").GetInt32(),
                RequiredKatas: katas.ToImmutable(),
                KumiteRequirement: rk.GetProperty("kumiteRequirement").GetString() ?? "None",
                MinimumExaminerRankCode: rk.TryGetProperty("minimumExaminerRankCode", out var me) ? me.GetString() ?? "DAN_2" : "DAN_2",
                DualKeyExaminersRequired: rk.GetProperty("dualKeyExaminersRequired").GetBoolean(),
                EligibleForFoliumVcExport: !rk.TryGetProperty("eligibleForFoliumVcExport", out var fv) || fv.GetBoolean()));
        }

        if (ranks.Count < 2)
            throw new InvalidDataException("Belt hierarchy must declare at least 2 ranks.");

        var comp = root.GetProperty("competitionRules");
        var ruleset = comp.GetProperty("rulesetFlag").GetString() switch
        {
            "WKF" => KarateRulesetFlag.Wkf,
            "JKA" => KarateRulesetFlag.Jka,
            "HybridWkfJka" => KarateRulesetFlag.HybridWkfJka,
            var other => throw new InvalidDataException($"Unsupported rulesetFlag '{other}'."),
        };

        var kata = comp.GetProperty("kata");
        if (!kata.GetProperty("prohibitFloatingPointScores").GetBoolean())
            throw new InvalidDataException("Shotokan Kata scoring MUST prohibit floating-point scores.");

        var kataMode = kata.GetProperty("scoringMode").GetString() switch
        {
            "WkfFixedPointTenths" => KataScoringMode.WkfFixedPointTenths,
            "FlagSystem" => KataScoringMode.FlagSystem,
            "BothSelectablePerEvent" => KataScoringMode.BothSelectablePerEvent,
            var other => throw new InvalidDataException($"Unsupported Kata scoringMode '{other}'."),
        };

        var kumite = comp.GetProperty("kumite");
        var kumiteModel = kumite.GetProperty("scoringModel").GetString() switch
        {
            "WkfThreeTierPoints" => KumiteScoringModel.WkfThreeTierPoints,
            "JkaShobuIppon" => KumiteScoringModel.JkaShobuIppon,
            "JkaShobuSanbon" => KumiteScoringModel.JkaShobuSanbon,
            var other => throw new InvalidDataException($"Unsupported Kumite scoringModel '{other}'."),
        };

        var penalties = ImmutableArray.CreateBuilder<string>();
        foreach (var p in kumite.GetProperty("penaltyLadder").EnumerateArray())
            penalties.Add(p.GetString() ?? string.Empty);

        var sha256 = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(rawJson))).ToLowerInvariant();

        return new ShotokanDisciplinePack(
            SchemaVersion: schemaVersion,
            PackId: packId,
            Version: version,
            DisciplineFamily: disciplineFamily,
            TenantSlug: tenantSlug,
            OrganizationName: orgName,
            IssuerDidWeb: issuerDid,
            RatificationStatus: ratStatus,
            LineageStyle: lineage,
            DualKeyRatificationRequired: dualKey,
            MinimumExaminerSigners: minSigners,
            RequiredDistinctExaminerRoles: reqRoles.ToImmutable(),
            SchemePreset: preset,
            Ranks: ranks.ToImmutable(),
            RulesetFlag: ruleset,
            KataMode: kataMode,
            KataJudgeCount: kata.GetProperty("judgeCount").GetInt32(),
            KataDropHighLow: kata.GetProperty("dropHighestAndLowest").GetBoolean(),
            KataMinTenths: kata.GetProperty("scoreScaleMinTenths").GetInt32(),
            KataMaxTenths: kata.GetProperty("scoreScaleMaxTenths").GetInt32(),
            KumiteModel: kumiteModel,
            BoutDurationSeconds: kumite.GetProperty("boutDurationSeconds").GetInt32(),
            JuniorBoutDurationSeconds: kumite.GetProperty("juniorBoutDurationSeconds").GetInt32(),
            IpponPoints: kumite.GetProperty("ipponPoints").GetInt32(),
            WazaAriPoints: kumite.GetProperty("wazaAriPoints").GetInt32(),
            YukoPoints: kumite.GetProperty("yukoPoints").GetInt32(),
            MercyGapPoints: kumite.TryGetProperty("mercyGapPoints", out var mg) && mg.ValueKind == JsonValueKind.Number ? mg.GetInt32() : null,
            SenshuEnabled: kumite.GetProperty("senshuEnabled").GetBoolean(),
            PenaltyLadder: penalties.ToImmutable(),
            RepechageEnabled: kumite.GetProperty("repechageEnabled").GetBoolean(),
            PackSha256Hex: sha256);
    }

    public BeltRankDefinition GetRank(string rankCode) =>
        _pack.Ranks.FirstOrDefault(r => string.Equals(r.RankCode, rankCode, StringComparison.OrdinalIgnoreCase))
        ?? throw new KeyNotFoundException($"Rank '{rankCode}' does not exist in pack '{_pack.PackId}'.");

    public (bool IsEligible, string Reason) CheckGradingEligibility(
        string targetRankCode,
        int athleteAgeYears,
        int tenureMonthsSincePriorRank,
        int verifiedMatHours)
    {
        var target = GetRank(targetRankCode);
        if (athleteAgeYears < target.MinAgeYears)
            return (false, $"Minimum age for {target.DisplayName} is {target.MinAgeYears} years (athlete is {athleteAgeYears}).");
        if (tenureMonthsSincePriorRank < target.MinTenureMonths)
            return (false, $"Minimum tenure for {target.DisplayName} is {target.MinTenureMonths} months (verified {tenureMonthsSincePriorRank}).");
        if (verifiedMatHours < target.MinMatHours)
            return (false, $"Minimum verified mat hours for {target.DisplayName} is {target.MinMatHours}h (verified {verifiedMatHours}h).");
        return (true, $"Eligible for {target.DisplayName}");
    }

    /// <summary>
    /// Appends a dual-key ratified belt grading event to the immutable SHA-256 grading chain.
    /// Rejects single-signer attempts, duplicate examiner IDs, out-of-range tenths, or invalid ranks.
    /// </summary>
    public GradingLedgerEvent RatifyAndAppendGrading(
        string tenantId,
        string branchId,
        string gradingSessionId,
        string athleteId,
        string fromRankCode,
        string toRankCode,
        int kihonTenths,
        int kataTenths,
        int kumiteTenths,
        bool passed,
        IReadOnlyList<OfficerSignature> examinerSignatures,
        DateTimeOffset? recordedAtUtc = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(tenantId);
        ArgumentException.ThrowIfNullOrWhiteSpace(branchId);
        ArgumentException.ThrowIfNullOrWhiteSpace(gradingSessionId);
        ArgumentException.ThrowIfNullOrWhiteSpace(athleteId);
        ArgumentNullException.ThrowIfNull(examinerSignatures);

        _ = GetRank(fromRankCode);
        var toRank = GetRank(toRankCode);

        if (kihonTenths is < 0 or > 100)
            throw new ArgumentOutOfRangeException(nameof(kihonTenths), kihonTenths, "Kihon rubric score must be integer tenths within [0, 100].");
        if (kataTenths is < 0 or > 100)
            throw new ArgumentOutOfRangeException(nameof(kataTenths), kataTenths, "Kata rubric score must be integer tenths within [0, 100].");
        if (kumiteTenths is < 0 or > 100)
            throw new ArgumentOutOfRangeException(nameof(kumiteTenths), kumiteTenths, "Kumite rubric score must be integer tenths within [0, 100].");

        if (_pack.DualKeyRatificationRequired || toRank.DualKeyExaminersRequired)
        {
            var distinctOfficers = examinerSignatures.Select(s => s.OfficerId).Distinct(StringComparer.OrdinalIgnoreCase).Count();
            var distinctRoles = examinerSignatures.Select(s => s.Role).Distinct(StringComparer.OrdinalIgnoreCase).Count();
            if (distinctOfficers < Math.Max(2, _pack.MinimumExaminerSigners) || distinctRoles < 2)
            {
                throw new InvalidOperationException(
                    "Dual-key grading ratification requires at least 2 distinct examiners across 2 distinct roles (e.g., BranchSensei + ChiefInstructor/GradingExaminer).");
            }
        }

        var ts = recordedAtUtc ?? DateTimeOffset.UtcNow;
        var prevHash = CurrentGradingChainTipHashHex;
        var eventId = $"grd-{tenantId}-{branchId}-{gradingSessionId}-{_gradingEvents.Count + 1:D4}";
        var sigArray = examinerSignatures.ToImmutableArray();
        var entryHash = ComputeGradingEntryHash(
            eventId, tenantId, branchId, gradingSessionId, athleteId,
            fromRankCode, toRankCode, kihonTenths, kataTenths, kumiteTenths,
            passed, _pack.PackId, _pack.PackSha256Hex, sigArray, ts, prevHash);

        var ev = new GradingLedgerEvent(
            EventId: eventId,
            TenantId: tenantId,
            BranchId: branchId,
            GradingSessionId: gradingSessionId,
            AthleteId: athleteId,
            FromRankCode: fromRankCode,
            ToRankCode: toRankCode,
            KihonTenths: kihonTenths,
            KataTenths: kataTenths,
            KumiteTenths: kumiteTenths,
            Passed: passed,
            RulePackId: _pack.PackId,
            RulePackSha256Hex: _pack.PackSha256Hex,
            ExaminerSignatures: sigArray,
            RecordedAtUtc: ts,
            PrevHashHex: prevHash,
            EntryHashHex: entryHash);

        _gradingEvents.Add(ev);
        return ev;
    }

    public static string ComputeGradingEntryHash(
        string eventId,
        string tenantId,
        string branchId,
        string gradingSessionId,
        string athleteId,
        string fromRankCode,
        string toRankCode,
        int kihonTenths,
        int kataTenths,
        int kumiteTenths,
        bool passed,
        string rulePackId,
        string rulePackSha256Hex,
        ImmutableArray<OfficerSignature> signatures,
        DateTimeOffset recordedAtUtc,
        string prevHashHex)
    {
        var sigCanon = string.Join(
            ';',
            signatures.OrderBy(s => s.OfficerId, StringComparer.Ordinal)
                .Select(s => $"{s.Role}:{s.OfficerId}:{s.PublicKeyId}:{s.SignatureHex}"));

        var canonical = string.Join(
            '|',
            eventId,
            tenantId,
            branchId,
            gradingSessionId,
            athleteId,
            fromRankCode,
            toRankCode,
            kihonTenths.ToString(CultureInfo.InvariantCulture),
            kataTenths.ToString(CultureInfo.InvariantCulture),
            kumiteTenths.ToString(CultureInfo.InvariantCulture),
            passed ? "1" : "0",
            rulePackId,
            rulePackSha256Hex,
            sigCanon,
            recordedAtUtc.ToUniversalTime().ToString("O", CultureInfo.InvariantCulture),
            prevHashHex);

        return Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(canonical))).ToLowerInvariant();
    }

    public static LedgerVerificationResult VerifyGradingChain(IReadOnlyList<GradingLedgerEvent> events)
    {
        ArgumentNullException.ThrowIfNull(events);
        var expectedPrev = GenesisHashHex;
        for (var i = 0; i < events.Count; i++)
        {
            var e = events[i];
            if (!string.Equals(e.PrevHashHex, expectedPrev, StringComparison.Ordinal))
            {
                return new LedgerVerificationResult(
                    IsIntact: false,
                    VerifiedEventCount: i,
                    TipHashHex: expectedPrev,
                    FirstCorruptedIndex: i,
                    FailureReason: $"Grading chain link broken at index {i} ({e.EventId}).");
            }

            var recomputed = ComputeGradingEntryHash(
                e.EventId, e.TenantId, e.BranchId, e.GradingSessionId, e.AthleteId,
                e.FromRankCode, e.ToRankCode, e.KihonTenths, e.KataTenths, e.KumiteTenths,
                e.Passed, e.RulePackId, e.RulePackSha256Hex, e.ExaminerSignatures,
                e.RecordedAtUtc, e.PrevHashHex);

            if (!string.Equals(e.EntryHashHex, recomputed, StringComparison.Ordinal))
            {
                return new LedgerVerificationResult(
                    IsIntact: false,
                    VerifiedEventCount: i,
                    TipHashHex: expectedPrev,
                    FirstCorruptedIndex: i,
                    FailureReason: $"Grading payload tamper detected at index {i} ({e.EventId}): entry_hash mismatch.");
            }

            expectedPrev = e.EntryHashHex;
        }

        return new LedgerVerificationResult(true, events.Count, expectedPrev);
    }

    /// <summary>
    /// Computes deterministic integer fixed-point tenths Kata score (e.g. WKF 7-judge drop high/low).
    /// Zero IEEE-754 floating-point arithmetic.
    /// </summary>
    public KataScoreEvaluation EvaluateKataFixedPointTenths(
        string athleteId,
        string kataName,
        IReadOnlyList<int> judgeScoresTenths)
    {
        ArgumentNullException.ThrowIfNull(judgeScoresTenths);
        if (judgeScoresTenths.Count != _pack.KataJudgeCount)
            throw new ArgumentException($"Expected exactly {_pack.KataJudgeCount} judge scores for pack '{_pack.PackId}', got {judgeScoresTenths.Count}.");

        foreach (var s in judgeScoresTenths)
        {
            if (s < _pack.KataMinTenths || s > _pack.KataMaxTenths)
                throw new ArgumentOutOfRangeException(nameof(judgeScoresTenths), s, $"Judge score {s} outside [{_pack.KataMinTenths}, {_pack.KataMaxTenths}] tenths.");
        }

        var ordered = judgeScoresTenths.OrderBy(x => x).ToArray();
        int? droppedLow = null;
        int? droppedHigh = null;
        int[] counted;

        if (_pack.KataDropHighLow && ordered.Length >= 5)
        {
            droppedLow = ordered[0];
            droppedHigh = ordered[^1];
            counted = ordered[1..^1];
        }
        else
        {
            counted = ordered;
        }

        var totalTenths = counted.Sum();
        var avgTenths = (totalTenths + (counted.Length / 2)) / counted.Length;

        return new KataScoreEvaluation(
            AthleteId: athleteId,
            KataName: kataName,
            JudgeScoresTenths: [.. judgeScoresTenths],
            DroppedHighTenths: droppedHigh,
            DroppedLowTenths: droppedLow,
            CountedTotalTenths: totalTenths,
            AverageTenths: avgTenths);
    }

    /// <summary>Evaluates traditional 3- or 5-judge Kata Flag System majority deterministically.</summary>
    public static (string WinnerAthleteId, int AkaFlags, int AoFlags) EvaluateKataFlagSystem(
        string akaAthleteId,
        string aoAthleteId,
        IReadOnlyList<bool> akaFlagsPerJudge)
    {
        ArgumentNullException.ThrowIfNull(akaFlagsPerJudge);
        if (akaFlagsPerJudge.Count is not (3 or 5))
            throw new ArgumentException("Kata flag system requires exactly 3 or 5 judges.");

        var aka = akaFlagsPerJudge.Count(f => f);
        var ao = akaFlagsPerJudge.Count - aka;
        return (aka > ao ? akaAthleteId : aoAthleteId, aka, ao);
    }

    public KumiteBoutState CreateKumiteBout(string boutId, string akaAthleteId, string aoAthleteId) =>
        new(
            BoutId: boutId,
            AkaAthleteId: akaAthleteId,
            AoAthleteId: aoAthleteId,
            AkaPoints: 0,
            AoPoints: 0,
            SenshuHolderId: null,
            AkaPenalty: KumitePenaltyLevel.None,
            AoPenalty: KumitePenaltyLevel.None,
            IsFinished: false,
            WinnerAthleteId: null,
            ResolutionReason: "InProgress");

    public KumiteBoutState RecordKumiteScore(KumiteBoutState state, string scoringAthleteId, string techniqueKind)
    {
        ArgumentNullException.ThrowIfNull(state);
        if (state.IsFinished)
            throw new InvalidOperationException($"Bout '{state.BoutId}' is already finished.");

        var delta = techniqueKind.ToUpperInvariant() switch
        {
            "IPPON" => _pack.IpponPoints,
            "WAZA_ARI" or "WAZA-ARI" => _pack.WazaAriPoints,
            "YUKO" => _pack.YukoPoints,
            _ => throw new ArgumentException($"Unknown Kumite technique '{techniqueKind}'."),
        };

        var isAka = string.Equals(scoringAthleteId, state.AkaAthleteId, StringComparison.Ordinal);
        var isAo = string.Equals(scoringAthleteId, state.AoAthleteId, StringComparison.Ordinal);
        if (!isAka && !isAo)
            throw new ArgumentException($"Athlete '{scoringAthleteId}' is not a participant in bout '{state.BoutId}'.");

        var nextAka = state.AkaPoints + (isAka ? delta : 0);
        var nextAo = state.AoPoints + (isAo ? delta : 0);
        var nextSenshu = state.SenshuHolderId;
        if (_pack.SenshuEnabled && nextSenshu is null && state.AkaPoints == 0 && state.AoPoints == 0 && delta > 0)
            nextSenshu = scoringAthleteId;

        var gap = Math.Abs(nextAka - nextAo);
        if (_pack.MercyGapPoints is { } mercy && gap >= mercy)
        {
            var winner = nextAka > nextAo ? state.AkaAthleteId : state.AoAthleteId;
            return state with
            {
                AkaPoints = nextAka,
                AoPoints = nextAo,
                SenshuHolderId = nextSenshu,
                IsFinished = true,
                WinnerAthleteId = winner,
                ResolutionReason = $"MercyGap({mercy}pt)",
            };
        }

        // JKA Shobu Ippon terminates immediately upon reaching Ippon threshold (2 pts)
        if (_pack.KumiteModel == KumiteScoringModel.JkaShobuIppon && (nextAka >= _pack.IpponPoints || nextAo >= _pack.IpponPoints))
        {
            var winner = nextAka >= _pack.IpponPoints ? state.AkaAthleteId : state.AoAthleteId;
            return state with
            {
                AkaPoints = nextAka,
                AoPoints = nextAo,
                SenshuHolderId = nextSenshu,
                IsFinished = true,
                WinnerAthleteId = winner,
                ResolutionReason = "JkaShobuIppon",
            };
        }

        return state with { AkaPoints = nextAka, AoPoints = nextAo, SenshuHolderId = nextSenshu };
    }

    public KumiteBoutState RecordKumitePenalty(KumiteBoutState state, string penalizedAthleteId)
    {
        ArgumentNullException.ThrowIfNull(state);
        if (state.IsFinished)
            throw new InvalidOperationException($"Bout '{state.BoutId}' is already finished.");

        var isAka = string.Equals(penalizedAthleteId, state.AkaAthleteId, StringComparison.Ordinal);
        var isAo = string.Equals(penalizedAthleteId, state.AoAthleteId, StringComparison.Ordinal);
        if (!isAka && !isAo)
            throw new ArgumentException($"Athlete '{penalizedAthleteId}' is not a participant in bout '{state.BoutId}'.");

        var nextLevel = (KumitePenaltyLevel)Math.Min((int)KumitePenaltyLevel.Hansoku, (int)(isAka ? state.AkaPenalty : state.AoPenalty) + 1);
        var updated = isAka ? state with { AkaPenalty = nextLevel } : state with { AoPenalty = nextLevel };

        if (nextLevel == KumitePenaltyLevel.Hansoku)
        {
            return updated with
            {
                IsFinished = true,
                WinnerAthleteId = isAka ? state.AoAthleteId : state.AkaAthleteId,
                ResolutionReason = "HansokuDisqualification",
            };
        }

        return updated;
    }

    public static KumiteBoutState FinalizeKumiteAtTimeExpiry(KumiteBoutState state)
    {
        ArgumentNullException.ThrowIfNull(state);
        if (state.IsFinished)
            return state;

        if (state.AkaPoints != state.AoPoints)
        {
            return state with
            {
                IsFinished = true,
                WinnerAthleteId = state.AkaPoints > state.AoPoints ? state.AkaAthleteId : state.AoAthleteId,
                ResolutionReason = "PointsDecision",
            };
        }

        if (!string.IsNullOrEmpty(state.SenshuHolderId))
        {
            return state with
            {
                IsFinished = true,
                WinnerAthleteId = state.SenshuHolderId,
                ResolutionReason = "SenshuTieBreaker",
            };
        }

        return state with
        {
            IsFinished = true,
            WinnerAthleteId = null,
            ResolutionReason = "HanteiRequired",
        };
    }
}
