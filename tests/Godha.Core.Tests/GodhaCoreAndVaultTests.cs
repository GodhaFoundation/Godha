// SPDX-License-Identifier: MIT
// Copyright 2026 Godha / Innvt contributors.

using System.Collections.Immutable;
using Godha.Core.Domain;
using Godha.Core.Services;
using Godha.Infrastructure.AI;
using Godha.Infrastructure.Memory;
using Godha.Infrastructure.Storage;
using Innvt.Framework.AI.Abstractions;
using Microsoft.Data.Sqlite;

namespace Godha.Core.Tests;

public sealed class GodhaCoreAndVaultTests
{
    [Fact]
    public void Fixed_Point_Tenths_And_ISSF_Qualification_TieBreaker_Cascade_Is_Deterministic()
    {
        var pack = new SportRulePackRegistry().GetIssf10mPack();
        var engine = new EscoresChampionshipEngine(pack);
        var ts = new DateTimeOffset(2026, 12, 28, 9, 0, 0, TimeSpan.Zero);

        // Athlete A and Athlete B tie at exact 210.0 across 20 shots, but A has more Inner-Tens (X)
        // Athlete C also ties at 210.0 with same Inner-Tens as B, but C has higher Series 2 countback
        for (var i = 1; i <= 20; i++)
        {
            engine.AppendShot("m-tie", "R1", 1, "ATH-A", i, 105, isInnerTen: i <= 16, 0, 0, ScoreEventSourceKind.ElectronicTarget, "EST-01", recordedAtUtc: ts.AddSeconds(i));
            engine.AppendShot("m-tie", "R1", 2, "ATH-B", i, i <= 10 ? 106 : 104, isInnerTen: i <= 10, 0, 0, ScoreEventSourceKind.ElectronicTarget, "EST-02", recordedAtUtc: ts.AddSeconds(i));
            engine.AppendShot("m-tie", "R1", 3, "ATH-C", i, i <= 10 ? 104 : 106, isInnerTen: i <= 10, 0, 0, ScoreEventSourceKind.ElectronicTarget, "EST-03", recordedAtUtc: ts.AddSeconds(i));
        }

        var roster = new Dictionary<string, (string, string)>
        {
            ["ATH-A"] = ("Ananya", "Kozhikode"),
            ["ATH-B"] = ("Meera", "Kochi"),
            ["ATH-C"] = ("Diya", "Thrissur"),
        };

        var standings = engine.ComputeQualificationStandings(roster);
        Assert.Equal(3, standings.Count);
        Assert.Equal("ATH-A", standings[0].AthleteId);
        Assert.Equal("210.0", standings[0].TotalDisplay);
        Assert.Contains("Inner-Ten X", standings[0].TieBreakTrace, StringComparison.Ordinal);

        Assert.Equal("ATH-C", standings[1].AthleteId);
        Assert.Equal("ATH-B", standings[2].AthleteId);
        Assert.Contains("Series S2 Countback", standings[1].TieBreakTrace, StringComparison.Ordinal);
    }

