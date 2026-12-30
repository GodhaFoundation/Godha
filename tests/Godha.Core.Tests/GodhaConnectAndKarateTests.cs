// SPDX-License-Identifier: MIT
// Copyright 2026 Godha / Innvt contributors.

using System.Collections.Immutable;
using System.Text;
using System.Text.Json;
using Godha.Core.Crypto;
using Godha.Core.Domain;
using Godha.Core.Services;
using Godha.Infrastructure.Memory;
using Godha.Infrastructure.Storage;
using Microsoft.Data.Sqlite;

namespace Godha.Core.Tests;

public sealed class GodhaConnectAndKarateTests
{
    [Fact]
    public void Declarative_Shotokan_Pack_Supports_TenKyu_EightBelt_Custom_And_Wkf_Jka_Flags()
    {
        var defaultPack = ShotokanKarateEngine.LoadDefaultEmbeddedPack();
        Assert.Equal(BeltSchemePreset.TenKyuTenDan, defaultPack.SchemePreset);
        Assert.Equal(KarateRulesetFlag.HybridWkfJka, defaultPack.RulesetFlag);
        Assert.Equal(12, defaultPack.Ranks.Length);

        var engine = new ShotokanKarateEngine(defaultPack);
        var (okShodan, _) = engine.CheckGradingEligibility("DAN_1", athleteAgeYears: 16, tenureMonthsSincePriorRank: 14, verifiedMatHours: 200);
        Assert.True(okShodan);

        var (underAgeOk, underAgeReason) = engine.CheckGradingEligibility("DAN_1", athleteAgeYears: 11, tenureMonthsSincePriorRank: 14, verifiedMatHours: 200);
        Assert.False(underAgeOk);
        Assert.Contains("Minimum age", underAgeReason, StringComparison.Ordinal);

        // Verify 8-belt JKA Shobu Ippon custom tenant pack parses cleanly without code changes
        const string eightBeltJkaJson = """
            {
              "schemaVersion": "godha.discipline-pack.v2",
              "packId": "shotokan-karate-kyu-dan-v1-jka-8belt",
              "version": "1.0.0",
              "disciplineFamily": "martial-arts.karate.shotokan",
              "tenantSlug": "custom-jka-dojo",
              "organizationName": "Custom JKA Eight-Belt Dojo",
              "lineageStyle": "JKA",
              "governance": {
                "dualKeyRatificationRequired": true,
                "minimumExaminerSigners": 2,
                "requiredDistinctExaminerRoles": ["BranchSensei", "ChiefInstructor"],
                "appendOnlySha256Ledger": true,
                "memKernelTrustRingPrecedence": "U > T > A",
                "minorPrivacyDefault": "InitialsOnly",
                "dpdpAct2023Compliant": true,
                "foliumCredentialType": "GodhaMartialArtsRankCredential"
              },
              "beltHierarchy": {
                "schemePreset": "EightBeltKyuTenDan",
                "ranks": [
                  { "orderIndex": 1, "rankCode": "KYU_8", "tier": "Kyu", "displayName": "White Belt", "beltColorHex": "#FFFFFF", "minTenureMonths": 0, "minMatHours": 0, "requiredKatas": ["Heian Shodan"], "kumiteRequirement": "None", "dualKeyExaminersRequired": true },
                  { "orderIndex": 9, "rankCode": "DAN_1", "tier": "Dan", "displayName": "Shodan", "beltColorHex": "#0B0E11", "minTenureMonths": 12, "minMatHours": 160, "requiredKatas": ["Bassai Dai"], "kumiteRequirement": "JiyuKumite", "dualKeyExaminersRequired": true }
                ]
              },
              "competitionRules": {
                "rulesetFlag": "JKA",
                "kata": { "scoringMode": "FlagSystem", "judgeCount": 5, "dropHighestAndLowest": true, "scoreScaleMinTenths": 50, "scoreScaleMaxTenths": 100, "prohibitFloatingPointScores": true },
                "kumite": { "scoringModel": "JkaShobuIppon", "boutDurationSeconds": 120, "juniorBoutDurationSeconds": 90, "ipponPoints": 2, "wazaAriPoints": 1, "yukoPoints": 0, "mercyGapPoints": null, "senshuEnabled": false, "penaltyLadder": ["Chukoku", "Keikoku", "Hansoku-Chui", "Hansoku"], "repechageEnabled": false }
              }
            }
            """;
        var jkaPack = ShotokanKarateEngine.ParseAndValidatePackJson(eightBeltJkaJson);
        Assert.Equal(BeltSchemePreset.EightBeltKyuTenDan, jkaPack.SchemePreset);
        Assert.Equal(KarateRulesetFlag.Jka, jkaPack.RulesetFlag);
        Assert.Equal(KumiteScoringModel.JkaShobuIppon, jkaPack.KumiteModel);
    }

    [Fact]
    public void Shotokan_Kata_FixedPoint_Tenths_FlagSystem_And_Kumite_Bout_Engine_Are_Deterministic()
    {
        var pack = ShotokanKarateEngine.LoadDefaultEmbeddedPack();
        var engine = new ShotokanKarateEngine(pack);

        // WKF 7-judge fixed-point tenths: drops lowest (72) and highest (84), sums middle 5 = 390 -> 39.0, avg 7.8
        var kata = engine.EvaluateKataFixedPointTenths("ATH-K1", "Bassai Dai", [76, 80, 72, 78, 84, 77, 79]);
        Assert.Equal(72, kata.DroppedLowTenths);
        Assert.Equal(84, kata.DroppedHighTenths);
        Assert.Equal(390, kata.CountedTotalTenths);
        Assert.Equal("39.0", kata.TotalDisplay);
        Assert.Equal("7.8", kata.AverageDisplay);

        // Traditional 5-judge Flag System
        var (flagWinner, akaFlags, aoFlags) = ShotokanKarateEngine.EvaluateKataFlagSystem("AKA-1", "AO-2", [true, true, false, true, true]);
        Assert.Equal("AKA-1", flagWinner);
        Assert.Equal(4, akaFlags);
        Assert.Equal(1, aoFlags);

        // Kumite Ippon (3) + Waza-ari (2) + Yuko (1) + Senshu tie-breaker
        var bout = engine.CreateKumiteBout("bout-01", "AKA-1", "AO-2");
        bout = engine.RecordKumiteScore(bout, "AKA-1", "YUKO");      // 1-0, AKA gets Senshu
        bout = engine.RecordKumiteScore(bout, "AO-2", "WAZA_ARI");   // 1-2
        bout = engine.RecordKumiteScore(bout, "AKA-1", "IPPON");     // 4-2
        bout = engine.RecordKumiteScore(bout, "AO-2", "WAZA_ARI");   // 4-4 tie
        Assert.Equal("AKA-1", bout.SenshuHolderId);
        var decided = ShotokanKarateEngine.FinalizeKumiteAtTimeExpiry(bout);
        Assert.True(decided.IsFinished);
        Assert.Equal("AKA-1", decided.WinnerAthleteId);
        Assert.Equal("SenshuTieBreaker", decided.ResolutionReason);

        // Hansoku 4th penalty disqualifies penalized athlete immediately
        var pBout = engine.CreateKumiteBout("bout-02", "AKA-1", "AO-2");
        for (var i = 0; i < 4; i++)
            pBout = engine.RecordKumitePenalty(pBout, "AO-2");
        Assert.True(pBout.IsFinished);
        Assert.Equal("AKA-1", pBout.WinnerAthleteId);
        Assert.Equal("HansokuDisqualification", pBout.ResolutionReason);
    }

