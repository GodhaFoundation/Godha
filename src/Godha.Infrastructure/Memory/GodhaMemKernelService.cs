// SPDX-License-Identifier: MIT
// Copyright 2026 Godha / Innvt contributors.

using System.Collections.Immutable;
using Godha.Core.Domain;
using Innvt.Framework.AI.Abstractions;
using Innvt.Framework.AI.Ava;

namespace Godha.Infrastructure.Memory;

/// <summary>
/// Godha's Sports Provenance Memory layer backed strictly by Innvt Framework's
/// <see cref="IMemKernelStore"/> (<see cref="AvaMemKernelStore"/>). Enforces <c>U &gt; T &gt; A</c>
/// trust isolation so provisional practice remarks and AI coaching notes (<c>[A]</c>) can NEVER
/// overwrite ratified official championship scores (<c>[T]</c>) or locked federation rules (<c>[U]</c>).
/// </summary>
public sealed class GodhaMemKernelService : IAsyncDisposable
{
    public const string RulePackKey = "sports.rule.active_federation_pack";
    public const string SafetyPolicyKey = "sports.rule.safety_and_minor_consent";
    public const string LanguagePreferenceKey = "sports.rule.coaching_language";

    private readonly IMemKernelStore _store;

    public GodhaMemKernelService(IMemKernelStore store)
    {
        ArgumentNullException.ThrowIfNull(store);
        _store = store;
    }

    public static GodhaMemKernelService CreateDefault(
        int capacityBytes = 512 * 1024,
        string? persistenceSnapshotPath = null) =>
        CreateWithOptionalNative(capacityBytes, persistenceSnapshotPath, stagedBaseDirectory: null);

    public static GodhaMemKernelService CreateInMemory(
        int capacityBytes = 512 * 1024,
        string? persistenceSnapshotPath = null)
    {
        var config = new MemKernelStoreConfig(
            CapacityBytes: capacityBytes,
            PersistenceSnapshotPath: persistenceSnapshotPath,
            Namespace: "godha.arena",
            EnforceStrictTrustPrecedence: true);
        return new GodhaMemKernelService(AvaMemKernelStore.CreateInMemory(config));
    }

    /// <summary>
    /// Opens live native Rust <c>ava_memkernel_*</c> from staged <c>libava_mobile_ffi</c> via
    /// <see cref="AvaMemKernelStore.CreateWithOptionalNative"/> when present (activating
    /// <see cref="IsNativeBackendActive"/> = true), falling back cleanly to the managed engine otherwise.
    /// </summary>
    public static GodhaMemKernelService CreateWithOptionalNative(
        int capacityBytes = 512 * 1024,
        string? persistenceSnapshotPath = null,
        string? stagedBaseDirectory = null)
    {
        var config = new MemKernelStoreConfig(
            CapacityBytes: capacityBytes,
            PersistenceSnapshotPath: persistenceSnapshotPath,
            Namespace: "godha.arena",
            EnforceStrictTrustPrecedence: true);

        IAvaMemKernelNativeApi? nativeApi = null;
        if (AvaNativeLibraryApi.TryLoadDefault(out var nativeLib, out _, stagedBaseDirectory) &&
            nativeLib.TryCreateMemKernelNativeApi(out var resolved))
        {
            nativeApi = resolved;
        }

        return new GodhaMemKernelService(AvaMemKernelStore.CreateWithOptionalNative(nativeApi, config));
    }

    public IMemKernelStore Store => _store;
    public bool IsNativeBackendActive => _store.IsNativeBackendActive;

    public async Task SeedFederationRulesAsync(
        SportRulePack activePack,
        string languageCode,
        CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(activePack);

        await _store.UpsertFactAsync(new MemKernelFact(
            Key: RulePackKey,
            Value: $"{activePack.PackId}@{activePack.Version} ({activePack.GoverningBody}) · SHA256:{activePack.PackSha256Hex[..16]} · Max:{activePack.MaxScoreFixed} · DualKey:{activePack.DualKeyRatificationRequired}",
            TrustRing: MemKernelTrustRing.User,
            Zone: MemKernelZone.Identity,
            SourceId: $"godha:rulepack:{activePack.PackId}",
            Tags: ImmutableArray.Create("federation-rule", "issf", "locked")), ct).ConfigureAwait(false);

        await _store.UpsertFactAsync(new MemKernelFact(
            Key: SafetyPolicyKey,
            Value: "Junior safety load caps enforced; expired compressed-air cylinders blocked from lane assignment; minor guardian consent required before external Folium credential export; zero medical diagnosis from AI coaching.",
            TrustRing: MemKernelTrustRing.User,
            Zone: MemKernelZone.Identity,
            SourceId: "godha:safety-charter:v1",
            Tags: ImmutableArray.Create("safety", "minor-consent", "non-medical")), ct).ConfigureAwait(false);

        await _store.UpsertFactAsync(new MemKernelFact(
            Key: LanguagePreferenceKey,
            Value: languageCode,
            TrustRing: MemKernelTrustRing.User,
            Zone: MemKernelZone.Identity,
            SourceId: "godha:preferences",
            Tags: ImmutableArray.Create("language", "indic")), ct).ConfigureAwait(false);
    }

    public Task<MemKernelUpsertResult> RecordRatifiedMatchScoreAsync(
        string key,
        string ratifiedScoreSummary,
        string matchAndLedgerCitation,
        CancellationToken ct = default) =>
        _store.UpsertFactAsync(new MemKernelFact(
            Key: key,
            Value: ratifiedScoreSummary,
            TrustRing: MemKernelTrustRing.Tool,
            Zone: MemKernelZone.VerifiedFacts,
            SourceId: matchAndLedgerCitation,
            Tags: ImmutableArray.Create("ratified-score", "championship", "verified")), ct);

    public Task<MemKernelUpsertResult> RecordProvisionalCoachingNoteAsync(
        string key,
        string coachingNoteOrAiInsight,
        string originLabel,
        CancellationToken ct = default) =>
        _store.UpsertFactAsync(new MemKernelFact(
            Key: key,
            Value: coachingNoteOrAiInsight,
            TrustRing: MemKernelTrustRing.Assistant,
            Zone: MemKernelZone.WorkingContext,
            SourceId: originLabel,
            Tags: ImmutableArray.Create("coaching", "biomechanics", "advisory")), ct);

    public Task<MemKernelSubagentBrief> BuildCoachingBriefAsync(
        string coachingTaskOrQuestion,
        int tokenBudget = 1200,
        CancellationToken ct = default) =>
        _store.BuildSubagentBriefAsync(coachingTaskOrQuestion, tokenBudget, ct);

    public Task<MemKernelIngestResult> IngestCoachingReportAsync(
        string task,
        string report,
        GodhaTrustRing trustRing,
        CancellationToken ct = default) =>
        _store.IngestSubagentReportAsync(task, report, MapTrustRing(trustRing), ct);

    public Task<MemKernelSnapshot> SnapshotAsync(CancellationToken ct = default) =>
        _store.SnapshotAsync(ct);

    public static MemKernelTrustRing MapTrustRing(GodhaTrustRing ring) => ring switch
    {
        GodhaTrustRing.UserFederationRule => MemKernelTrustRing.User,
        GodhaTrustRing.RatifiedOfficialRecord => MemKernelTrustRing.Tool,
        _ => MemKernelTrustRing.Assistant,
    };

    public ValueTask DisposeAsync() => _store.DisposeAsync();
}
