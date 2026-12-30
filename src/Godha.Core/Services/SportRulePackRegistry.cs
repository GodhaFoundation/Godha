// SPDX-License-Identifier: MIT
// Copyright 2026 Godha / Innvt contributors.

using System.Collections.Immutable;
using System.Reflection;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Godha.Core.Domain;

namespace Godha.Core.Services;

/// <summary>
/// Declarative loader for versioned, SHA-256 fingerprinted Sport Rule Packs
/// (<c>sport-rule-pack.schema.v1</c>). Zero federation constants or sport rules are hardcoded in Core.
/// </summary>
public sealed class SportRulePackRegistry
{
    public const string Issf10mPackId = "issf-10m-rifle-pistol-v1";
    public const string MultiSportPackId = "multi-sport-india-global-v1";
    public const string ExpectedSchemaVersion = "sport-rule-pack.schema.v1";

    private readonly Dictionary<string, SportRulePack> _packs = new(StringComparer.OrdinalIgnoreCase);

    public SportRulePackRegistry()
    {
        LoadEmbeddedPacks();
    }

    public IReadOnlyCollection<SportRulePack> AllPacks => _packs.Values;

    public SportRulePack GetIssf10mPack() => GetPack(Issf10mPackId);

    public SportRulePack GetMultiSportPack() => GetPack(MultiSportPackId);

    public SportRulePack GetPack(string packId)
    {
        if (string.IsNullOrWhiteSpace(packId) || !_packs.TryGetValue(packId, out var pack))
            throw new KeyNotFoundException($"Sport rule pack '{packId}' is not registered.");
        return pack;
    }

    public SportRulePack ParseAndValidatePackJson(string rawJson)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(rawJson);
        using var doc = JsonDocument.Parse(rawJson);
        var root = doc.RootElement;

        var schemaVersion = root.GetProperty("schemaVersion").GetString() ?? string.Empty;
        if (!string.Equals(schemaVersion, ExpectedSchemaVersion, StringComparison.Ordinal))
            throw new InvalidDataException($"Unsupported sport rule pack schema '{schemaVersion}'. Expected '{ExpectedSchemaVersion}'.");

        var packId = root.GetProperty("packId").GetString() ?? throw new InvalidDataException("packId is required.");
        var version = root.GetProperty("version").GetString() ?? throw new InvalidDataException("version is required.");
        var displayName = root.GetProperty("displayName").GetString() ?? packId;
        var governingBody = root.GetProperty("governingBody").GetString() ?? string.Empty;
        var disciplineCode = root.GetProperty("disciplineCode").GetString() ?? string.Empty;
        var scoringKind = root.GetProperty("scoringKind").GetString() ?? "FixedPointDecimalTenths";
        var scaleDivisor = root.GetProperty("scaleDivisor").GetInt32();
        var minScore = root.GetProperty("minScoreFixed").GetInt32();
        var maxScore = root.GetProperty("maxScoreFixed").GetInt32();
        if (scaleDivisor <= 0 || maxScore < minScore)
            throw new InvalidDataException($"Invalid scoring bounds in pack '{packId}'.");

        var supportsInnerTen = root.GetProperty("supportsInnerTen").GetBoolean();
        var innerTenThreshold = root.GetProperty("innerTenThresholdFixed").GetInt32();
        var pelletUm = root.GetProperty("pelletDiameterUm").GetInt32();
        var tenRingUm = root.GetProperty("tenRingDiameterUm").GetInt32();
        var qualSeries = root.GetProperty("qualificationSeriesCount").GetInt32();
        var shotsPerSeries = root.GetProperty("shotsPerSeries").GetInt32();
        var qualTotal = root.GetProperty("qualificationTotalShots").GetInt32();
        var qualTime = root.GetProperty("qualificationTimeLimitMinutes").GetInt32();
        var finalsCount = root.GetProperty("finalsQualifiersCount").GetInt32();
        var finalsTotal = root.GetProperty("finalsTotalShots").GetInt32();

        var elimBuilder = ImmutableArray.CreateBuilder<int>();
        foreach (var el in root.GetProperty("finalsEliminationAfterShots").EnumerateArray())
            elimBuilder.Add(el.GetInt32());