    [Fact]
    public void Dual_Key_Grading_Ratification_Hash_Chain_And_SQLCipher_MultiTenant_Isolation_And_Immutable_Triggers()
    {
        var tempDir = Path.Combine(Path.GetTempPath(), $"godha-connect-vault-{Guid.NewGuid():N}");
        Directory.CreateDirectory(tempDir);
        var dbPath = Path.Combine(tempDir, "godha-connect.db");

        try
        {
            var pack = ShotokanKarateEngine.LoadDefaultEmbeddedPack();
            var engine = new ShotokanKarateEngine(pack);
            var ts = new DateTimeOffset(2026, 12, 28, 10, 0, 0, TimeSpan.Zero);

            var senseiSig = new OfficerSignature("BranchSensei", "SENSEI-PSK-02", "Sensei Rajesh Nair", "key-bs-02", "aa11bb", ts);
            var shihanSig = new OfficerSignature("ChiefInstructor", "SHIHAN-PSK-01", "Shihan Puliyanmakkal", "key-ci-01", "cc22dd", ts);

            // Single-signer grading attempt MUST be rejected!
            Assert.Throws<InvalidOperationException>(() =>
                engine.RatifyAndAppendGrading("org-psk-001", "dojo-hombu", "grd-dec-2026", "ATH-PSK-101", "KYU_1", "DAN_1", 82, 85, 84, true, [senseiSig], ts));

            // Dual-key ratification succeeds and chains SHA-256 cleanly
            var ev1 = engine.RatifyAndAppendGrading("org-psk-001", "dojo-hombu", "grd-dec-2026", "ATH-PSK-101", "KYU_1", "DAN_1", 82, 85, 84, true, [senseiSig, shihanSig], ts);
            Assert.True(ShotokanKarateEngine.VerifyGradingChain(engine.GradingEvents).IsIntact);

            // Single-tenth tamper breaks grading hash chain!
            var tampered = new[] { ev1 with { KataTenths = 86 } };
            var tamperCheck = ShotokanKarateEngine.VerifyGradingChain(tampered);
            Assert.False(tamperCheck.IsIntact);
            Assert.Contains("tamper", tamperCheck.FailureReason, StringComparison.OrdinalIgnoreCase);

            using var vault = GodhaVaultStore.OpenEncrypted(dbPath, "godha-connect-passphrase-2026!");

            // Persist two distinct tenants & two distinct branches inside one encrypted SQLCipher vault
            vault.SaveTenantBranch(new TenantBranchRecord("org-psk-001", "dojo-hombu", "Hombu Main Dojo", null, "Main Rd", "Kottayam", "Kerala", "686001", "IN", "Shihan", [pack.PackId], true, null));
            vault.SaveTenantBranch(new TenantBranchRecord("org-psk-001", "dojo-kochi", "Kochi Branch", null, "Complex", "Kochi", "Kerala", "682011", "IN", "Sensei", [pack.PackId], true, null));
            vault.SaveTenantBranch(new TenantBranchRecord("org-other-999", "dojo-other", "Other Org Dojo", null, "Other Rd", "Pune", "MH", "411001", "IN", "Coach", [pack.PackId], true, null));

            Assert.Equal(2, vault.ReadTenantBranches("org-psk-001").Count);
            Assert.Single(vault.ReadTenantBranches("org-other-999"));
            Assert.DoesNotContain(vault.ReadTenantBranches("org-other-999"), b => b.TenantId == "org-psk-001");

            // Strict (tenant_id, branch_id) athlete isolation
            vault.SaveTenantAthlete(new TenantAthleteRecord("org-psk-001", "dojo-hombu", "ATH-PSK-101", "Aarav Menon", IsMinor: true, GuardianConsent: null, CurrentRankCode: "DAN_1"));
            vault.SaveTenantAthlete(new TenantAthleteRecord("org-psk-001", "dojo-kochi", "ATH-PSK-202", "Devika Krishnan", IsMinor: false, GuardianConsent: null, CurrentRankCode: "KYU_3"));
            vault.SaveTenantAthlete(new TenantAthleteRecord("org-other-999", "dojo-hombu", "ATH-OTH-001", "External Student", IsMinor: false, GuardianConsent: null, CurrentRankCode: "KYU_5"));

            var hombuAthletes = vault.ReadTenantAthletes("org-psk-001", "dojo-hombu");
            Assert.Single(hombuAthletes);
            Assert.Equal("ATH-PSK-101", hombuAthletes[0].AthleteId);
            Assert.Equal(PublicDisplayNameMode.InitialsOnly, hombuAthletes[0].ResolveEffectiveDisplayMode());

            // Persist grading event and verify IMMUTABLE_GRADING_LEDGER database triggers block UPDATE and DELETE!
            vault.AppendGradingEvent(ev1);
            Assert.True(vault.VerifyPersistedGradingLedger("org-psk-001").IsIntact);
            Assert.Empty(vault.ReadTenantGradingLedger("org-other-999"));

            var updateEx = Assert.Throws<SqliteException>(() =>
                vault.ExecuteRawSqlForIntegrityTest("UPDATE grading_events_ledger SET kata_tenths = 95 WHERE event_id = '" + ev1.EventId + "';"));
            Assert.Contains("IMMUTABLE_GRADING_LEDGER", updateEx.Message, StringComparison.Ordinal);

            var deleteEx = Assert.Throws<SqliteException>(() =>
                vault.ExecuteRawSqlForIntegrityTest("DELETE FROM grading_events_ledger WHERE event_id = '" + ev1.EventId + "';"));
            Assert.Contains("IMMUTABLE_GRADING_LEDGER", deleteEx.Message, StringComparison.Ordinal);
        }
        finally
        {
            if (Directory.Exists(tempDir))
                Directory.Delete(tempDir, recursive: true);
        }
    }