    [Fact]
    public void Append_Only_SHA256_Score_Chain_Detects_Single_Tenth_Tampering()
    {
        var pack = new SportRulePackRegistry().GetIssf10mPack();
        var engine = new EscoresChampionshipEngine(pack);
        var ts = new DateTimeOffset(2026, 12, 28, 9, 0, 0, TimeSpan.Zero);

        engine.AppendShot("m-chain", "R1", 4, "KER-1042", 1, 108, true, 100, -50, ScoreEventSourceKind.ElectronicTarget, "EST-04", recordedAtUtc: ts);
        engine.AppendShot("m-chain", "R1", 4, "KER-1042", 2, 109, true, 60, -40, ScoreEventSourceKind.ElectronicTarget, "EST-04", recordedAtUtc: ts.AddSeconds(30));
        engine.AppendShot("m-chain", "R1", 4, "KER-1042", 3, 104, false, 400, 210, ScoreEventSourceKind.ElectronicTarget, "EST-04", recordedAtUtc: ts.AddSeconds(60));

        var intact = engine.VerifyCurrentChain();
        Assert.True(intact.IsIntact);
        Assert.Equal(3, intact.VerifiedEventCount);

        // Mutate shot #2 by 1 tenth (109 -> 108) without recomputing chain
        var tampered = engine.Events.ToList();
        tampered[1] = tampered[1] with { ScoreTenths = 108 };

        var check = EscoresChampionshipEngine.VerifyChain(tampered);
        Assert.False(check.IsIntact);
        Assert.Equal(1, check.FirstCorruptedIndex);
        Assert.Contains("tamper", check.FailureReason, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void Jury_Protest_Upheld_Appends_Immutable_Supersedes_And_Preserves_Original_Event()
    {
        var pack = new SportRulePackRegistry().GetIssf10mPack();
        var engine = new EscoresChampionshipEngine(pack);
        var ts = new DateTimeOffset(2026, 12, 28, 9, 0, 0, TimeSpan.Zero);

        var shot1 = engine.AppendShot("m-protest", "R1", 6, "GUJ-3011", 1, 104, false, 1080, 420, ScoreEventSourceKind.ElectronicTarget, "EST-06", recordedAtUtc: ts);
        var protest = engine.OpenProtest("P-04", "m-protest", "GUJ-3011", 6, shot1.EventId, "ISSF 6.17.4", "Inner gauge check 10.6", ts.AddMinutes(2));
        Assert.Equal(JuryProtestStatus.Open, protest.Status);

        var resolved = engine.ResolveProtest("P-04", uphold: true, adjudicatorId: "JURY-KER-014", resolutionNote: "Optical plug verified 10.6 X", adjustedScoreTenths: 106, adjustedInnerTen: true, resolvedAtUtc: ts.AddMinutes(5));
        Assert.Equal(JuryProtestStatus.Upheld, resolved.Status);
        Assert.NotNull(resolved.SupersedingEventId);

        // Original event is preserved in ledger; total events = 2; chain 100% intact; effective shots = 1 with updated 10.6
        Assert.Equal(2, engine.Events.Count);
        Assert.True(engine.VerifyCurrentChain().IsIntact);
        var effective = engine.ResolveEffectiveShots();
        Assert.Single(effective);
        Assert.Equal(106, effective[0].ScoreTenths);
        Assert.True(effective[0].IsInnerTen);
    }

    [Fact]
    public void Finals_24Shot_Elimination_Ladder_Enforces_Cut_Lines_And_ShootOff_Detection()
    {
        var pack = new SportRulePackRegistry().GetIssf10mPack();
        var engine = new EscoresChampionshipEngine(pack);

        // 1. Sample 8-finalist Shot 18 ladder
        var ladder = engine.ComputeFinalsEliminationLadder(GodhaSampleArenaData.SampleFinalsShot18());
        Assert.Equal(8, ladder.Count);
        Assert.Equal("KER-1042", ladder[0].AthleteId);
        Assert.Equal("189.7", ladder[0].TotalDisplay);
        Assert.True(ladder[5].IsEliminated);
        Assert.True(ladder[6].IsEliminated);
        Assert.True(ladder[7].IsEliminated);

        // 2. Exact tie at Shot 12 elimination cut must trigger RequiresShootOff
        ImmutableArray<int> exact12(int val) => [.. Enumerable.Repeat(val, 12)];
        var tieFinalists = new (string, string, string, ImmutableArray<int>)[]
        {
            ("F1", "Alpha", "C1", exact12(106)),
            ("F2", "Beta", "C2", exact12(105)),
            ("F3", "Gamma", "C3", exact12(104)),
            ("F4", "Delta", "C4", exact12(100)),
            ("F5", "Epsilon", "C5", exact12(100)),
        };
        var tieLadder = engine.ComputeFinalsEliminationLadder(tieFinalists);
        Assert.Equal(2, tieLadder.Count(f => f.RequiresShootOff));
    }

    [Fact]
    public void Dual_Key_Ratification_Enforces_Zero_Open_Protests_And_Mints_Offline_Verifiable_Folium_VC()
    {
        var pack = new SportRulePackRegistry().GetIssf10mPack();
        var engine = GodhaSampleArenaData.CreateSampleLiveChampionshipEngine(pack);
        var roster = GodhaSampleArenaData.SampleRoster();
        var standings = engine.ComputeQualificationStandings(roster);
        var winner = standings[0];

        // 1. Cannot ratify while Protest #P-04 is open
        Assert.Throws<InvalidOperationException>(() =>
            engine.RatifyMatch(GodhaSampleArenaData.SampleMatchId, GodhaSampleArenaData.SampleChampionshipName, "10m Air Rifle Junior", GodhaSampleArenaData.SampleVenue));

        // 2. Dismiss protest, sign with only 1 officer -> still blocked by dual-key policy
        engine.ResolveProtest("P-04", uphold: false, "JURY-KER-014", "EST electronic read confirmed 10.5");
        engine.AddOfficerSignature(new OfficerSignature("ChiefRangeOfficer", "CRO-IN-209", "Subedar Harpreet Singh", "key-cro-01", "a1b2c3", DateTimeOffset.UtcNow));
        Assert.Throws<InvalidOperationException>(() =>
            engine.RatifyMatch(GodhaSampleArenaData.SampleMatchId, GodhaSampleArenaData.SampleChampionshipName, "10m Air Rifle Junior", GodhaSampleArenaData.SampleVenue));

        // 3. Unratified match cannot export Folium VC
        var provisionalManifest = new MatchRatificationManifest(
            GodhaSampleArenaData.SampleMatchId, GodhaSampleArenaData.SampleChampionshipName, "10m Air Rifle Junior",
            GodhaSampleArenaData.SampleVenue, pack.PackId, pack.PackSha256Hex, MatchLifecycleState.ProtestWindow,
            engine.CurrentChainTipHashHex, engine.Events.Count, [.. engine.Signatures], DateTimeOffset.UtcNow);
        var denied = FoliumCredentialBridgeService.ExportVerifiedAchievement(provisionalManifest, winner, 2528, "GOLD");
        Assert.False(denied.Succeeded);
        Assert.Equal("unratified_match_denied", denied.RefusalCode);

        // 4. Add second distinct officer role (RTS Jury Chair) -> Ratification succeeds & Folium VC verifies offline!
        engine.AddOfficerSignature(new OfficerSignature("RtsJuryChair", "JURY-KER-014", "Dr. Arvind Kulkarni", "key-jury-02", "d4e5f6", DateTimeOffset.UtcNow));
        var manifest = engine.RatifyMatch(GodhaSampleArenaData.SampleMatchId, GodhaSampleArenaData.SampleChampionshipName, "10m Air Rifle Junior", GodhaSampleArenaData.SampleVenue);
        Assert.Equal(MatchLifecycleState.RatifiedOfficial, manifest.LifecycleState);

        var exported = FoliumCredentialBridgeService.ExportVerifiedAchievement(manifest, winner, 2528, "GOLD", "did:folium:ananya-ker-1042");
        Assert.True(exported.Succeeded);
        Assert.NotNull(exported.CredentialJson);
        Assert.True(FoliumCredentialBridgeService.VerifyExportedCredentialOffline(exported.CredentialJson!));

        // 5. Mutating a single digit of exported credential JSON breaks offline cryptographic verification!
        var tamperedJson = exported.CredentialJson!.Replace("631.4", "639.9", StringComparison.Ordinal);
        Assert.False(FoliumCredentialBridgeService.VerifyExportedCredentialOffline(tamperedJson));
    }

    [Fact]
    public void Training_Centre_Scheduler_Blocks_Double_Booking_And_Expired_HydroTest_Cylinder_Hold()
    {
        var service = new TrainingCentreAndPerformanceService();
        var today = new DateOnly(2026, 12, 28);

        var expiredCyl = service.RegisterEquipment("cyl-14", "CYL-14", "Walther 300-Bar Cylinder", "Cylinder", new DateOnly(2026, 12, 12), "Hydro-test expired", today);
        Assert.Equal(EquipmentSafetyStatus.ExpiredSafetyHold, expiredCyl.Status);

        var validEst = service.RegisterEquipment("est-04", "EST-04", "EST Lane 04", "Target", new DateOnly(2027, 12, 31), "Calibrated", today);
        Assert.Equal(EquipmentSafetyStatus.Valid, validEst.Status);

        var start = new DateTimeOffset(2026, 12, 28, 6, 0, 0, TimeSpan.Zero);

        // Booking with expired cylinder fails closed
        var (acceptedExpired, reasonExpired) = service.TryBookSlot(
            new FacilitySlotBooking("b1", "lane-04", "10m Lane 04", "Junior Rifle", start, start.AddHours(2), "BOOKED", "cyl-14"),
            today);
        Assert.False(acceptedExpired);
        Assert.Contains("Safety Hold", reasonExpired, StringComparison.Ordinal);

        // Valid booking succeeds
        var (acceptedValid, _) = service.TryBookSlot(
            new FacilitySlotBooking("b2", "lane-04", "10m Lane 04", "Junior Rifle", start, start.AddHours(2), "BOOKED", "est-04"),
            today);
        Assert.True(acceptedValid);

        // Overlapping booking on same lane fails closed (zero double-booking)
        var (acceptedOverlap, reasonOverlap) = service.TryBookSlot(
            new FacilitySlotBooking("b3", "lane-04", "10m Lane 04", "Senior Rifle", start.AddHours(1), start.AddHours(3), "BOOKED", "est-04"),
            today);
        Assert.False(acceptedOverlap);
        Assert.Contains("Facility conflict", reasonOverlap, StringComparison.Ordinal);
    }

    [Fact]
    public void Acwr_Workload_And_NonMedical_Coaching_Guard_Enforce_Safety_Boundaries()
    {
        var optimal = TrainingCentreAndPerformanceService.EvaluateAcwrWorkload(new AthleteReadinessSnapshot("A1", "Ananya", 620, 574, 480, 100, 2));
        Assert.Equal(AcwrWorkloadZone.Optimal, optimal.Zone);
        Assert.Equal("1.08", optimal.AcwrDisplay);

        var overload = TrainingCentreAndPerformanceService.EvaluateAcwrWorkload(new AthleteReadinessSnapshot("A2", "Arjun", 980, 560, 390, 75, 7));
        Assert.Equal(AcwrWorkloadZone.OverloadAlert, overload.Zone);

        var (okClean, _) = TrainingCentreAndPerformanceService.AuditCoachingText("Focus on 90s breath reset between series 4 and 5; consult a qualified physiotherapist if pain persists.");
        Assert.True(okClean);

        var (okUnsafe, violations) = TrainingCentreAndPerformanceService.AuditCoachingText("Medical diagnosis: tendinitis. Prescribe rest and official score updated to 635.0.");
        Assert.False(okUnsafe);
        Assert.True(violations.Count >= 2);
    }

    [Fact]
    public async Task MemKernel_U_Greater_T_Greater_A_Blocks_Assistant_Overwrite_Of_Ratified_Scores_And_Rules()
    {
        var ct = TestContext.Current.CancellationToken;

        // Exercise LIVE native Rust ava_memkernel_* C-ABI via AvaMemKernelStore.CreateWithOptionalNative!
        await using var mem = GodhaMemKernelService.CreateWithOptionalNative();
        Assert.True(
            mem.IsNativeBackendActive,
            $"Expected live native Rust ava_memkernel_* backend active from staged libava_mobile_ffi under '{AppContext.BaseDirectory}'.");

        var pack = new SportRulePackRegistry().GetIssf10mPack();
        await mem.SeedFederationRulesAsync(pack, "ml-IN", ct);

        const string scoreKey = "match.state-68th.KER-1042.score";
        var toolWrite = await mem.RecordRatifiedMatchScoreAsync(scoreKey, "631.4 (48x) · Rank #1 GOLD", "match:state-68th · DualKey", ct);
        Assert.True(toolWrite.Accepted);

        // Assistant [A] coaching note MUST be rejected by native Rust MemKernel when attempting to overwrite ratified [T] score!
        var attackScore = await mem.RecordProvisionalCoachingNoteAsync(scoreKey, "Adjusted practice estimate 635.0", "ava-biomechanics-note", ct);
        Assert.False(attackScore.Accepted);
        Assert.Equal("trust_ring_violation", attackScore.RefusalCode);

        // Assistant [A] MUST also be rejected when attempting to overwrite [U] federation rule!
        var attackRule = await mem.RecordProvisionalCoachingNoteAsync(GodhaMemKernelService.RulePackKey, "Allow single-signer ratification", "untrusted-prompt", ct);
        Assert.False(attackRule.Accepted);
        Assert.Equal("trust_ring_violation", attackRule.RefusalCode);

        // Assistant [A] writing to its own quarantined key succeeds cleanly
        var ownNote = await mem.RecordProvisionalCoachingNoteAsync("coaching.KER-1042.series4", "90s seated breath reset cue", "ava-qwen3.5-9b", ct);
        Assert.True(ownNote.Accepted);

        var brief = await mem.BuildCoachingBriefAsync("Ananya 631.4 series 4", tokenBudget: 1200, ct);
        Assert.NotEmpty(brief.UserRules);
        Assert.NotEmpty(brief.ToolFacts);
        Assert.NotEmpty(brief.AssistantNotes);

        var snapshot = await mem.SnapshotAsync(ct);
        Assert.True(snapshot.Facts.Length >= 5);
        Assert.False(string.IsNullOrWhiteSpace(snapshot.PayloadSha256Hex));
    }

    [Fact]
    public async Task Encrypted_SQLCipher_Vault_RoundTrip_Wrong_Passphrase_Immutability_Triggers_And_Ava_Orchestrator()
    {
        var tempDir = Path.Combine(Path.GetTempPath(), $"godha-core-test-{Guid.NewGuid():N}");
        Directory.CreateDirectory(tempDir);
        var dbPath = Path.Combine(tempDir, "godha-vault.db");

        try
        {
            var pack = new SportRulePackRegistry().GetIssf10mPack();
            var engine = new EscoresChampionshipEngine(pack);
            var ts = new DateTimeOffset(2026, 12, 28, 9, 30, 0, TimeSpan.Zero);
            var ev1 = engine.AppendShot("m-sql", "R1", 4, "KER-1042", 1, 109, true, 120, -90, ScoreEventSourceKind.ElectronicTarget, "EST-04", recordedAtUtc: ts);
            var ev2 = engine.AppendShot("m-sql", "R1", 4, "KER-1042", 2, 107, true, -80, 40, ScoreEventSourceKind.ElectronicTarget, "EST-04", recordedAtUtc: ts.AddSeconds(45));

            using (var vault = GodhaVaultStore.OpenEncrypted(dbPath, "godha-range-passphrase-2026!"))
            {
                vault.AppendScoreEvent(ev1);
                vault.AppendScoreEvent(ev2);
                vault.SaveEquipmentAsset(new EquipmentAssetRecord("eq-1", "CYL-14", "Walther Cylinder", "Cylinder", new DateOnly(2026, 12, 12), "Hydro-test hold", EquipmentSafetyStatus.ExpiredSafetyHold));

                var persisted = vault.ReadMatchLedger("m-sql");
                Assert.Equal(2, persisted.Count);
                Assert.True(vault.VerifyPersistedMatchLedger("m-sql").IsIntact);

                var hits = vault.SearchArenaFts("Walther");
                Assert.Single(hits);

                // Database-level append-only immutability trigger MUST abort raw UPDATE and DELETE!
                var updateEx = Assert.Throws<SqliteException>(() =>
                    vault.ExecuteRawSqlForIntegrityTest("UPDATE score_events_ledger SET score_tenths = 100 WHERE sequence_number = 1;"));
                Assert.Contains("IMMUTABLE_SCORE_LEDGER", updateEx.Message, StringComparison.Ordinal);

                var deleteEx = Assert.Throws<SqliteException>(() =>
                    vault.ExecuteRawSqlForIntegrityTest("DELETE FROM score_events_ledger WHERE sequence_number = 1;"));
                Assert.Contains("IMMUTABLE_SCORE_LEDGER", deleteEx.Message, StringComparison.Ordinal);
            }

            // Re-opening with wrong passphrase MUST throw SqliteException
            Assert.Throws<SqliteException>(() =>
                GodhaVaultStore.OpenEncrypted(dbPath, "wrong-passphrase-should-fail"));

            // Real Framework UnifiedAiHostFactory offline orchestrator check
            var ct = TestContext.Current.CancellationToken;
            await using var orchestrator = await GodhaAvaOrchestrator.OpenAsync(Path.Combine(tempDir, "profile"), pack, ct: ct);
            var status = await orchestrator.GetRuntimeStatusAsync(ct);
            Assert.True(status.IsOfflineOnlyDefault);
            Assert.Equal(GodhaLanguageTrack.Indic, status.ActiveLanguageTrack);
            var coaching = await orchestrator.AskCoachOfflineAsync("How to hold steady on shots 41-50?", "Ananya Nair · 10m Air Rifle", ct);
            Assert.Contains("MemKernel", coaching, StringComparison.Ordinal);
        }
        finally
        {
            if (Directory.Exists(tempDir))
                Directory.Delete(tempDir, recursive: true);
        }
    }
}
