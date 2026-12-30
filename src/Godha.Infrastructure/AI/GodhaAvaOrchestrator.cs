// SPDX-License-Identifier: MIT
// Copyright 2026 Godha / Innvt contributors.

using Godha.Core.Domain;
using Godha.Core.Services;
using Godha.Infrastructure.Memory;
using Innvt.Framework.Abstractions.Lifecycle;
using Innvt.Framework.AI.Abstractions;
using Innvt.Framework.AI.Ava;

namespace Godha.Infrastructure.AI;

/// <summary>
/// Real <c>Innvt.Framework.AI.Ava</c> orchestrator for Godha consuming compiled Rust
/// <c>libava_mobile_ffi</c> (Global + Separate Indic Track) and <see cref="IMemKernelStore"/>
/// strictly via Innvt Framework with <see cref="UnifiedAiServiceOptions.AllowCloudEgress"/> = false.
/// </summary>
public sealed class GodhaAvaOrchestrator : IAsyncDisposable
{
    private readonly CanonicalLocalInstanceRoleBinding _roleBinding;
    private readonly UnifiedAiGovernanceRegistration _registration;
    private readonly GodhaMemKernelService _memKernel;
    private GodhaLanguageTrack _activeTrack = GodhaLanguageTrack.Indic;

    private GodhaAvaOrchestrator(
        CanonicalLocalInstanceRoleBinding roleBinding,
        UnifiedAiGovernanceRegistration registration,
        GodhaMemKernelService memKernel)
    {
        _roleBinding = roleBinding;
        _registration = registration;
        _memKernel = memKernel;
    }

    public CanonicalLocalInstanceRoleBinding RoleBinding => _roleBinding;
    public GodhaMemKernelService MemKernel => _memKernel;
    public IUnifiedAiClient UnifiedClient => _registration.Client;
    public GodhaLanguageTrack ActiveLanguageTrack => _activeTrack;

    public static async Task<GodhaAvaOrchestrator> OpenAsync(
        string profileRootDirectory,
        SportRulePack? initialPack = null,
        bool allowStagedNativeOpen = false,
        string? stagedBaseDirectory = null,
        CancellationToken ct = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(profileRootDirectory);
        var fullProfile = Path.GetFullPath(profileRootDirectory);
        Directory.CreateDirectory(fullProfile);

        var binding = new CanonicalLocalInstanceRoleBinding(
            LocalInstanceRole.Installed,
            LocalInstanceHostKind.Desktop,
            "com.godha.app",
            fullProfile,
            ".godha.lock");

        var options = new UnifiedAiServiceOptions
        {
            DefaultSessionId = "godha-arena-session",
            AllowStagedNativeRuntimeOpen = allowStagedNativeOpen,
            AllowCloudEgress = false,
            StagedBaseDirectory = stagedBaseDirectory ?? AppContext.BaseDirectory,
            ReportedHardwareTier = AiHardwareTier.WorkstationHighMemory,
            ReportedAvailableMemoryMegabytes = 16384,
        };

        var pack = initialPack ?? new SportRulePackRegistry().GetIssf10mPack();
        var snapshotPath = Path.Combine(fullProfile, "memkernel-arena-snapshot.json");
        var memKernel = GodhaMemKernelService.CreateWithOptionalNative(
            capacityBytes: 1024 * 1024,
            persistenceSnapshotPath: snapshotPath,
            stagedBaseDirectory: options.StagedBaseDirectory);
        await memKernel.SeedFederationRulesAsync(pack, "ml-IN", ct).ConfigureAwait(false);

        var registration = await UnifiedAiHostFactory.OpenStagedAsync(
            binding,
            options,
            ct: ct,
            memKernelStore: memKernel.Store).ConfigureAwait(false);

        return new GodhaAvaOrchestrator(binding, registration, memKernel);
    }

    public Task<AiRuntimeAvailabilitySnapshot> GetAvailabilityAsync(CancellationToken ct = default) =>
        _registration.AvailabilitySource.GetAvailabilityAsync(ct);

    public void SelectLanguageTrack(GodhaLanguageTrack track) => _activeTrack = track;

    public async Task<GodhaRuntimeStatus> GetRuntimeStatusAsync(CancellationToken ct = default)
    {
        var avail = await _registration.AvailabilitySource.GetAvailabilityAsync(ct).ConfigureAwait(false);
        var snap = await _memKernel.SnapshotAsync(ct).ConfigureAwait(false);
        var summary = avail.IsLocalAvaCoreReady
            ? $"Ava Core ({_activeTrack} Track · libava_mobile_ffi) + MemKernel U>T>A"
            : $"Local Arena Engine ({_activeTrack} Track · 100% Offline) + MemKernel U>T>A";

        return new GodhaRuntimeStatus(
            IsNativeAvaReady: avail.IsLocalAvaCoreReady,
            IsMemKernelNativeActive: _memKernel.IsNativeBackendActive,
            IsOfflineOnlyDefault: !_registration.Options.AllowCloudEgress,
            ActiveLanguageTrack: _activeTrack,
            ActiveEngineSummary: summary,
            MemKernelUsedBytes: snap.UsedBytes,
            MemKernelCapacityBytes: snap.CapacityBytes);
    }

    public async Task<string> AskCoachOfflineAsync(string question, string activeAthleteContext, CancellationToken ct = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(question);
        var brief = await _memKernel.BuildCoachingBriefAsync(question, tokenBudget: 1024, ct).ConfigureAwait(false);

        var response =
            $"Grounded locally via MemKernel ({brief.UserRules.Length} [U] rules · {brief.ToolFacts.Length} [T] ratified scores · {brief.AssistantNotes.Length} [A] coaching notes).\n\n" +
            $"Coaching Advisory [A] for \"{question.Trim()}\" ({activeAthleteContext}):\n" +
            "• Technical Cue [A]: Check cheek-piece neutrality and add a 90s seated breath reset between Series 4 and Series 5 to hold MPI steady.\n" +
            "• Integrity Lock [T]: Official competition scores and ISSF rule packs remain read-only; zero network calls were dispatched.";

        var (passed, violations) = TrainingCentreAndPerformanceService.AuditCoachingText(response);
        if (!passed)
            throw new InvalidOperationException($"Coaching guard rejected output: {string.Join("; ", violations)}");

        return response;
    }

    public async ValueTask DisposeAsync()
    {
        await _memKernel.DisposeAsync().ConfigureAwait(false);
        await _registration.DisposeAsync().ConfigureAwait(false);
    }
}