    [Fact]
    public void Godha_Connect_V1_Endpoints_Enforce_Cors_ETag_OptedIn_Instructors_And_DPDP_Minor_Enrollment_Consent()
    {
        var (service, pubKey, secKey, whSecret) = GodhaConnectService.CreatePuliyanmakkalSampleService();
        const string slug = "puliyanmakkal-shotokan";
        const string origin = "https://puliyanmakkalshotokankarate.org";

        // 1. Untrusted Origin rejected 403 for gdc_pub_* key
        var deniedOrigin = service.GetTenantProfile(slug, pubKey, originHeader: "https://evil-scraper.example");
        Assert.Equal(403, deniedOrigin.StatusCode);
        Assert.Equal("cors_origin_denied", deniedOrigin.ErrorCode);

        // 2. Allowlisted Origin succeeds 200 with strong ETag, stale-while-revalidate=86400, and 304 on If-None-Match
        var profile = service.GetTenantProfile(slug, pubKey, originHeader: origin);
        Assert.Equal(200, profile.StatusCode);
        Assert.Equal("did:web:puliyanmakkalshotokankarate.org", profile.Body!.IssuerDidWeb);
        Assert.Equal(TenantHierarchyMode.AssociationToBranchDirect, profile.Body.HierarchyMode);
        Assert.Contains("stale-while-revalidate=86400", profile.CacheControl, StringComparison.Ordinal);
        Assert.Contains("tenant:puliyanmakkal-shotokan", profile.CacheTags, StringComparison.Ordinal);
        Assert.Equal(origin, profile.AccessControlAllowOrigin);

        var notModified = service.GetTenantProfile(slug, pubKey, originHeader: origin, ifNoneMatch: profile.ETag);
        Assert.Equal(304, notModified.StatusCode);

        // 3. Opted-in instructors roll filters out opted-out private instructors
        var instructors = service.ListOptedInInstructors(slug, secKey);
        Assert.Equal(200, instructors.StatusCode);
        Assert.Single(instructors.Body);
        Assert.Equal("Shihan Puliyanmakkal", instructors.Body[0].DisplayName);

        // 4. Branches & schedules filter cleanly with optional Level 1 Region bypassed
        var branches = service.ListBranches(slug, pubKey, originHeader: origin);
        Assert.Equal(2, branches.Body.Length);
        var schedules = service.ListSchedules(slug, pubKey, originHeader: origin, branchId: "dojo-hombu", ageGroup: "juniors");
        Assert.Single(schedules.Body);

        // 5. Minor (<18) enrollment WITHOUT DPDP Guardian Consent MUST fail 422
        var minorNoConsent = service.SubmitEnrollment(
            slug, pubKey, "11111111-1111-4111-8111-111111111111",
            new EnrollmentIntakeRequest(
                EnrollmentMode.Trial, "dojo-hombu", "sch-kids-01", "shotokan-karate-kyu-dan-v1", "ml-IN",
                "Aarav Menon", IsMinor: true, "8_to_12", null, null, null, GuardianConsent: null, DpdpNoticeAccepted: true),
            originHeader: origin);
        Assert.Equal(422, minorNoConsent.StatusCode);
        Assert.Equal("dpdp_guardian_consent_required", minorNoConsent.ErrorCode);

        // 6. Minor (<18) enrollment WITH DPDP Guardian Consent succeeds 201, defaults InitialsOnly, and webhook contains ZERO minor name/PII!
        var now = new DateTimeOffset(2026, 12, 28, 12, 30, 0, TimeSpan.Zero);
        var consent = new DpdpGuardianConsentRecord(
            "Meera Menon", "Mother", "+91-9847000001", "meera@example.com", "dpdp-2023-in-v1",
            ConsentGranted: true, PublicDisplayNameMode.InitialsOnly, now);
        var minorOk = service.SubmitEnrollment(
            slug, pubKey, "22222222-2222-4222-8222-222222222222",
            new EnrollmentIntakeRequest(
                EnrollmentMode.Trial, "dojo-hombu", "sch-kids-01", "shotokan-karate-kyu-dan-v1", "ml-IN",
                "Aarav Menon", IsMinor: true, "8_to_12", null, null, null, GuardianConsent: consent, DpdpNoticeAccepted: true),
            originHeader: origin,
            receivedAtUtc: now);
        Assert.Equal(201, minorOk.StatusCode);
        Assert.True(minorOk.Body!.GuardianConsentCaptured);
        Assert.Equal(PublicDisplayNameMode.InitialsOnly, minorOk.Body.EffectiveDisplayMode);

        // Verify emitted enrollment.submitted webhook signature & zero raw minor PII!
        var enrollWh = Assert.Single(service.EmittedWebhooks);
        Assert.Equal("enrollment.submitted", enrollWh.EventName);
        Assert.DoesNotContain("Aarav Menon", enrollWh.RawJsonBody, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("9847000001", enrollWh.RawJsonBody, StringComparison.Ordinal);

        var seen = new HashSet<string>(StringComparer.Ordinal);
        var (sigOk, sigCode) = GodhaWebhookSigner.VerifyWebhookDelivery(
            whSecret, enrollWh.TimestampUnixSeconds, enrollWh.RawJsonBody, enrollWh.Signature256Header, enrollWh.DeliveryId, seen, now.AddSeconds(15));
        Assert.True(sigOk, sigCode);

        // Idempotency-Key conflict on different payload returns 409
        var conflict = service.SubmitEnrollment(
            slug, pubKey, "22222222-2222-4222-8222-222222222222",
            new EnrollmentIntakeRequest(
                EnrollmentMode.Trial, "dojo-hombu", "sch-kids-01", "shotokan-karate-kyu-dan-v1", "ml-IN",
                "Different Applicant", IsMinor: false, "18_to_35", null, null, null, null, DpdpNoticeAccepted: true),
            originHeader: origin);
        Assert.Equal(409, conflict.StatusCode);
    }

    [Fact]
    public void Exact_Code_Belt_Verification_DPDP_InitialsOnly_Folium_VC20_And_Revocation_Webhook_Replay_Guard()
    {
        var pack = ShotokanKarateEngine.LoadDefaultEmbeddedPack();
        var (service, pubKey, _, whSecret) = GodhaConnectService.CreatePuliyanmakkalSampleService(pack);
        const string slug = "puliyanmakkal-shotokan";
        const string origin = "https://puliyanmakkalshotokankarate.org";
        var now = new DateTimeOffset(2026, 12, 28, 13, 0, 0, TimeSpan.Zero);

        var senseiSig = new OfficerSignature("BranchSensei", "SENSEI-PSK-02", "Sensei Rajesh Nair", "key-bs-02", "11aa22", now);
        var shihanSig = new OfficerSignature("ChiefInstructor", "SHIHAN-PSK-01", "Shihan Puliyanmakkal", "key-ci-01", "33bb44", now);
        var karateEngine = new ShotokanKarateEngine(pack);
        var gradingEv = karateEngine.RatifyAndAppendGrading("org-psk-001", "dojo-hombu", "grd-2026-12", "ATH-MINOR-01", "KYU_1", "DAN_1", 84, 86, 85, true, [senseiSig, shihanSig], now);

        var cred = new RatifiedBeltCredentialRecord(
            CertificateCode: "PSK-DAN1-2026-0042",
            TenantId: "org-psk-001",
            TenantSlug: slug,
            BranchId: "dojo-hombu",
            BranchName: "Hombu Main Dojo",
            AthleteId: "ATH-MINOR-01",
            AthleteFullName: "Aarav Menon",
            IsMinor: true,
            DisplayNameMode: PublicDisplayNameMode.InitialsOnly,
            RankCode: "DAN_1",
            RankDisplayTitle: "1st Dan · Black Belt (Shodan)",
            DisciplinePackId: pack.PackId,
            SyllabusPackSha256: pack.PackSha256Hex,
            LedgerRootSha256: gradingEv.EntryHashHex,
            IssuerDidWeb: "did:web:puliyanmakkalshotokankarate.org",
            BitstringStatusListUrl: "https://puliyanmakkalshotokankarate.org/.well-known/godha-status-list/2026-v1",
            BitstringStatusListIndex: 42,
            BitstringStatusListVersion: "2026-v1",
            ExaminerSignatures: [senseiSig, shihanSig],
            RatifiedAtUtc: now);

        // Mint offline-verifiable Folium W3C VC 2.0 belt credential & verify offline + tamper detection
        var pilotKeySet = FoliumCredentialBridgeService.CreatePuliyanmakkalPilotKeySet();
        var vcExport = FoliumCredentialBridgeService.ExportVerifiedMartialArtsRankCredential(
            cred,
            athleteFoliumDid: "did:folium:aarav-minor-01",
            examinerSigningKeys: pilotKeySet.DualExaminerKeys);
        Assert.True(vcExport.Succeeded);
        Assert.NotNull(vcExport.CredentialJson);
        Assert.True(FoliumCredentialBridgeService.VerifyExportedCredentialOffline(vcExport.CredentialJson!));
        Assert.Contains("A. M.", vcExport.CredentialJson!, StringComparison.Ordinal);
        Assert.DoesNotContain("Aarav Menon", vcExport.CredentialJson!, StringComparison.Ordinal);
        Assert.False(FoliumCredentialBridgeService.VerifyExportedCredentialOffline(vcExport.CredentialJson!.Replace("Shodan", "Godan", StringComparison.Ordinal)));

        _ = service.RegisterRatifiedBeltCredential(cred with { FoliumVcJson = vcExport.CredentialJson }, now);

        // Wildcard or name-search attempt MUST fail 400
        var badLookup = service.VerifyCredentialByExactCode(slug, "Aarav*", pubKey, originHeader: origin);
        Assert.Equal(400, badLookup.StatusCode);

        // Unknown exact code returns uniform non-enumerating 404 NOT_FOUND
        var missing = service.VerifyCredentialByExactCode(slug, "PSK-DAN1-2026-9999", pubKey, originHeader: origin);
        Assert.Equal(404, missing.StatusCode);
        Assert.Equal(CredentialVerificationStatus.NotFound, missing.Body!.Status);

        // Exact-code lookup returns VALID with minor redacted to "A. M." (InitialsOnly)
        var verified = service.VerifyCredentialByExactCode(slug, "PSK-DAN1-2026-0042", pubKey, originHeader: origin);
        Assert.Equal(200, verified.StatusCode);
        Assert.Equal(CredentialVerificationStatus.Valid, verified.Body!.Status);
        Assert.Equal("A. M.", verified.Body.DisplayName);
        Assert.Equal(PublicDisplayNameMode.InitialsOnly, verified.Body.DisplayNameMode);
        Assert.Equal("did:web:puliyanmakkalshotokankarate.org", verified.Body.IssuerDidWeb);
        Assert.Equal("eddsa-jcs-2022", verified.Body.FoliumVc20ProofSuite);
        Assert.Equal(2, verified.Body.ExaminerSigners.Length);

        // Revoke credential -> emits signed certificate.revoked webhook with forceBitstringRefresh=true
        var revWh = service.RevokeCredential(slug, "PSK-DAN1-2026-0042", "SupersededByReissue", "2026-v2", now.AddMinutes(2));
        Assert.Equal("certificate.revoked", revWh.EventName);
        Assert.True(revWh.ForceBitstringRefresh);
        using (var whDoc = JsonDocument.Parse(revWh.RawJsonBody))
        {
            Assert.True(whDoc.RootElement.GetProperty("payload").GetProperty("forceBitstringRefresh").GetBoolean());
            Assert.Equal("2026-v2", whDoc.RootElement.GetProperty("payload").GetProperty("bitstringStatusListVersion").GetString());
        }

        // Verify constant-time signature, <=300s replay window, and duplicate delivery-id rejection
        var seenIds = new HashSet<string>(StringComparer.Ordinal);
        var (okFresh, _) = GodhaWebhookSigner.VerifyWebhookDelivery(whSecret, revWh.TimestampUnixSeconds, revWh.RawJsonBody, revWh.Signature256Header, revWh.DeliveryId, seenIds, now.AddMinutes(3));
        Assert.True(okFresh);

        var (okDup, dupCode) = GodhaWebhookSigner.VerifyWebhookDelivery(whSecret, revWh.TimestampUnixSeconds, revWh.RawJsonBody, revWh.Signature256Header, revWh.DeliveryId, seenIds, now.AddMinutes(3));
        Assert.False(okDup);
        Assert.Equal("duplicate_delivery_id", dupCode);

        var (okStale, staleCode) = GodhaWebhookSigner.VerifyWebhookDelivery(whSecret, revWh.TimestampUnixSeconds, revWh.RawJsonBody, revWh.Signature256Header, Guid.NewGuid().ToString("D"), new HashSet<string>(StringComparer.Ordinal), now.AddMinutes(10));
        Assert.False(okStale);
        Assert.Equal("timestamp_replay_window_exceeded", staleCode);

        var (okTamper, tamperCode) = GodhaWebhookSigner.VerifyWebhookDelivery(whSecret, revWh.TimestampUnixSeconds, revWh.RawJsonBody + " ", revWh.Signature256Header, Guid.NewGuid().ToString("D"), new HashSet<string>(StringComparer.Ordinal), now.AddMinutes(3));
        Assert.False(okTamper);
        Assert.Equal("signature_mismatch", tamperCode);

        // Subsequent exact-code lookup immediately reflects REVOKED status
        var afterRevoke = service.VerifyCredentialByExactCode(slug, "PSK-DAN1-2026-0042", pubKey, originHeader: origin);
        Assert.Equal(200, afterRevoke.StatusCode);
        Assert.Equal(CredentialVerificationStatus.Revoked, afterRevoke.Body!.Status);
        Assert.Equal("SupersededByReissue", afterRevoke.Body.RevocationReasonCode);
    }

    [Fact]
    public async Task Live_Native_MemKernel_Protects_Shotokan_Ratified_Dan_Rank_From_Assistant_Kata_Coaching_Overwrite()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var mem = GodhaMemKernelService.CreateWithOptionalNative();
        Assert.True(mem.IsNativeBackendActive, "Expected live native Rust ava_memkernel_* backend active from Wave 30 libava_mobile_ffi.");

        const string beltKey = "connect.puliyanmakkal-shotokan.ATH-MINOR-01.rank";
        var toolWrite = await mem.RecordRatifiedMatchScoreAsync(beltKey, "DAN_1 Shodan · Dual-Key Signed · PSK-DAN1-2026-0042", "grading:grd-2026-12", ct);
        Assert.True(toolWrite.Accepted);

        var coachingAttack = await mem.RecordProvisionalCoachingNoteAsync(beltKey, "Promote to DAN_2 based on practice Kata video", "ava-kata-pose-advisor", ct);
        Assert.False(coachingAttack.Accepted);
        Assert.Equal("trust_ring_violation", coachingAttack.RefusalCode);
    }