        var tieBuilder = ImmutableArray.CreateBuilder<string>();
        foreach (var tb in root.GetProperty("tieBreakerCascade").EnumerateArray())
            tieBuilder.Add(tb.GetString() ?? string.Empty);

        var protestMins = root.GetProperty("protestWindowMinutes").GetInt32();
        var protestRef = root.GetProperty("protestRuleReference").GetString() ?? string.Empty;
        var dualKey = root.GetProperty("dualKeyRatificationRequired").GetBoolean();

        var langBuilder = ImmutableArray.CreateBuilder<SportLanguageDescriptor>();
        if (root.TryGetProperty("languages", out var langsEl))
        {
            foreach (var l in langsEl.EnumerateArray())
            {
                langBuilder.Add(new SportLanguageDescriptor(
                    l.GetProperty("code").GetString() ?? "en-IN",
                    l.GetProperty("name").GetString() ?? "English",
                    l.GetProperty("nativeName").GetString() ?? "English",
                    l.GetProperty("isRtl").GetBoolean()));
            }
        }

        var discBuilder = ImmutableArray.CreateBuilder<MultiSportDisciplineDescriptor>();
        if (root.TryGetProperty("supportedDisciplines", out var discEl))
        {
            foreach (var d in discEl.EnumerateArray())
            {
                discBuilder.Add(new MultiSportDisciplineDescriptor(
                    d.GetProperty("code").GetString() ?? string.Empty,
                    d.GetProperty("name").GetString() ?? string.Empty,
                    d.GetProperty("unit").GetString() ?? string.Empty,
                    d.GetProperty("federation").GetString() ?? string.Empty));
            }
        }

        var sha256 = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(rawJson))).ToLowerInvariant();

        return new SportRulePack(
            SchemaVersion: schemaVersion,
            PackId: packId,
            Version: version,
            DisplayName: displayName,
            GoverningBody: governingBody,
            DisciplineCode: disciplineCode,
            ScoringKind: scoringKind,
            ScaleDivisor: scaleDivisor,
            MinScoreFixed: minScore,
            MaxScoreFixed: maxScore,
            SupportsInnerTen: supportsInnerTen,
            InnerTenThresholdFixed: innerTenThreshold,
            PelletDiameterUm: pelletUm,
            TenRingDiameterUm: tenRingUm,
            QualificationSeriesCount: qualSeries,
            ShotsPerSeries: shotsPerSeries,
            QualificationTotalShots: qualTotal,
            QualificationTimeLimitMinutes: qualTime,
            FinalsQualifiersCount: finalsCount,
            FinalsTotalShots: finalsTotal,
            FinalsEliminationAfterShots: elimBuilder.ToImmutable(),
            TieBreakerCascade: tieBuilder.ToImmutable(),
            ProtestWindowMinutes: protestMins,
            ProtestRuleReference: protestRef,
            DualKeyRatificationRequired: dualKey,
            Languages: langBuilder.ToImmutable(),
            SupportedDisciplines: discBuilder.ToImmutable(),
            PackSha256Hex: sha256);
    }

    private void LoadEmbeddedPacks()
    {
        var assembly = Assembly.GetExecutingAssembly();
        foreach (var resourceName in assembly.GetManifestResourceNames())
        {
            if (!resourceName.StartsWith("Godha.Core.Packs.", StringComparison.Ordinal) ||
                !resourceName.EndsWith(".json", StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            using var stream = assembly.GetManifestResourceStream(resourceName)
                ?? throw new InvalidOperationException($"Missing embedded rule pack resource '{resourceName}'.");
            using var reader = new StreamReader(stream, Encoding.UTF8);
            var json = reader.ReadToEnd();
            using var peek = JsonDocument.Parse(json);
            if (!peek.RootElement.TryGetProperty("schemaVersion", out var sv) ||
                !string.Equals(sv.GetString(), ExpectedSchemaVersion, StringComparison.Ordinal))
            {
                continue;
            }
            var pack = ParseAndValidatePackJson(json);
            _packs[pack.PackId] = pack;
        }
    }
}
