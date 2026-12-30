// SPDX-License-Identifier: MIT
// Copyright 2026 Godha / Innvt contributors.

using System.Collections.Immutable;
using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using Godha.Core.Domain;

namespace Godha.Core.Services;

/// <summary>
/// Deterministic offline Escores precision shooting &amp; multi-sport championship engine:
/// exact fixed-point tenths scoring (109 == 10.9), append-only SHA-256 hash-chained score ledger,
/// ISSF inner-ten (X) and series countback tie-breakers, 24-shot finals elimination cuts,
/// immutable Jury Protest append-supersedes workflow, and dual-key ratification.
/// </summary>
public sealed class EscoresChampionshipEngine
{
    public const string GenesisHashHex = "0000000000000000000000000000000000000000000000000000000000000000";

    private readonly SportRulePack _rulePack;
    private readonly List<ScoreLedgerEvent> _events = [];
    private readonly List<JuryProtestRecord> _protests = [];
    private readonly List<OfficerSignature> _signatures = [];
    private MatchLifecycleState _lifecycleState = MatchLifecycleState.LiveProvisional;

    public EscoresChampionshipEngine(SportRulePack rulePack)
    {
        ArgumentNullException.ThrowIfNull(rulePack);
        _rulePack = rulePack;
    }

    public SportRulePack RulePack => _rulePack;
    public MatchLifecycleState LifecycleState => _lifecycleState;
    public IReadOnlyList<ScoreLedgerEvent> Events => _events;
    public IReadOnlyList<JuryProtestRecord> Protests => _protests;
    public IReadOnlyList<OfficerSignature> Signatures => _signatures;

    public string CurrentChainTipHashHex => _events.Count == 0 ? GenesisHashHex : _events[^1].EntryHashHex;

    public ScoreLedgerEvent AppendShot(
        string matchId,
        string relayId,
        int laneNumber,
        string athleteId,
        int sequenceNumber,
        int scoreTenths,
        bool isInnerTen,
        int xMicrometers,
        int yMicrometers,
        ScoreEventSourceKind sourceKind,
        string actorId,
        string? ruleCitation = null,
        string? supersedesEventId = null,
        DateTimeOffset? recordedAtUtc = null)
    {
        if (_lifecycleState == MatchLifecycleState.RatifiedOfficial)
            throw new InvalidOperationException("Cannot append shots to a RATIFIED_OFFICIAL match ledger.");

        if (scoreTenths < _rulePack.MinScoreFixed || scoreTenths > _rulePack.MaxScoreFixed)
        {
            throw new ArgumentOutOfRangeException(
                nameof(scoreTenths),
                scoreTenths,
                $"Score {scoreTenths} violates rule pack '{_rulePack.PackId}' bounds [{_rulePack.MinScoreFixed}, {_rulePack.MaxScoreFixed}].");
        }

        if (sourceKind == ScoreEventSourceKind.JurySupersedes &&
            (string.IsNullOrWhiteSpace(supersedesEventId) || string.IsNullOrWhiteSpace(ruleCitation)))
        {
            throw new ArgumentException("JurySupersedes events require both supersedesEventId and ruleCitation.");
        }

        if (isInnerTen && _rulePack.SupportsInnerTen && scoreTenths < _rulePack.InnerTenThresholdFixed)
            throw new ArgumentException($"Inner-ten X requires score >= {_rulePack.InnerTenThresholdFixed} tenths.");

        var ts = recordedAtUtc ?? DateTimeOffset.UtcNow;
        var prevHash = CurrentChainTipHashHex;
        var eventId = $"evt-{matchId}-L{laneNumber:D2}-S{sequenceNumber:D3}-{_events.Count + 1:D4}";
        var entryHash = ComputeEntryHash(
            eventId,
            matchId,
            relayId,
            laneNumber,
            athleteId,
            sequenceNumber,
            scoreTenths,
            isInnerTen,
            xMicrometers,
            yMicrometers,
            sourceKind,
            actorId,
            ruleCitation,
            supersedesEventId,
            ts,
            prevHash);

        var ev = new ScoreLedgerEvent(
            EventId: eventId,
            MatchId: matchId,
            RelayId: relayId,
            LaneNumber: laneNumber,
            AthleteId: athleteId,
            SequenceNumber: sequenceNumber,
            ScoreTenths: scoreTenths,
            IsInnerTen: isInnerTen,
            XMicrometers: xMicrometers,
            YMicrometers: yMicrometers,
            SourceKind: sourceKind,
            ActorId: actorId,
            RuleCitation: ruleCitation,
            SupersedesEventId: supersedesEventId,
            RecordedAtUtc: ts,
            PrevHashHex: prevHash,
            EntryHashHex: entryHash);

        _events.Add(ev);
        return ev;
    }