    [Fact]
    public void Rfc8032_Ed25519_Test_Vector1_And_DidKey_Multicodec_RoundTrip_Pass()
    {
        // IETF RFC 8032 Section 7.1 TEST 1 (empty message)
        var seed = Convert.FromHexString("9d61b19deffd5a60ba844af492ec2cc44449c5697b326919703bac031cae7f60");
        const string expectedPubHex = "d75a980182b10ab7d54bfed3c964073a0ee172f3daa62325af021a68f707511a";
        const string expectedSigHex =
            "e5564300c360ac729086e2cc806e828a84877f1eb8e5d974d873e06522490155" +
            "5fb8821590a33bacc61e39701cf9b46bd25bf5f0595bbe24655141438e7a100b";

        var kp = GodhaEd25519.FromSeed(seed);
        Assert.Equal(expectedPubHex, Convert.ToHexString(kp.PublicKey32).ToLowerInvariant());
        Assert.StartsWith("did:key:z6Mk", kp.DidKey, StringComparison.Ordinal);
        Assert.True(GodhaEd25519.TryDecodeDidKey(kp.DidKey, out var decodedPub));
        Assert.Equal(kp.PublicKey32, decodedPub);

        var sig = GodhaEd25519.Sign([], kp.Seed32);
        Assert.Equal(expectedSigHex, Convert.ToHexString(sig).ToLowerInvariant());
        Assert.True(GodhaEd25519.Verify([], sig, kp.PublicKey32));
        Assert.False(GodhaEd25519.Verify(Encoding.UTF8.GetBytes("x"), sig, kp.PublicKey32));

        // SnV P0-2 canonical & small-order guards: reject S >= L and low-order/identity public keys
        var nonCanonicalSig = (byte[])sig.Clone();
        byte[] orderL =
        [
            0xed, 0xd3, 0xf5, 0x5c, 0x1a, 0x63, 0x12, 0x58,
            0xd6, 0x9c, 0xf7, 0xa2, 0xde, 0xf9, 0xde, 0x14,
            0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00,
            0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x10,
        ];
        orderL.CopyTo(nonCanonicalSig.AsSpan(32));
        Assert.False(GodhaEd25519.Verify([], nonCanonicalSig, kp.PublicKey32));

        var identityPub = new byte[32];
        identityPub[0] = 0x01;
        Assert.False(GodhaEd25519.Verify([], sig, identityPub));
        Assert.False(GodhaEd25519.Verify([], sig, new byte[32]));
    }

    [Fact]
    public void DualKey_EdDsaJcs2022_Shotokan_Belt_VC20_And_Folium_Interop_Fixture_Bundle_RoundTrip_Pass()
    {
        var tempDir = Path.Combine(Path.GetTempPath(), $"godha-folium-interop-{Guid.NewGuid():N}");
        try
        {
            var bundle = FoliumCredentialBridgeService.ExportPuliyanmakkalFoliumInteropFixtureBundle(tempDir);
            Assert.Equal("PSK-DAN1-2026-0042", bundle.CertificateCode);
            Assert.Equal("eddsa-jcs-2022", bundle.Cryptosuite);
            Assert.Equal("mldsa87-jcs-2026", bundle.PqcCryptosuite);
            Assert.Equal("godha-folium-vc-v2", bundle.CompositeContext);
            Assert.Equal("did:web:puliyanmakkalshotokankarate.org", bundle.IssuerDidWeb);
            Assert.True(File.Exists(bundle.ValidCredentialPath));
            Assert.True(File.Exists(bundle.TamperedCredentialPath));
            Assert.True(File.Exists(bundle.TamperedPqcCredentialPath));
            Assert.True(File.Exists(bundle.DidWebKeyDocumentPath));
            Assert.True(File.Exists(bundle.ActiveStatusListPath));
            Assert.True(File.Exists(bundle.RevokedStatusListPath));
            Assert.True(File.Exists(bundle.ChecksumsPath));

            var validJson = File.ReadAllText(bundle.ValidCredentialPath);
            Assert.DoesNotContain("Aarav Menon", validJson, StringComparison.OrdinalIgnoreCase);
            Assert.Contains("A. M.", validJson, StringComparison.Ordinal);
            Assert.Contains("eddsa-jcs-2022", validJson, StringComparison.Ordinal);
            Assert.Contains("mldsa87-jcs-2026", validJson, StringComparison.Ordinal);
            Assert.Contains("godha-folium-vc-v2", validJson, StringComparison.Ordinal);
            Assert.Contains("ratified_tool", validJson, StringComparison.Ordinal);

            var validCred = JsonSerializer.Deserialize<GodhaShotokanBeltCredential>(validJson)!;
            var tamperedCred = JsonSerializer.Deserialize<GodhaShotokanBeltCredential>(File.ReadAllText(bundle.TamperedCredentialPath))!;
            var tamperedPqcCred = JsonSerializer.Deserialize<GodhaShotokanBeltCredential>(File.ReadAllText(bundle.TamperedPqcCredentialPath))!;
            var didWeb = JsonSerializer.Deserialize<GodhaDidWebKeyDocument>(File.ReadAllText(bundle.DidWebKeyDocumentPath))!;
            var activeList = JsonSerializer.Deserialize<GodhaBitstringStatusListV1>(File.ReadAllText(bundle.ActiveStatusListPath))!;
            var revokedList = JsonSerializer.Deserialize<GodhaBitstringStatusListV1>(File.ReadAllText(bundle.RevokedStatusListPath))!;

            // Verify pinned did:web key document carries both Ed25519 (32 B) and ML-DSA-87 (2592 B) keys
            Assert.NotNull(didWeb.VerificationMethodMlDsa87PublicKeys);
            Assert.Equal(2, didWeb.VerificationMethodMlDsa87PublicKeys!.Count);
            Assert.All(didWeb.VerificationMethodMlDsa87PublicKeys.Values, k => Assert.Equal(2592, k.Length));
            Assert.NotNull(didWeb.StatusListMlDsa87PublicKey);
            Assert.Equal(2592, didWeb.StatusListMlDsa87PublicKey!.Length);

            // Canonical JCS envelope matches Folium byte-for-byte ("v": "godha-connect-v1-shotokan-vc-2.0-jcs")
            var canonicalUtf8 = Encoding.UTF8.GetString(FoliumCredentialBridgeService.BuildShotokanCanonicalSigningBytes(validCred));
            Assert.Contains("\"v\":\"godha-connect-v1-shotokan-vc-2.0-jcs\"", canonicalUtf8, StringComparison.Ordinal);

            // 1. Valid dual-key Composite Ed25519+ML-DSA-87 + active Bitstring Status List -> PASS
            Assert.True(validCred.IsMinor);
            Assert.False(validCred.HasRevocableGuardianConsent);
            Assert.Equal(PublicDisplayNameMode.InitialsOnly, validCred.DisplayNameMode);
            Assert.Equal("A. M.", validCred.HolderDisplayName);
            Assert.Equal(2, validCred.ExaminerProofs.Length);
            Assert.All(validCred.ExaminerProofs, p =>
            {
                Assert.Equal("mldsa87-jcs-2026", p.PqcCryptosuite);
                Assert.Equal("godha-folium-vc-v2", p.CompositeContext);
                Assert.Equal(2592, Convert.FromBase64String(p.MlDsa87PublicKeyBase64!).Length);
                Assert.Equal(4691, Convert.FromBase64String(p.CompositeSignatureBase64!).Length);
                Assert.Equal(4627, Convert.FromBase64String(p.MlDsa87SignatureBase64!).Length);
            });
            Assert.True(FoliumCredentialBridgeService.VerifyDualKeyShotokanBeltOffline(validCred, didWeb, activeList));
            Assert.True(FoliumCredentialBridgeService.VerifyExportedCredentialOffline(validJson));

            // 2. Tampered rank -> REJECTED
            Assert.False(FoliumCredentialBridgeService.VerifyDualKeyShotokanBeltOffline(tamperedCred, didWeb, activeList));

            // 2b. Tampered ML-DSA-87 half (classical Ed25519 still valid!) -> FAIL-CLOSED REJECTED
            var pqcCanonical = FoliumCredentialBridgeService.BuildShotokanCanonicalSigningBytes(tamperedPqcCred);
            Assert.True(GodhaEd25519.Verify(
                pqcCanonical,
                Convert.FromBase64String(tamperedPqcCred.ExaminerProofs[0].SignatureBase64),
                didWeb.VerificationMethodPublicKeys[tamperedPqcCred.ExaminerProofs[0].VerificationMethod]));
            Assert.False(FoliumCredentialBridgeService.VerifyDualKeyShotokanBeltOffline(tamperedPqcCred, didWeb, activeList));

            // 2c. Stripped PQC suite/signature -> FAIL-CLOSED REJECTED
            var strippedPqc = validCred with { PqcCryptosuite = null };
            Assert.False(FoliumCredentialBridgeService.VerifyDualKeyShotokanBeltOffline(strippedPqc, didWeb, activeList));

            // 3. Revoked W3C Bitstring Status List (bit #42) -> REJECTED
            Assert.False(FoliumCredentialBridgeService.VerifyDualKeyShotokanBeltOffline(validCred, didWeb, revokedList));

            // 4. Single-key proof -> REJECTED
            var singleKey = validCred with { ExaminerProofs = [validCred.ExaminerProofs[0]] };
            Assert.False(FoliumCredentialBridgeService.VerifyDualKeyShotokanBeltOffline(singleKey, didWeb, activeList));

            // 5. Reused key across 2 roles -> REJECTED at export AND verify
            var keySet = FoliumCredentialBridgeService.CreatePuliyanmakkalPilotKeySet();
            var pack = ShotokanKarateEngine.LoadDefaultEmbeddedPack();
            var now = new DateTimeOffset(2026, 12, 29, 6, 0, 0, TimeSpan.Zero);
            var dupRecord = new RatifiedBeltCredentialRecord(
                CertificateCode: "PSK-DAN1-2026-0099",
                TenantId: "org-psk-001",
                TenantSlug: "puliyanmakkal-shotokan",
                BranchId: "dojo-hombu",
                BranchName: "Hombu Main Dojo",
                AthleteId: "ATH-MINOR-02",
                AthleteFullName: "Devika Nair",
                IsMinor: true,
                DisplayNameMode: PublicDisplayNameMode.FullNameAdult, // Must be fail-closed redacted to InitialsOnly!
                RankCode: "DAN_1",
                RankDisplayTitle: "1st Dan · Black Belt (Shodan)",
                DisciplinePackId: pack.PackId,
                SyllabusPackSha256: pack.PackSha256Hex,
                LedgerRootSha256: validCred.LedgerRootSha256,
                IssuerDidWeb: keySet.IssuerDidWeb,
                BitstringStatusListUrl: validCred.BitstringStatusListId!,
                BitstringStatusListIndex: 99,
                BitstringStatusListVersion: "2026-v1",
                ExaminerSignatures:
                [
                    new OfficerSignature("BranchSensei", "SENSEI-PSK-02", "Sensei Rajesh Nair", "branch-sensei-1", "11", now),
                    new OfficerSignature("ChiefInstructor", "SHIHAN-PSK-01", "Shihan Puliyanmakkal", "chief-instructor-1", "22", now),
                ],
                RatifiedAtUtc: now);

            var reusedExport = FoliumCredentialBridgeService.ExportVerifiedMartialArtsRankCredential(
                dupRecord,
                examinerSigningKeys: [keySet.ChiefInstructorKey, keySet.ChiefInstructorKey with { Role = "BranchSensei" }]);
            Assert.False(reusedExport.Succeeded);
            Assert.Equal("dual_key_examiners_missing", reusedExport.RefusalCode);

            // 6. Minor (<18) requesting FullNameAdult without guardian consent -> fail-closed InitialsOnly ("D. N.")
            //    and unbound subject URI (urn:godha:athlete:..., never synthesized deterministic did:key)
            var failClosedExport = FoliumCredentialBridgeService.ExportVerifiedMartialArtsRankCredential(
                dupRecord,
                examinerSigningKeys: keySet.DualExaminerKeys,
                hasRevocableGuardianConsent: false);
            Assert.True(failClosedExport.Succeeded);
            Assert.Contains("\"HolderDisplayName\": \"D. N.\"", failClosedExport.CredentialJson!, StringComparison.Ordinal);
            Assert.Contains("\"HolderDid\": \"urn:godha:athlete:puliyanmakkal-shotokan:ATH-MINOR-02\"", failClosedExport.CredentialJson!, StringComparison.Ordinal);
            Assert.DoesNotContain("Devika Nair", failClosedExport.CredentialJson!, StringComparison.OrdinalIgnoreCase);

            // 7. Forbidden public PII metadata -> REJECTED
            var piiLeak = validCred with
            {
                AdditionalPublicMetadata = validCred.AdditionalPublicMetadata.Add("guardianPhone", "+91-9847000001"),
            };
            Assert.False(FoliumCredentialBridgeService.VerifyDualKeyShotokanBeltOffline(piiLeak, didWeb, activeList));
        }
        finally
        {
            if (Directory.Exists(tempDir))
                Directory.Delete(tempDir, recursive: true);
        }
    }