    public static string ComputeEntryHash(
        string eventId,
        string matchId,
        string relayId,
        int laneNumber,
        string athleteId,
        int sequenceNumber,
        int scoreTenths,
        bool isInnerTen,
        int xMicrometers,
        int yMicrometers,
        ScoreEventSourceKind sourceKind,
        string actorId,
        string? ruleCitation,
        string? supersedesEventId,
        DateTimeOffset recordedAtUtc,
        string prevHashHex)
    {
        var canonical = string.Join(
            '|',
            eventId,
            matchId,
            relayId,
            laneNumber.ToString(CultureInfo.InvariantCulture),
            athleteId,
            sequenceNumber.ToString(CultureInfo.InvariantCulture),
            scoreTenths.ToString(CultureInfo.InvariantCulture),
            isInnerTen ? "1" : "0",
            xMicrometers.ToString(CultureInfo.InvariantCulture),
            yMicrometers.ToString(CultureInfo.InvariantCulture),
            ((int)sourceKind).ToString(CultureInfo.InvariantCulture),
            actorId,
            ruleCitation ?? string.Empty,
            supersedesEventId ?? string.Empty,
            recordedAtUtc.ToUniversalTime().ToString("O", CultureInfo.InvariantCulture),
            prevHashHex);

        return Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(canonical))).ToLowerInvariant();
    }

    public static LedgerVerificationResult VerifyChain(IReadOnlyList<ScoreLedgerEvent> events)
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
                    FailureReason: $"Chain link broken at index {i} ({e.EventId}): expected prev_hash {expectedPrev[..12]}..., found {e.PrevHashHex[..Math.Min(12, e.PrevHashHex.Length)]}...");
            }

            var recomputed = ComputeEntryHash(
                e.EventId,
                e.MatchId,
                e.RelayId,
                e.LaneNumber,
                e.AthleteId,
                e.SequenceNumber,
                e.ScoreTenths,
                e.IsInnerTen,
                e.XMicrometers,
                e.YMicrometers,
                e.SourceKind,
                e.ActorId,
                e.RuleCitation,
                e.SupersedesEventId,
                e.RecordedAtUtc,
                e.PrevHashHex);

            if (!string.Equals(e.EntryHashHex, recomputed, StringComparison.Ordinal))
            {
                return new LedgerVerificationResult(
                    IsIntact: false,
                    VerifiedEventCount: i,
                    TipHashHex: expectedPrev,
                    FirstCorruptedIndex: i,
                    FailureReason: $"Payload tamper detected at index {i} ({e.EventId}): entry_hash mismatch.");
            }

            expectedPrev = e.EntryHashHex;
        }

        return new LedgerVerificationResult(
            IsIntact: true,
            VerifiedEventCount: events.Count,
            TipHashHex: expectedPrev);
    }

    public LedgerVerificationResult VerifyCurrentChain() => VerifyChain(_events);

    public void EnterProtestWindow()
    {
        if (_lifecycleState == MatchLifecycleState.RatifiedOfficial)
            throw new InvalidOperationException("Ratified match cannot return to protest window.");
        _lifecycleState = MatchLifecycleState.ProtestWindow;
    }

    public JuryProtestRecord OpenProtest(
        string protestId,
        string matchId,
        string athleteId,
        int laneNumber,
        string contestedEventId,
        string ruleClause,
        string claimedSummary,
        DateTimeOffset? openedAtUtc = null)
    {
        if (_lifecycleState == MatchLifecycleState.RatifiedOfficial)
            throw new InvalidOperationException("Cannot open protest on a ratified match.");

        var contested = _events.FirstOrDefault(e => string.Equals(e.EventId, contestedEventId, StringComparison.Ordinal))
            ?? throw new KeyNotFoundException($"Contested event '{contestedEventId}' does not exist in score ledger.");

        if (_lifecycleState == MatchLifecycleState.LiveProvisional)
            _lifecycleState = MatchLifecycleState.ProtestWindow;

        var record = new JuryProtestRecord(
            ProtestId: protestId,
            MatchId: matchId,
            AthleteId: athleteId,
            LaneNumber: laneNumber,
            ContestedEventId: contested.EventId,
            RuleClause: ruleClause,
            ClaimedSummary: claimedSummary,
            FrozenChainTipHash: CurrentChainTipHashHex,
            Status: JuryProtestStatus.Open,
            AdjudicatorId: null,
            SupersedingEventId: null,
            ResolutionNote: null,
            OpenedAtUtc: openedAtUtc ?? DateTimeOffset.UtcNow,
            ResolvedAtUtc: null);

        _protests.Add(record);
        return record;
    }

    /// <summary>
    /// Resolves an open jury protest. When upheld, appends an immutable <see cref="ScoreEventSourceKind.JurySupersedes"/>
    /// ledger entry without deleting or mutating the original shot row.
    /// </summary>
    public JuryProtestRecord ResolveProtest(
        string protestId,
        bool uphold,
        string adjudicatorId,
        string resolutionNote,
        int? adjustedScoreTenths = null,
        bool? adjustedInnerTen = null,
        DateTimeOffset? resolvedAtUtc = null)
    {
        var idx = _protests.FindIndex(p => string.Equals(p.ProtestId, protestId, StringComparison.Ordinal));
        if (idx < 0)
            throw new KeyNotFoundException($"Protest '{protestId}' not found.");

        var existing = _protests[idx];
        if (existing.Status != JuryProtestStatus.Open)
            throw new InvalidOperationException($"Protest '{protestId}' is already resolved ({existing.Status}).");

        string? supersedingId = null;
        if (uphold)
        {
            if (adjustedScoreTenths is null)
                throw new ArgumentException("Upheld protest must supply adjustedScoreTenths.", nameof(adjustedScoreTenths));

            var original = _events.First(e => string.Equals(e.EventId, existing.ContestedEventId, StringComparison.Ordinal));
            var superseding = AppendShot(
                matchId: original.MatchId,
                relayId: original.RelayId,
                laneNumber: original.LaneNumber,
                athleteId: original.AthleteId,
                sequenceNumber: original.SequenceNumber,
                scoreTenths: adjustedScoreTenths.Value,
                isInnerTen: adjustedInnerTen ?? (adjustedScoreTenths.Value >= _rulePack.InnerTenThresholdFixed),
                xMicrometers: original.XMicrometers,
                yMicrometers: original.YMicrometers,
                sourceKind: ScoreEventSourceKind.JurySupersedes,
                actorId: adjudicatorId,
                ruleCitation: $"{existing.RuleClause} ({existing.ProtestId})",
                supersedesEventId: original.EventId,
                recordedAtUtc: resolvedAtUtc);
            supersedingId = superseding.EventId;
        }

        var updated = existing with
        {
            Status = uphold ? JuryProtestStatus.Upheld : JuryProtestStatus.Dismissed,
            AdjudicatorId = adjudicatorId,
            SupersedingEventId = supersedingId,
            ResolutionNote = resolutionNote,
            ResolvedAtUtc = resolvedAtUtc ?? DateTimeOffset.UtcNow,
        };
        _protests[idx] = updated;
        return updated;
    }

    public IReadOnlyList<ScoreLedgerEvent> ResolveEffectiveShots()
    {
        var supersededIds = new HashSet<string>(
            _events.Where(e => !string.IsNullOrEmpty(e.SupersedesEventId)).Select(e => e.SupersedesEventId!),
            StringComparer.Ordinal);

        return _events.Where(e => !supersededIds.Contains(e.EventId)).ToList();
    }

    /// <summary>
    /// Computes ISSF/NRAI qualification standings using deterministic fixed-point tie-breakers:
    /// TotalTenths DESC -&gt; InnerTens (X) DESC -&gt; Last Series (S6..S1) Countback DESC -&gt; Integer Ring Countback DESC.
    /// </summary>
    public IReadOnlyList<QualificationStanding> ComputeQualificationStandings(
        IReadOnlyDictionary<string, (string AthleteName, string CentreName)> roster)
    {
        var effective = ResolveEffectiveShots();
        var grouped = effective.GroupBy(e => e.AthleteId, StringComparer.Ordinal).ToList();
        var shotsPerSeries = Math.Max(1, _rulePack.ShotsPerSeries);
        var seriesCount = Math.Max(1, _rulePack.QualificationSeriesCount);

        var rawEntries = new List<(string AthleteId, string Name, string Centre, int Total, int InnerTens, ImmutableArray<int> SeriesTotals, int[] RingCounts)>();
        foreach (var group in grouped)
        {
            var shots = group.OrderBy(s => s.SequenceNumber).ToList();
            var total = shots.Sum(s => s.ScoreTenths);
            var innerTens = shots.Count(s => s.IsInnerTen);
            var series = new int[seriesCount];
            var ringCounts = new int[11];

            foreach (var shot in shots)
            {
                var sIdx = Math.Clamp((shot.SequenceNumber - 1) / shotsPerSeries, 0, seriesCount - 1);
                series[sIdx] += shot.ScoreTenths;
                var wholeRing = Math.Clamp(shot.ScoreTenths / 10, 0, 10);
                ringCounts[wholeRing]++;
            }

            var meta = roster.TryGetValue(group.Key, out var info)
                ? info
                : (group.Key, "Local Centre");

            rawEntries.Add((group.Key, meta.Item1, meta.Item2, total, innerTens, [.. series], ringCounts));
        }

        rawEntries.Sort((a, b) => CompareQualification(a, b));

        var result = new List<QualificationStanding>(rawEntries.Count);
        for (var i = 0; i < rawEntries.Count; i++)
        {
            var cur = rawEntries[i];
            var trace = "Primary Total";
            var tiedAbove = i > 0 && rawEntries[i - 1].Total == cur.Total;
            var tiedBelow = i + 1 < rawEntries.Count && rawEntries[i + 1].Total == cur.Total;
            if (tiedAbove && tiedBelow)
                trace = $"{DescribeTieBreak(cur, rawEntries[i + 1])} (behind #{i} on {DescribeTieBreak(rawEntries[i - 1], cur)})";
            else if (tiedAbove)
                trace = DescribeTieBreak(rawEntries[i - 1], cur);
            else if (tiedBelow)
                trace = DescribeTieBreak(cur, rawEntries[i + 1]);

            result.Add(new QualificationStanding(
                Rank: i + 1,
                AthleteId: cur.AthleteId,
                AthleteName: cur.Name,
                CentreName: cur.Centre,
                TotalTenths: cur.Total,
                InnerTens: cur.InnerTens,
                SeriesTotalsTenths: cur.SeriesTotals,
                TieBreakTrace: trace));
        }

        return result;
    }

    private static int CompareQualification(
        (string AthleteId, string Name, string Centre, int Total, int InnerTens, ImmutableArray<int> SeriesTotals, int[] RingCounts) a,
        (string AthleteId, string Name, string Centre, int Total, int InnerTens, ImmutableArray<int> SeriesTotals, int[] RingCounts) b)
    {
        var cmp = b.Total.CompareTo(a.Total);
        if (cmp != 0) return cmp;

        cmp = b.InnerTens.CompareTo(a.InnerTens);
        if (cmp != 0) return cmp;

        for (var s = Math.Min(a.SeriesTotals.Length, b.SeriesTotals.Length) - 1; s >= 0; s--)
        {
            cmp = b.SeriesTotals[s].CompareTo(a.SeriesTotals[s]);
            if (cmp != 0) return cmp;
        }

        for (var r = 10; r >= 0; r--)
        {
            cmp = b.RingCounts[r].CompareTo(a.RingCounts[r]);
            if (cmp != 0) return cmp;
        }

        return string.Compare(a.AthleteId, b.AthleteId, StringComparison.Ordinal);
    }

    private static string DescribeTieBreak(
        (string AthleteId, string Name, string Centre, int Total, int InnerTens, ImmutableArray<int> SeriesTotals, int[] RingCounts) higher,
        (string AthleteId, string Name, string Centre, int Total, int InnerTens, ImmutableArray<int> SeriesTotals, int[] RingCounts) lower)
    {
        if (higher.InnerTens != lower.InnerTens)
            return $"Inner-Ten X ({higher.InnerTens}x > {lower.InnerTens}x)";

        for (var s = Math.Min(higher.SeriesTotals.Length, lower.SeriesTotals.Length) - 1; s >= 0; s--)
        {
            if (higher.SeriesTotals[s] != lower.SeriesTotals[s])
            {
                return $"Series S{s + 1} Countback ({new FixedPointTenths(higher.SeriesTotals[s])} > {new FixedPointTenths(lower.SeriesTotals[s])})";
            }
        }

        return "Ring Countback / Exact Tie";
    }

    /// <summary>
    /// Computes ISSF 24-shot Finals Elimination ladder with explicit elimination cut lines after shots
    /// 12, 14, 16, 18, 20, and 22, detecting exact ties at cut boundaries for automatic 1-shot shoot-offs.
    /// </summary>
    public IReadOnlyList<FinalsEliminationEntry> ComputeFinalsEliminationLadder(
        IReadOnlyList<(string AthleteId, string AthleteName, string CentreName, ImmutableArray<int> ShotTenths)> finalists)
    {
        ArgumentNullException.ThrowIfNull(finalists);
        var cuts = _rulePack.FinalsEliminationAfterShots;
        var maxShots = finalists.Count == 0 ? 0 : finalists.Max(f => f.ShotTenths.Length);

        // Determine eliminated athletes chronologically at each elimination milestone <= maxShots
        var eliminatedAt = new Dictionary<string, int>(StringComparer.Ordinal);
        var shootOffSet = new HashSet<string>(StringComparer.Ordinal);

        foreach (var cutShot in cuts.Where(c => c <= maxShots))
        {
            var active = finalists
                .Where(f => !eliminatedAt.ContainsKey(f.AthleteId) && f.ShotTenths.Length >= cutShot)
                .Select(f => (f.AthleteId, TotalAtCut: f.ShotTenths.Take(cutShot).Sum()))
                .OrderByDescending(x => x.TotalAtCut)
                .ToList();

            if (active.Count <= 2)
                break;

            var lowestScore = active[^1].TotalAtCut;
            var tiedLowest = active.Where(x => x.TotalAtCut == lowestScore).ToList();
            if (tiedLowest.Count > 1 && cutShot == maxShots)
            {
                foreach (var t in tiedLowest)
                    shootOffSet.Add(t.AthleteId);
            }
            else
            {
                // If earlier cut had an explicit lower shot list count (athlete already stopped at cutShot), mark them eliminated
                var stopped = cutShot < maxShots
                    ? finalists.FirstOrDefault(f =>
                        !eliminatedAt.ContainsKey(f.AthleteId) && f.ShotTenths.Length == cutShot)
                    : default;
                var elimId = !string.IsNullOrEmpty(stopped.AthleteId) ? stopped.AthleteId : active[^1].AthleteId;
                eliminatedAt[elimId] = cutShot;
            }
        }

        var activeRows = finalists
            .Where(f => !eliminatedAt.ContainsKey(f.AthleteId))
            .OrderByDescending(f => f.ShotTenths.Sum())
            .ToList();

        var eliminatedRows = finalists
            .Where(f => eliminatedAt.ContainsKey(f.AthleteId))
            .OrderByDescending(f => eliminatedAt[f.AthleteId])
            .ThenByDescending(f => f.ShotTenths.Sum())
            .ToList();

        var ordered = activeRows.Concat(eliminatedRows).ToList();
        var safeCutoffTotal = activeRows.Count >= 2 ? activeRows[^2].ShotTenths.Sum() : 0;

        var results = new List<FinalsEliminationEntry>(ordered.Count);
        for (var i = 0; i < ordered.Count; i++)
        {
            var f = ordered[i];
            var s1 = f.ShotTenths.Take(5).Sum();
            var s2 = f.ShotTenths.Skip(5).Take(5).Sum();
            var last = f.ShotTenths.Length > 0 ? f.ShotTenths[^1] : 0;
            var total = f.ShotTenths.Sum();
            var isElim = eliminatedAt.TryGetValue(f.AthleteId, out var elimShot);
            var isShootOff = shootOffSet.Contains(f.AthleteId);
            var deltaFromCut = total - safeCutoffTotal;

            var status = isElim
                ? $"ELIMINATED · S{elimShot}"
                : isShootOff
                    ? "SHOOT-OFF TIE"
                    : i == 0
                        ? "LEADER · GOLD PACE"
                        : i == activeRows.Count - 1 && activeRows.Count > 2
                            ? $"{new FixedPointTenths(deltaFromCut)} · CUT DANGER"
                            : $"{new FixedPointTenths(total - activeRows[0].ShotTenths.Sum())} · SAFE";

            results.Add(new FinalsEliminationEntry(
                Rank: i + 1,
                AthleteId: f.AthleteId,
                AthleteName: f.AthleteName,
                CentreName: f.CentreName,
                Stage1Series1Tenths: s1,
                Stage1Series2Tenths: s2,
                LastShotTenths: last,
                TotalTenths: total,
                ShotsFired: f.ShotTenths.Length,
                IsEliminated: isElim,
                EliminatedAfterShot: isElim ? elimShot : null,
                RequiresShootOff: isShootOff,
                DeltaFromCutTenths: deltaFromCut,
                StatusLabel: status));
        }

        return results;
    }

    public void AddOfficerSignature(OfficerSignature signature)
    {
        ArgumentNullException.ThrowIfNull(signature);
        if (_signatures.Any(s => string.Equals(s.OfficerId, signature.OfficerId, StringComparison.OrdinalIgnoreCase)))
            throw new InvalidOperationException($"Officer '{signature.OfficerId}' has already signed this match.");
        _signatures.Add(signature);
    }

    /// <summary>
    /// Enforces Dual-Key Official Ratification:
    /// 1. SHA-256 hash chain must be 100% intact;
    /// 2. Zero open jury protests;
    /// 3. At least 2 distinct officer signers with distinct roles (e.g., ChiefRangeOfficer + RtsJuryChair).
    /// </summary>
    public MatchRatificationManifest RatifyMatch(
        string matchId,
        string championshipName,
        string category,
        string venue,
        DateTimeOffset? ratifiedAtUtc = null)
    {
        var chainCheck = VerifyCurrentChain();
        if (!chainCheck.IsIntact)
            throw new InvalidOperationException($"Cannot ratify match: score ledger chain verification failed ({chainCheck.FailureReason}).");

        if (_protests.Any(p => p.Status == JuryProtestStatus.Open))
            throw new InvalidOperationException("Cannot ratify match while one or more Jury protests remain OPEN.");

        if (_rulePack.DualKeyRatificationRequired)
        {
            var distinctRoles = _signatures.Select(s => s.Role).Distinct(StringComparer.OrdinalIgnoreCase).Count();
            var distinctOfficers = _signatures.Select(s => s.OfficerId).Distinct(StringComparer.OrdinalIgnoreCase).Count();
            if (distinctRoles < 2 || distinctOfficers < 2)
            {
                throw new InvalidOperationException(
                    "Dual-key official ratification requires at least 2 distinct officers across 2 distinct roles (e.g., ChiefRangeOfficer + RtsJuryChair).");
            }
        }

        _lifecycleState = MatchLifecycleState.RatifiedOfficial;
        return new MatchRatificationManifest(
            MatchId: matchId,
            ChampionshipName: championshipName,
            Category: category,
            Venue: venue,
            RulePackId: _rulePack.PackId,
            RulePackSha256Hex: _rulePack.PackSha256Hex,
            LifecycleState: _lifecycleState,
            ScoreLedgerRootSha256Hex: chainCheck.TipHashHex,
            VerifiedEventCount: chainCheck.VerifiedEventCount,
            OfficerSignatures: [.. _signatures],
            RatifiedAtUtc: ratifiedAtUtc ?? DateTimeOffset.UtcNow);
    }
}