    [Fact]
    public void SnV_207_Unbound_Issuance_Never_Synthesizes_Deterministic_DidKey_And_Requires_Explicit_Examiner_Keys()
    {
        var pack = ShotokanKarateEngine.LoadDefaultEmbeddedPack();
        var now = new DateTimeOffset(2026, 12, 30, 8, 30, 0, TimeSpan.Zero);
        const string issuerDidWeb = "did:web:puliyanmakkalshotokankarate.org";

        // Generate real CSPRNG dual-key examiner signing keys (zero deterministic fixture labels)
        var senseiEd = GodhaEd25519.GenerateKeyPair();
        var senseiMl = GodhaEd25519.GenerateMlDsa87KeyPair();
        var chiefEd = GodhaEd25519.GenerateKeyPair();
        var chiefMl = GodhaEd25519.GenerateMlDsa87KeyPair();

        Assert.Equal(32, senseiMl.Seed32.Length);
        Assert.Equal(2592, senseiMl.PublicKey2592.Length);
        Assert.Equal(4896, senseiMl.PrivateKey4896.Length);
        Assert.False(senseiMl.PublicKey2592.AsSpan().SequenceEqual(chiefMl.PublicKey2592));

        var senseiKey = new GodhaExaminerSigningKey(
            Role: "BranchSensei",
            OfficerDisplayName: "Sensei Rajesh Nair",
            KeyFragment: "branch-sensei-live-1",
            Seed32: senseiEd.Seed32,
            PublicKey32: senseiEd.PublicKey32,
            DidKey: senseiEd.DidKey,
            MlDsa87Seed32: senseiMl.Seed32,
            MlDsa87PublicKey2592: senseiMl.PublicKey2592);

        var chiefKey = new GodhaExaminerSigningKey(
            Role: "ChiefInstructor",
            OfficerDisplayName: "Shihan Puliyanmakkal",
            KeyFragment: "chief-instructor-live-1",
            Seed32: chiefEd.Seed32,
            PublicKey32: chiefEd.PublicKey32,
            DidKey: chiefEd.DidKey,
            MlDsa87Seed32: chiefMl.Seed32,
            MlDsa87PublicKey2592: chiefMl.PublicKey2592);

        var didDoc = new GodhaDidWebKeyDocument(
            DidWeb: issuerDidWeb,
            VerificationMethodPublicKeys: ImmutableDictionary<string, byte[]>.Empty
                .Add($"{issuerDidWeb}#{senseiKey.KeyFragment}", senseiKey.PublicKey32)
                .Add($"{issuerDidWeb}#{chiefKey.KeyFragment}", chiefKey.PublicKey32),
            StatusListPublicKey: null,
            VerificationMethodMlDsa87PublicKeys: ImmutableDictionary<string, byte[]>.Empty
                .Add($"{issuerDidWeb}#{senseiKey.KeyFragment}", senseiKey.MlDsa87PublicKey2592!)
                .Add($"{issuerDidWeb}#{chiefKey.KeyFragment}", chiefKey.MlDsa87PublicKey2592!),
            StatusListMlDsa87PublicKey: null);

        var record = new RatifiedBeltCredentialRecord(
            CertificateCode: "PSK-DAN1-2026-0077",
            TenantId: "org-psk-001",
            TenantSlug: "puliyanmakkal-shotokan",
            BranchId: "dojo-hombu",
            BranchName: "Hombu Main Dojo",
            AthleteId: "ATH-UNBOUND-77",
            AthleteFullName: "Arjun Krishnan",
            IsMinor: false,
            DisplayNameMode: PublicDisplayNameMode.FullNameAdult,
            RankCode: "DAN_1",
            RankDisplayTitle: "1st Dan · Black Belt (Shodan)",
            DisciplinePackId: pack.PackId,
            SyllabusPackSha256: pack.PackSha256Hex,
            LedgerRootSha256: GodhaEd25519.ComputeSha256Hex("snv-207-ledger-root"),
            IssuerDidWeb: issuerDidWeb,
            BitstringStatusListUrl: "https://puliyanmakkalshotokankarate.org/.well-known/bitstring-status/v1.json",
            BitstringStatusListIndex: 77,
            BitstringStatusListVersion: "2026-v1",
            ExaminerSignatures:
            [
                new OfficerSignature("BranchSensei", "SENSEI-PSK-02", "Sensei Rajesh Nair", "branch-sensei-live-1", "11", now),
                new OfficerSignature("ChiefInstructor", "SHIHAN-PSK-01", "Shihan Puliyanmakkal", "chief-instructor-live-1", "22", now),
            ],
            RatifiedAtUtc: now);

        // 1. Unbound issuance (null athleteFoliumDid) MUST emit urn:godha:athlete:{tenantSlug}:{athleteId}
        //    and NEVER synthesize a predictable deterministic did:key.
        var unboundExport = FoliumCredentialBridgeService.ExportVerifiedMartialArtsRankCredential(
            record,
            athleteFoliumDid: null,
            examinerSigningKeys: [senseiKey, chiefKey]);
        Assert.True(unboundExport.Succeeded);
        Assert.NotNull(unboundExport.CredentialJson);

        var unboundCred = JsonSerializer.Deserialize<GodhaShotokanBeltCredential>(unboundExport.CredentialJson!)!;
        Assert.Equal("urn:godha:athlete:puliyanmakkal-shotokan:ATH-UNBOUND-77", unboundCred.HolderDid);
        Assert.False(unboundCred.HolderDid.StartsWith("did:key:", StringComparison.Ordinal));
        Assert.False(GodhaEd25519.TryDecodeDidKey(unboundCred.HolderDid, out _));

#pragma warning disable GODHA001 // Negative regression assertion confirming the legacy predictable did:key is NEVER emitted.
        var legacyPredictableDidKey = GodhaEd25519.FromDeterministicLabel($"godha:holder:{record.TenantSlug}:{record.AthleteId}").DidKey;
#pragma warning restore GODHA001
        Assert.NotEqual(legacyPredictableDidKey, unboundCred.HolderDid);
        Assert.DoesNotContain(legacyPredictableDidKey, unboundExport.CredentialJson!, StringComparison.Ordinal);

        Assert.True(FoliumCredentialBridgeService.VerifyDualKeyShotokanBeltOffline(unboundCred, didDoc));
        Assert.True(FoliumCredentialBridgeService.VerifyExportedCredentialOffline(unboundExport.CredentialJson!));

        // 2. Whitespace athleteFoliumDid also emits the non-key unbound subject URI
        var whitespaceExport = FoliumCredentialBridgeService.ExportVerifiedMartialArtsRankCredential(
            record,
            athleteFoliumDid: "   ",
            examinerSigningKeys: [senseiKey, chiefKey]);
        Assert.True(whitespaceExport.Succeeded);
        var whitespaceCred = JsonSerializer.Deserialize<GodhaShotokanBeltCredential>(whitespaceExport.CredentialJson!)!;
        Assert.Equal("urn:godha:athlete:puliyanmakkal-shotokan:ATH-UNBOUND-77", whitespaceCred.HolderDid);

        // 3. Real holder-supplied Folium DID is preserved verbatim (trimmed)
        var realHolderDid = GodhaEd25519.GenerateKeyPair().DidKey;
        var boundExport = FoliumCredentialBridgeService.ExportVerifiedMartialArtsRankCredential(
            record,
            athleteFoliumDid: $"  {realHolderDid}  ",
            examinerSigningKeys: [senseiKey, chiefKey]);
        Assert.True(boundExport.Succeeded);
        var boundCred = JsonSerializer.Deserialize<GodhaShotokanBeltCredential>(boundExport.CredentialJson!)!;
        Assert.Equal(realHolderDid, boundCred.HolderDid);
        Assert.True(FoliumCredentialBridgeService.VerifyDualKeyShotokanBeltOffline(boundCred, didDoc));

        // 4. Omitting examinerSigningKeys or ML-DSA-87 material MUST fail closed (never derive deterministic examiner keys)
        var missingKeysExport = FoliumCredentialBridgeService.ExportVerifiedMartialArtsRankCredential(
            record,
            athleteFoliumDid: realHolderDid,
            examinerSigningKeys: null);
        Assert.False(missingKeysExport.Succeeded);
        Assert.Equal("dual_key_examiners_missing", missingKeysExport.RefusalCode);

        var missingPqcKeyExport = FoliumCredentialBridgeService.ExportVerifiedMartialArtsRankCredential(
            record,
            athleteFoliumDid: realHolderDid,
            examinerSigningKeys: [senseiKey with { MlDsa87Seed32 = null, MlDsa87PublicKey2592 = null }, chiefKey]);
        Assert.False(missingPqcKeyExport.Succeeded);
        Assert.Equal("dual_key_examiners_missing", missingPqcKeyExport.RefusalCode);

        // 5. Offline verifier rejects blank/empty HolderDid
        Assert.False(FoliumCredentialBridgeService.VerifyDualKeyShotokanBeltOffline(unboundCred with { HolderDid = "" }, didDoc));
        Assert.False(FoliumCredentialBridgeService.VerifyDualKeyShotokanBeltOffline(unboundCred with { HolderDid = "   " }, didDoc));
    }
}
