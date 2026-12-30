// SPDX-License-Identifier: Apache-2.0
// Copyright 2026 Godha Foundation contributors.

using System.Collections.Immutable;
using System.IO.Compression;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Godha.Core.Crypto;
using Godha.Core.Domain;
using Innvt.Framework.Contracts.Crypto;

namespace Godha.Core.Services;

/// <summary>
/// Exports ratified official championship &amp; martial-arts records (<c>[T]</c>) into
/// offline-verifiable W3C Verifiable Credential 2.0 proof bundles directly consumable by
/// <b>Folium</b> Global IDs &amp; Genuine Portfolios:
/// <list type="bullet">
///   <item>Shotokan Karate / Martial Arts (<c>GodhaMartialArtsRankCredential</c>): unified dual-key
///         Composite <c>Ed25519 + ML-DSA-87</c> (<c>eddsa-jcs-2022</c> + <c>mldsa87-jcs-2026</c>,
///         domain context <c>godha-folium-vc-v2</c>) backed by <c>Innvt.Framework.Contracts.Crypto</c>
///         and aligned byte-for-byte with <c>Folium.Core.Services.GodhaConnectShotokanVerifier</c>.</item>
///   <item>Escores Shooting / Multi-Sport Championships (<c>GodhaChampionshipRecord</c>): preserved
///         ECDSA NIST P-256 (<c>ecdsa-rdfc-2019-p256-sha256</c>) OpenBadges 3.0 envelope.</item>
/// </list>
/// Strictly blocks unratified/revoked records and guarantees zero <c>[A]</c> private coaching/medical/RPE leakage.
/// </summary>
public sealed class FoliumCredentialBridgeService
{
    public const string W3cVcV2Context = "https://www.w3.org/ns/credentials/v2";
    public const string W3cVcStatusV1Context = "https://www.w3.org/ns/credentials/status/v1";
    public const string GodhaMartialArtsContext = "https://godha.app/ns/martial-arts-credential/v1";
    public const string CanonicalMartialArtsCredentialType = "GodhaMartialArtsRankCredential";
    public const string CryptosuiteEdDsaJcs2022 = "eddsa-jcs-2022";
    public const string PqcCryptosuiteMlDsa87Jcs2026 = "mldsa87-jcs-2026";
    public const string CompositeContextGodhaFoliumV2 = "godha-folium-vc-v2";
    public const string CanonicalTrustRingRatifiedTool = "ratified_tool";
    public const string UnboundAthleteSubjectUriPrefix = "urn:godha:athlete:";

    /// <summary>
    /// Formats a non-key, unbound W3C VC 2.0 subject URI (<c>urn:godha:athlete:{tenantSlug}:{athleteId}</c>)
    /// when an athlete has not yet supplied a real holder-controlled Folium DID (SNV-207).
    /// Never derives or implies an Ed25519 or ML-DSA-87 keypair.
    /// </summary>
    public static string FormatUnboundAthleteSubjectUri(string tenantSlug, string athleteId)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(tenantSlug);
        ArgumentException.ThrowIfNullOrWhiteSpace(athleteId);
        return $"{UnboundAthleteSubjectUriPrefix}{tenantSlug.Trim()}:{athleteId.Trim()}";
    }

    private static readonly byte[] CompositeContextUtf8 = Encoding.UTF8.GetBytes(CompositeContextGodhaFoliumV2);
    private static readonly JsonSerializerOptions IndentedJsonOptions = new() { WriteIndented = true };

    public static readonly ImmutableHashSet<string> AllowedExaminerRoles =
        ImmutableHashSet.Create(
            StringComparer.Ordinal,
            "ChiefInstructor",
            "GradingExaminer",
            "BranchSensei",
            "AssociationTechnicalDirector",
            "RefereeChair");

    public static readonly ImmutableHashSet<string> ForbiddenPublicPiiKeys =
        ImmutableHashSet.Create(
            StringComparer.OrdinalIgnoreCase,
            "aadhaar",
            "aadhaarNumber",
            "pan",
            "panNumber",
            "governmentId",
            "governmentIdNumber",
            "passportNumber",
            "dob",
            "dateOfBirth",
            "homeAddress",
            "residentialAddress",
            "address",
            "streetAddress",
            "phone",
            "phoneNumber",
            "mobile",
            "email",
            "personalEmail",
            "rollNumber",
            "rawTranscriptGrades",
            "exactMarks",
            "salary",
            "compensation",
            "medicalNotes",
            "coachingNotes",
            "assistantNotes",
            "guardianPhone",
            "guardianEmail");

    public sealed record PuliyanmakkalPilotKeySet(
        string IssuerDidWeb,
        GodhaExaminerSigningKey BranchSenseiKey,
        GodhaExaminerSigningKey ChiefInstructorKey,
        GodhaEd25519.Ed25519KeyPair StatusListKey,
        GodhaEd25519.MlDsa87KeyPair StatusListMlDsa87Key,
        GodhaEd25519.Ed25519KeyPair MinorHolderKey,
        GodhaDidWebKeyDocument DidWebDocument)
    {
        public ImmutableArray<GodhaExaminerSigningKey> DualExaminerKeys => [BranchSenseiKey, ChiefInstructorKey];
    }

    /// <summary>
    /// Builds deterministic demo/pilot/interop fixture keys for the Puliyanmakkal Shotokan Karate
    /// cross-app fixture bundle and local pilot seeder ONLY (SNV-207).
    /// NEVER use these deterministic fixture keys for live production credential issuance.
    /// </summary>
    public static PuliyanmakkalPilotKeySet CreatePuliyanmakkalPilotKeySet(
        string issuerDidWeb = "did:web:puliyanmakkalshotokankarate.org")
    {
#pragma warning disable GODHA001 // Demo/pilot/interop fixture helper only — never used for live credential issuance (SNV-207).
        var senseiKp = GodhaEd25519.FromDeterministicLabel("godha-psk-branch-sensei-ed25519-2026");
        var chiefKp = GodhaEd25519.FromDeterministicLabel("godha-psk-chief-instructor-ed25519-2026");
        var statusKp = GodhaEd25519.FromDeterministicLabel("godha-psk-bitstring-status-ed25519-2026");
        var holderKp = GodhaEd25519.FromDeterministicLabel("godha-psk-ath-minor-01-ed25519-2026");

        var senseiMl = GodhaEd25519.FromMlDsa87DeterministicLabel("godha-psk-branch-sensei-mldsa87-2026");
        var chiefMl = GodhaEd25519.FromMlDsa87DeterministicLabel("godha-psk-chief-instructor-mldsa87-2026");
        var statusMl = GodhaEd25519.FromMlDsa87DeterministicLabel("godha-psk-bitstring-status-mldsa87-2026");
#pragma warning restore GODHA001

        var senseiKey = new GodhaExaminerSigningKey(
            Role: "BranchSensei",
            OfficerDisplayName: "Sensei Rajesh Nair",
            KeyFragment: "branch-sensei-1",
            Seed32: senseiKp.Seed32,
            PublicKey32: senseiKp.PublicKey32,
            DidKey: senseiKp.DidKey,
            MlDsa87Seed32: senseiMl.Seed32,
            MlDsa87PublicKey2592: senseiMl.PublicKey2592);

        var chiefKey = new GodhaExaminerSigningKey(
            Role: "ChiefInstructor",
            OfficerDisplayName: "Shihan Puliyanmakkal",
            KeyFragment: "chief-instructor-1",
            Seed32: chiefKp.Seed32,
            PublicKey32: chiefKp.PublicKey32,
            DidKey: chiefKp.DidKey,
            MlDsa87Seed32: chiefMl.Seed32,
            MlDsa87PublicKey2592: chiefMl.PublicKey2592);

        var didDoc = new GodhaDidWebKeyDocument(
            DidWeb: issuerDidWeb,
            VerificationMethodPublicKeys: ImmutableDictionary<string, byte[]>.Empty
                .Add($"{issuerDidWeb}#{senseiKey.KeyFragment}", senseiKey.PublicKey32)
                .Add($"{issuerDidWeb}#{chiefKey.KeyFragment}", chiefKey.PublicKey32),
            StatusListPublicKey: statusKp.PublicKey32,
            VerificationMethodMlDsa87PublicKeys: ImmutableDictionary<string, byte[]>.Empty
                .Add($"{issuerDidWeb}#{senseiKey.KeyFragment}", senseiMl.PublicKey2592)
                .Add($"{issuerDidWeb}#{chiefKey.KeyFragment}", chiefMl.PublicKey2592),
            StatusListMlDsa87PublicKey: statusMl.PublicKey2592);

        return new PuliyanmakkalPilotKeySet(
            IssuerDidWeb: issuerDidWeb,
            BranchSenseiKey: senseiKey,
            ChiefInstructorKey: chiefKey,
            StatusListKey: statusKp,
            StatusListMlDsa87Key: statusMl,
            MinorHolderKey: holderKp,
            DidWebDocument: didDoc);
    }

    public static FoliumCredentialExportResult ExportVerifiedAchievement(
        MatchRatificationManifest manifest,
        QualificationStanding athleteStanding,
        int? finalsTotalTenths,
        string medalLabel,
        string? athleteFoliumDid = null,
        ECDsa? issuerSigningKey = null)
    {
        ArgumentNullException.ThrowIfNull(manifest);
        ArgumentNullException.ThrowIfNull(athleteStanding);

        if (manifest.LifecycleState != MatchLifecycleState.RatifiedOfficial)
        {
            return new FoliumCredentialExportResult(
                Succeeded: false,
                CredentialJson: null,
                CredentialId: null,
                PayloadSha256Hex: null,
                SignatureBase64: null,
                VerificationPublicKeySpkiBase64: null,
                RefusalCode: "unratified_match_denied",
                RefusalReason: "Only dual-signed RATIFIED_OFFICIAL [T] matches may be minted as Folium verifiable credentials.");
        }

        if (manifest.OfficerSignatures.Length < 2)
        {
            return new FoliumCredentialExportResult(
                Succeeded: false,
                CredentialJson: null,
                CredentialId: null,
                PayloadSha256Hex: null,
                SignatureBase64: null,
                VerificationPublicKeySpkiBase64: null,
                RefusalCode: "dual_key_signatures_missing",
                RefusalReason: "Dual-key officer ratification signatures (CRO + RTS Jury Chair) are required before export.");
        }

        var ownsKey = issuerSigningKey is null;
        var key = issuerSigningKey ?? ECDsa.Create(ECCurve.NamedCurves.nistP256);

        try
        {
            var credentialId = $"urn:godha:vc:{manifest.MatchId}:{athleteStanding.AthleteId}";
            var unsignedPayload = new
            {
                context = new[]
                {
                    W3cVcV2Context,
                    "https://purl.imsglobal.org/spec/ob/v3p0/context-3.0.3.json",
                    "https://godha.app/ns/sports-credential/v1"
                },
                id = credentialId,
                type = new[] { "VerifiableCredential", "OpenBadgeCredential", "GodhaChampionshipRecord" },
                issuer = new
                {
                    id = $"did:godha:venue:{manifest.MatchId}",
                    name = manifest.Venue
                },
                validFrom = manifest.RatifiedAtUtc.ToUniversalTime().ToString("O"),
                credentialSubject = new
                {
                    id = string.IsNullOrWhiteSpace(athleteFoliumDid)
                        ? FormatUnboundAthleteSubjectUri("escores", athleteStanding.AthleteId)
                        : athleteFoliumDid.Trim(),
                    athleteName = athleteStanding.AthleteName,
                    centreName = athleteStanding.CentreName,
                    championshipName = manifest.ChampionshipName,
                    category = manifest.Category,
                    disciplinePackId = manifest.RulePackId,
                    disciplinePackSha256 = manifest.RulePackSha256Hex,
                    qualificationFixedTenths = athleteStanding.TotalTenths,
                    qualificationDisplay = athleteStanding.TotalDisplay,
                    innerTens = athleteStanding.InnerTens,
                    finalsFixedTenths = finalsTotalTenths,
                    finalsDisplay = finalsTotalTenths is { } ft ? new FixedPointTenths(ft).ToDecimalString() : null,
                    officialRank = athleteStanding.Rank,
                    medal = medalLabel,
                    scoreLedgerRootSha256 = manifest.ScoreLedgerRootSha256Hex,
                    memKernelTrustRing = "tool",
                    containsProvisionalOrAssistantNotes = false
                },
                ratificationWitnesses = manifest.OfficerSignatures.Select(s => new
                {
                    role = s.Role,
                    officerId = s.OfficerId,
                    officerName = s.OfficerName,
                    publicKeyId = s.PublicKeyId,
                    signatureHex = s.SignatureHex,
                    signedAtUtc = s.SignedAtUtc.ToUniversalTime().ToString("O")
                }).ToArray()
            };

            var canonicalPayloadJson = JsonSerializer.Serialize(unsignedPayload);
            var payloadBytes = Encoding.UTF8.GetBytes(canonicalPayloadJson);
            var payloadSha256 = Convert.ToHexString(SHA256.HashData(payloadBytes)).ToLowerInvariant();
            var sigBytes = key.SignData(payloadBytes, HashAlgorithmName.SHA256);
            var sigBase64 = Convert.ToBase64String(sigBytes);
            var pubSpkiBase64 = Convert.ToBase64String(key.ExportSubjectPublicKeyInfo());

            var envelope = new
            {
                credentialPayload = unsignedPayload,
                proof = new
                {
                    type = "DataIntegrityProof",
                    cryptosuite = "ecdsa-rdfc-2019-p256-sha256",
                    proofPurpose = "assertionMethod",
                    payloadSha256,
                    publicKeySpkiBase64 = pubSpkiBase64,
                    proofValueBase64 = sigBase64
                }
            };

            var fullJson = JsonSerializer.Serialize(envelope, IndentedJsonOptions);
            return new FoliumCredentialExportResult(
                Succeeded: true,
                CredentialJson: fullJson,
                CredentialId: credentialId,
                PayloadSha256Hex: payloadSha256,
                SignatureBase64: sigBase64,
                VerificationPublicKeySpkiBase64: pubSpkiBase64);
        }
        finally
        {
            if (ownsKey)
                key.Dispose();
        }
    }

    public static string FormatPublicDisplayName(string fullName, PublicDisplayNameMode mode)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(fullName);
        var tokens = fullName.Trim().Split(' ', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        if (tokens.Length == 0)
            return "A.";

        return mode switch
        {
            PublicDisplayNameMode.InitialsOnly => string.Join(' ', tokens.Select(t => $"{char.ToUpperInvariant(t[0])}.")),
            PublicDisplayNameMode.FirstNameOnly => tokens.Length == 1
                ? tokens[0]
                : $"{tokens[0]} {char.ToUpperInvariant(tokens[^1][0])}.",
            PublicDisplayNameMode.FullNameWithGuardianConsent or PublicDisplayNameMode.FullNameAdult => string.Join(' ', tokens),
            _ => string.Join(' ', tokens.Select(t => $"{char.ToUpperInvariant(t[0])}.")),
        };
    }

    public static bool IsInitialsOnlyFormatted(string? displayName)
    {
        if (string.IsNullOrWhiteSpace(displayName))
            return false;

        var parts = displayName.Trim().Split(' ', StringSplitOptions.RemoveEmptyEntries);
        if (parts.Length == 0)
            return false;

        foreach (var part in parts)
        {
            if (part.Length != 2 || !char.IsAsciiLetterUpper(part[0]) || part[1] != '.')
                return false;
        }
        return true;
    }

    public static bool IsValidDidWeb(string? didWeb)
    {
        if (string.IsNullOrWhiteSpace(didWeb) || !didWeb.StartsWith("did:web:", StringComparison.Ordinal))
            return false;

        var remainder = didWeb["did:web:".Length..];
        if (remainder.Length < 3 || !remainder.Contains('.', StringComparison.Ordinal))
            return false;

        foreach (var ch in remainder)
        {
            if (!(char.IsAsciiLetterOrDigit(ch) || ch is '.' or '-' or ':' or '%'))
                return false;
        }
        return true;
    }

    public static bool IsValidShotokanDisciplinePackId(string? packId)
    {
        if (string.IsNullOrWhiteSpace(packId) ||
            !packId.StartsWith("shotokan-karate-kyu-dan-v", StringComparison.Ordinal))
        {
            return false;
        }

        var suffix = packId["shotokan-karate-kyu-dan-v".Length..];
        if (suffix.Length == 0 || !char.IsAsciiDigit(suffix[0]))
            return false;

        foreach (var ch in suffix)
        {
            if (!(char.IsAsciiLetterLower(ch) || char.IsAsciiDigit(ch) || ch is '.' or '-'))
                return false;
        }
        return true;
    }

    public static bool IsLowerHex64(string? value)
    {
        if (string.IsNullOrEmpty(value) || value.Length != 64)
            return false;

        foreach (var ch in value)
        {
            if (!((ch >= '0' && ch <= '9') || (ch >= 'a' && ch <= 'f')))
                return false;
        }
        return true;
    }

    /// <summary>
    /// Builds the exact canonical JCS signing UTF-8 bytes (<c>v: "godha-connect-v1-shotokan-vc-2.0-jcs"</c>)
    /// aligned byte-for-byte with <c>Folium.Core.Services.GodhaConnectShotokanVerifier.BuildCanonicalSigningBytes</c>.
    /// </summary>
    public static byte[] BuildShotokanCanonicalSigningBytes(GodhaShotokanBeltCredential c)
    {
        ArgumentNullException.ThrowIfNull(c);
        var orderedMeta = c.AdditionalPublicMetadata
            .OrderBy(kv => kv.Key, StringComparer.Ordinal)
            .Select(kv => $"{kv.Key}={kv.Value}")
            .ToArray();

        var payload = new
        {
            v = "godha-connect-v1-shotokan-vc-2.0-jcs",
            id = c.CredentialId,
            certificateCode = c.CertificateCode,
            tenantSlug = c.TenantSlug,
            issuerDidWeb = c.IssuerDidWeb,
            holderDid = c.HolderDid,
            holderDisplayName = c.HolderDisplayName,
            displayNameMode = c.DisplayNameMode.ToString(),
            isMinor = c.IsMinor,
            hasRevocableGuardianConsent = c.HasRevocableGuardianConsent,
            rankOrAwardTitle = c.RankOrAwardTitle,
            branchName = c.BranchName ?? string.Empty,
            disciplinePackId = c.DisciplinePackId,
            syllabusPackSha256 = c.SyllabusPackSha256,
            ledgerRootSha256 = c.LedgerRootSha256,
            memKernelTrustRing = c.MemKernelTrustRingLabel,
            ratifiedAtUtc = c.RatifiedAtUtc.ToUniversalTime().ToString("O"),
            validUntilUtc = c.ValidUntilUtc?.ToUniversalTime().ToString("O") ?? string.Empty,
            bitstringStatusListId = c.BitstringStatusListId ?? string.Empty,
            bitstringStatusListIndex = c.BitstringStatusListIndex ?? -1,
            metadata = orderedMeta,
        };
        return JsonSerializer.SerializeToUtf8Bytes(payload);
    }

    /// <summary>
    /// Exports a dual-key ratified martial-arts Kyu/Dan belt promotion (<c>[T]</c>) into an
    /// offline-verifiable dual-key Composite <c>Ed25519 + ML-DSA-87</c>
    /// (<c>eddsa-jcs-2022</c> + <c>mldsa87-jcs-2026</c>, context <c>godha-folium-vc-v2</c>)
    /// W3C Verifiable Credential 2.0 (<c>GodhaMartialArtsRankCredential</c>) aligned byte-for-byte with
    /// <c>Folium.Core.Services.GodhaConnectShotokanVerifier</c>, anchored to partner <c>did:web</c>
    /// and W3C Bitstring Status List v1.0, enforcing India DPDP Act 2023 minor <c>&lt;18</c>
    /// <c>InitialsOnly</c> redaction and zero <c>[A]</c> coaching leakage.
    /// </summary>
    public static FoliumCredentialExportResult ExportVerifiedMartialArtsRankCredential(
        RatifiedBeltCredentialRecord record,
        string? athleteFoliumDid = null,
        IReadOnlyList<GodhaExaminerSigningKey>? examinerSigningKeys = null,
        string? issuerName = null,
        bool hasRevocableGuardianConsent = false)
    {
        ArgumentNullException.ThrowIfNull(record);

        if (record.RevokedAtUtc is not null)
        {
            return new FoliumCredentialExportResult(
                Succeeded: false,
                CredentialJson: null,
                CredentialId: null,
                PayloadSha256Hex: null,
                SignatureBase64: null,
                VerificationPublicKeySpkiBase64: null,
                RefusalCode: "credential_revoked",
                RefusalReason: "Revoked belt credentials cannot be exported as active Folium verifiable credentials.");
        }

        // SNV-207: Never synthesize deterministic examiner signing keys during live issuance;
        // callers MUST supply explicit real dual-key Composite Ed25519 + ML-DSA-87 examiner keys.
        var signingKeys = ValidateExplicitExaminerSigningKeys(examinerSigningKeys);
        var distinctRoles = signingKeys.Select(s => s.Role).Distinct(StringComparer.Ordinal).Count();
        var distinctEdPubKeys = signingKeys.Select(s => Convert.ToHexString(s.PublicKey32)).Distinct(StringComparer.Ordinal).Count();
        var distinctMlPubKeys = signingKeys.Select(s => Convert.ToHexString(s.MlDsa87PublicKey2592!)).Distinct(StringComparer.Ordinal).Count();

        if (signingKeys.Count < 2 || distinctRoles < 2 || distinctEdPubKeys < 2 || distinctMlPubKeys < 2)
        {
            return new FoliumCredentialExportResult(
                Succeeded: false,
                CredentialJson: null,
                CredentialId: null,
                PayloadSha256Hex: null,
                SignatureBase64: null,
                VerificationPublicKeySpkiBase64: null,
                RefusalCode: "dual_key_examiners_missing",
                RefusalReason: "Explicit dual-key examiner signing keys with >= 2 distinct roles, distinct Ed25519 keys, and distinct ML-DSA-87 keys are required before Folium export.");
        }

        foreach (var signer in signingKeys)
        {
            if (!AllowedExaminerRoles.Contains(signer.Role))
            {
                return new FoliumCredentialExportResult(
                    Succeeded: false,
                    CredentialJson: null,
                    CredentialId: null,
                    PayloadSha256Hex: null,
                    SignatureBase64: null,
                    VerificationPublicKeySpkiBase64: null,
                    RefusalCode: "unsupported_examiner_role",
                    RefusalReason: $"Examiner role '{signer.Role}' is not permitted for dual-key martial arts ratification.");
            }
        }

        // Strict India DPDP Act 2023 minor (<18) display mode fail-closed enforcement
        var effectiveMode = record.DisplayNameMode;
        if (record.IsMinor)
        {
            if (!hasRevocableGuardianConsent || effectiveMode == PublicDisplayNameMode.FullNameAdult)
                effectiveMode = PublicDisplayNameMode.InitialsOnly;
        }

        var credentialId = $"urn:godha:vc:belt:{record.TenantSlug}:{record.CertificateCode}";
        var publicDisplayName = FormatPublicDisplayName(record.AthleteFullName, effectiveMode);
        var ratifiedUtc = record.RatifiedAtUtc.ToUniversalTime();
        // SNV-207: Require a real holder-supplied athleteFoliumDid, or emit a non-key unbound
        // subject URI (urn:godha:athlete:{tenantSlug}:{athleteId}) — NEVER synthesize a deterministic did:key.
        var holderDid = string.IsNullOrWhiteSpace(athleteFoliumDid)
            ? FormatUnboundAthleteSubjectUri(record.TenantSlug, record.AthleteId)
            : athleteFoliumDid.Trim();

        var metadata = ImmutableDictionary<string, string>.Empty
            .Add("rankCode", record.RankCode)
            .Add("tenantId", record.TenantId);

        var draft = new GodhaShotokanBeltCredential(
            CredentialId: credentialId,
            CertificateCode: record.CertificateCode,
            TenantSlug: record.TenantSlug,
            Context: [W3cVcV2Context, W3cVcStatusV1Context, GodhaMartialArtsContext],
            Types: ["VerifiableCredential", CanonicalMartialArtsCredentialType],
            IssuerDidWeb: record.IssuerDidWeb,
            IssuerName: string.IsNullOrWhiteSpace(issuerName) ? record.BranchName : issuerName,
            HolderDid: holderDid,
            HolderDisplayName: publicDisplayName,
            DisplayNameMode: effectiveMode,
            IsMinor: record.IsMinor,
            HasRevocableGuardianConsent: record.IsMinor && hasRevocableGuardianConsent,
            RankOrAwardTitle: record.RankDisplayTitle,
            BranchName: record.BranchName,
            DisciplinePackId: record.DisciplinePackId,
            SyllabusPackSha256: record.SyllabusPackSha256,
            LedgerRootSha256: record.LedgerRootSha256,
            MemKernelTrustRingLabel: CanonicalTrustRingRatifiedTool,
            RatifiedAtUtc: ratifiedUtc,
            ValidUntilUtc: null,
            BitstringStatusListId: record.BitstringStatusListUrl,
            BitstringStatusListIndex: record.BitstringStatusListIndex,
            Cryptosuite: CryptosuiteEdDsaJcs2022,
            AdditionalPublicMetadata: metadata,
            ExaminerProofs: [],
            PqcCryptosuite: PqcCryptosuiteMlDsa87Jcs2026,
            CompositeContext: CompositeContextGodhaFoliumV2);

        var canonicalBytes = BuildShotokanCanonicalSigningBytes(draft);
        var payloadSha256 = GodhaEd25519.ComputeSha256Hex(canonicalBytes);
        var proofs = ImmutableArray.CreateBuilder<GodhaExaminerProof>(signingKeys.Count);
        foreach (var signer in signingKeys)
        {
            var classicalEdSig64 = GodhaEd25519.Sign(canonicalBytes, signer.Seed32);
            var compositeSig4691 = GodhaEd25519.SignCompositeEd25519MlDsa87(
                canonicalBytes,
                signer.Seed32,
                signer.MlDsa87Seed32!,
                CompositeContextUtf8);
            var mlDsa87Half4627 = compositeSig4691[InnvtPqcConstants.Ed25519SignatureBytes..];

            proofs.Add(new GodhaExaminerProof(
                Role: signer.Role,
                OfficerDisplayName: signer.OfficerDisplayName,
                VerificationMethod: $"{record.IssuerDidWeb}#{signer.KeyFragment}",
                PublicKeyDidKey: signer.DidKey,
                SignatureBase64: Convert.ToBase64String(classicalEdSig64),
                PqcCryptosuite: PqcCryptosuiteMlDsa87Jcs2026,
                CompositeContext: CompositeContextGodhaFoliumV2,
                MlDsa87PublicKeyBase64: Convert.ToBase64String(signer.MlDsa87PublicKey2592!),
                CompositeSignatureBase64: Convert.ToBase64String(compositeSig4691),
                MlDsa87SignatureBase64: Convert.ToBase64String(mlDsa87Half4627)));
        }

        var signedCredential = draft with { ExaminerProofs = proofs.ToImmutable() };
        var fullJson = JsonSerializer.Serialize(signedCredential, IndentedJsonOptions);

        return new FoliumCredentialExportResult(
            Succeeded: true,
            CredentialJson: fullJson,
            CredentialId: credentialId,
            PayloadSha256Hex: payloadSha256,
            SignatureBase64: signedCredential.ExaminerProofs[0].SignatureBase64,
            VerificationPublicKeySpkiBase64: signedCredential.ExaminerProofs[0].PublicKeyDidKey);
    }

    /// <summary>
    /// Creates a signed W3C Bitstring Status List v1.0 aligned byte-for-byte with
    /// <c>Folium.Core.Services.GodhaConnectShotokanVerifier.CreateSignedDidWebBitstringStatusList</c>.
    /// </summary>
    public static GodhaBitstringStatusListV1 CreateSignedDidWebBitstringStatusList(
        string statusListId,
        string issuerDidWeb,
        GodhaEd25519.Ed25519KeyPair issuerStatusKeys,
        int bitLength = 16384,
        IEnumerable<int>? revokedIndices = null,
        DateTimeOffset? capturedAtUtc = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(statusListId);
        if (!IsValidDidWeb(issuerDidWeb))
            throw new ArgumentException("Issuer must be a valid did:web identifier.", nameof(issuerDidWeb));

        var byteLen = (bitLength + 7) / 8;
        var rawBits = new byte[byteLen];
        if (revokedIndices is not null)
        {
            foreach (var idx in revokedIndices)
            {
                if (idx >= 0 && idx < bitLength)
                    rawBits[idx / 8] |= (byte)(1 << (7 - (idx % 8)));
            }
        }

        using var ms = new MemoryStream();
        using (var gz = new GZipStream(ms, CompressionLevel.Optimal, leaveOpen: true))
            gz.Write(rawBits, 0, rawBits.Length);

        var compressedB64 = Convert.ToBase64String(ms.ToArray());
        var captured = (capturedAtUtc ?? DateTimeOffset.UtcNow).ToUniversalTime();
        var signBytes = Encoding.UTF8.GetBytes($"bitstring-v1|{statusListId}|{issuerDidWeb}|revocation|{captured:O}|{compressedB64}");
        var sigB64 = Convert.ToBase64String(GodhaEd25519.Sign(signBytes, issuerStatusKeys.Seed32));

        return new GodhaBitstringStatusListV1(
            StatusListId: statusListId,
            IssuerDid: issuerDidWeb,
            StatusPurpose: "revocation",
            CapturedAtUtc: captured,
            BitLength: bitLength,
            CompressedBitstringBase64: compressedB64,
            IssuerSignatureBase64: sigB64);
    }

    /// <summary>
    /// Sets revocation bit <paramref name="indexToRevoke"/> and re-signs the W3C Bitstring Status List v1.0.
    /// </summary>
    public static GodhaBitstringStatusListV1 RevokeIndexInDidWebStatusList(
        GodhaBitstringStatusListV1 existing,
        GodhaEd25519.Ed25519KeyPair issuerStatusKeys,
        int indexToRevoke,
        DateTimeOffset? capturedAtUtc = null)
    {
        ArgumentNullException.ThrowIfNull(existing);
        var raw = DecompressBitstring(existing.CompressedBitstringBase64);
        if (indexToRevoke < 0 || indexToRevoke >= raw.Length * 8)
            throw new ArgumentOutOfRangeException(nameof(indexToRevoke));

        raw[indexToRevoke / 8] |= (byte)(1 << (7 - (indexToRevoke % 8)));
        using var ms = new MemoryStream();
        using (var gz = new GZipStream(ms, CompressionLevel.Optimal, leaveOpen: true))
            gz.Write(raw, 0, raw.Length);

        var compressedB64 = Convert.ToBase64String(ms.ToArray());
        var captured = (capturedAtUtc ?? DateTimeOffset.UtcNow).ToUniversalTime();
        var signBytes = Encoding.UTF8.GetBytes($"bitstring-v1|{existing.StatusListId}|{existing.IssuerDid}|revocation|{captured:O}|{compressedB64}");
        var sigB64 = Convert.ToBase64String(GodhaEd25519.Sign(signBytes, issuerStatusKeys.Seed32));

        return existing with
        {
            CapturedAtUtc = captured,
            CompressedBitstringBase64 = compressedB64,
            IssuerSignatureBase64 = sigB64,
        };
    }

    /// <summary>
    /// Verifies a dual-key Composite <c>Ed25519 + ML-DSA-87</c> (<c>eddsa-jcs-2022</c> +
    /// <c>mldsa87-jcs-2026</c>, context <c>godha-folium-vc-v2</c>) Shotokan Belt W3C VC 2.0 credential
    /// 100% offline, failing closed if EITHER the classical Ed25519 OR post-quantum ML-DSA-87 proof fails.
    /// </summary>
    public static bool VerifyDualKeyShotokanBeltOffline(
        GodhaShotokanBeltCredential credential,
        GodhaDidWebKeyDocument? pinnedDidWebDocument = null,
        GodhaBitstringStatusListV1? cachedStatusList = null,
        DateTimeOffset? evaluationUtc = null)
    {
        ArgumentNullException.ThrowIfNull(credential);

        var now = evaluationUtc ?? DateTimeOffset.UtcNow;

        // 1. W3C VC 2.0 + shotokan-karate-kyu-dan-v1 schema + [T] trust ring + composite CNSA 2.0 suites
        if (!credential.Context.Contains(W3cVcV2Context, StringComparer.Ordinal))
            return false;
        if (!credential.Types.Contains("VerifiableCredential", StringComparer.Ordinal) ||
            !credential.Types.Contains(CanonicalMartialArtsCredentialType, StringComparer.Ordinal))
            return false;
        if (!IsValidShotokanDisciplinePackId(credential.DisciplinePackId))
            return false;
        if (!IsLowerHex64(credential.SyllabusPackSha256) || !IsLowerHex64(credential.LedgerRootSha256))
            return false;
        if (!string.Equals(credential.MemKernelTrustRingLabel, CanonicalTrustRingRatifiedTool, StringComparison.Ordinal) &&
            !string.Equals(credential.MemKernelTrustRingLabel, "tool", StringComparison.Ordinal))
            return false;
        if (!string.Equals(credential.Cryptosuite, CryptosuiteEdDsaJcs2022, StringComparison.Ordinal))
            return false;
        if (!string.Equals(credential.PqcCryptosuite, PqcCryptosuiteMlDsa87Jcs2026, StringComparison.Ordinal))
            return false;
        if (!string.Equals(credential.CompositeContext, CompositeContextGodhaFoliumV2, StringComparison.Ordinal))
            return false;

        if (string.IsNullOrWhiteSpace(credential.HolderDid))
            return false;

        // 2. did:web Issuer Anchor
        if (!IsValidDidWeb(credential.IssuerDidWeb))
            return false;
        if (pinnedDidWebDocument is not null &&
            !string.Equals(credential.IssuerDidWeb, pinnedDidWebDocument.DidWeb, StringComparison.Ordinal))
            return false;

        // 3. Dual-Key Distinct Examiner Classical Ed25519 + Post-Quantum Composite Ed25519+ML-DSA-87 Co-Signatures
        if (credential.ExaminerProofs.IsDefaultOrEmpty || credential.ExaminerProofs.Length < 2)
            return false;

        var canonicalBytes = BuildShotokanCanonicalSigningBytes(credential);
        var verifiedRoles = new HashSet<string>(StringComparer.Ordinal);
        var verifiedEdPubKeys = new HashSet<string>(StringComparer.Ordinal);
        var verifiedMlPubKeys = new HashSet<string>(StringComparer.Ordinal);

        foreach (var proof in credential.ExaminerProofs)
        {
            if (!AllowedExaminerRoles.Contains(proof.Role))
                return false;
            if (!proof.VerificationMethod.StartsWith($"{credential.IssuerDidWeb}#", StringComparison.Ordinal))
                return false;
            if (!string.Equals(proof.PqcCryptosuite, PqcCryptosuiteMlDsa87Jcs2026, StringComparison.Ordinal) ||
                !string.Equals(proof.CompositeContext, CompositeContextGodhaFoliumV2, StringComparison.Ordinal))
            {
                return false;
            }

            // Resolve and pin classical Ed25519 32-byte public key
            byte[] edPubKey;
            if (pinnedDidWebDocument is not null)
            {
                if (!pinnedDidWebDocument.VerificationMethodPublicKeys.TryGetValue(proof.VerificationMethod, out var pinnedEdKey))
                    return false;
                if (!string.IsNullOrWhiteSpace(proof.PublicKeyDidKey))
                {
                    if (!GodhaEd25519.TryDecodeDidKey(proof.PublicKeyDidKey, out var declaredKey) ||
                        !declaredKey.AsSpan().SequenceEqual(pinnedEdKey))
                    {
                        return false;
                    }
                }
                edPubKey = pinnedEdKey;
            }
            else
            {
                if (!GodhaEd25519.TryDecodeDidKey(proof.PublicKeyDidKey, out var decodedKey))
                    return false;
                edPubKey = decodedKey;
            }

            // Resolve and pin FIPS 204 ML-DSA-87 2592-byte public key
            byte[] mlPubKey;
            if (pinnedDidWebDocument is not null)
            {
                if (pinnedDidWebDocument.VerificationMethodMlDsa87PublicKeys is null ||
                    !pinnedDidWebDocument.VerificationMethodMlDsa87PublicKeys.TryGetValue(proof.VerificationMethod, out var pinnedMlKey) ||
                    pinnedMlKey.Length != InnvtPqcConstants.MlDsa87PublicKeyBytes)
                {
                    return false;
                }

                if (!string.IsNullOrWhiteSpace(proof.MlDsa87PublicKeyBase64))
                {
                    if (!TryDecodeExactBase64(proof.MlDsa87PublicKeyBase64, InnvtPqcConstants.MlDsa87PublicKeyBytes, out var declaredMlKey) ||
                        !declaredMlKey.AsSpan().SequenceEqual(pinnedMlKey))
                    {
                        return false;
                    }
                }
                mlPubKey = pinnedMlKey;
            }
            else
            {
                if (!TryDecodeExactBase64(proof.MlDsa87PublicKeyBase64, InnvtPqcConstants.MlDsa87PublicKeyBytes, out var decodedMlKey))
                    return false;
                mlPubKey = decodedMlKey;
            }

            if (!TryDecodeExactBase64(proof.SignatureBase64, InnvtPqcConstants.Ed25519SignatureBytes, out var classicalEdSig64))
                return false;
            if (!TryDecodeExactBase64(proof.CompositeSignatureBase64, InnvtPqcConstants.CompositeEd25519MlDsa87SignatureBytes, out var compositeSig4691))
                return false;
            if (!TryDecodeExactBase64(proof.MlDsa87SignatureBase64, InnvtPqcConstants.MlDsa87SignatureBytes, out var mlDsa87Sig4627))
                return false;

            // Fail-closed consistency check: standalone ML-DSA-87 half must match composite signature tail byte-for-byte
            if (!compositeSig4691.AsSpan(InnvtPqcConstants.Ed25519SignatureBytes).SequenceEqual(mlDsa87Sig4627))
                return false;

            // Unconditionally evaluate BOTH classical Ed25519 AND Composite Ed25519+ML-DSA-87 (zero short-circuiting)
            var classicalOk = GodhaEd25519.Verify(canonicalBytes, classicalEdSig64, edPubKey);
            var compositeOk = GodhaEd25519.VerifyCompositeEd25519MlDsa87(
                canonicalBytes,
                edPubKey,
                mlPubKey,
                compositeSig4691,
                CompositeContextUtf8);

            if (!(classicalOk & compositeOk))
                return false;

            if (!verifiedRoles.Add(proof.Role))
                return false;
            if (!verifiedEdPubKeys.Add(Convert.ToHexString(edPubKey).ToLowerInvariant()))
                return false;
            if (!verifiedMlPubKeys.Add(Convert.ToHexString(mlPubKey).ToLowerInvariant()))
                return false;
        }

        if (verifiedRoles.Count < 2 || verifiedEdPubKeys.Count < 2 || verifiedMlPubKeys.Count < 2)
            return false;

        // 4. W3C Bitstring Status List v1.0 Revocation Check
        if (cachedStatusList is not null &&
            credential.BitstringStatusListIndex is { } bitIdx &&
            string.Equals(cachedStatusList.StatusListId, credential.BitstringStatusListId, StringComparison.Ordinal))
        {
            if (pinnedDidWebDocument is null || !VerifyBitstringStatusListOffline(cachedStatusList, pinnedDidWebDocument))
                return false;
            if (IsBitSetInCompressedBitstring(cachedStatusList.CompressedBitstringBase64, bitIdx))
                return false;
        }

        // 5. India DPDP Act 2023 Minor (<18) InitialsOnly Check
        if (credential.IsMinor)
        {
            if (!credential.HasRevocableGuardianConsent)
            {
                if (credential.DisplayNameMode != PublicDisplayNameMode.InitialsOnly ||
                    !IsInitialsOnlyFormatted(credential.HolderDisplayName))
                {
                    return false;
                }
            }
            else
            {
                if (credential.DisplayNameMode == PublicDisplayNameMode.FullNameAdult)
                    return false;
                if (credential.DisplayNameMode == PublicDisplayNameMode.InitialsOnly &&
                    !IsInitialsOnlyFormatted(credential.HolderDisplayName))
                {
                    return false;
                }
            }
        }
        else if (credential.DisplayNameMode == PublicDisplayNameMode.InitialsOnly &&
                 !IsInitialsOnlyFormatted(credential.HolderDisplayName))
        {
            return false;
        }

        // 6. Zero Forbidden Public PII / [A] Coaching Notes Check
        foreach (var key in credential.AdditionalPublicMetadata.Keys)
        {
            if (ForbiddenPublicPiiKeys.Contains(key))
                return false;
        }

        // 7. Expiration Check
        if (credential.ValidUntilUtc is { } exp && now > exp)
            return false;

        return true;
    }

    public static bool VerifyExportedCredentialOffline(string credentialJson)
    {
        if (string.IsNullOrWhiteSpace(credentialJson))
            return false;

        try
        {
            using var doc = JsonDocument.Parse(credentialJson);
            var root = doc.RootElement;

            // Unified dual-key Composite Ed25519 + ML-DSA-87 Shotokan Belt VC 2.0
            if (root.TryGetProperty("Cryptosuite", out var suiteEl) &&
                string.Equals(suiteEl.GetString(), CryptosuiteEdDsaJcs2022, StringComparison.Ordinal))
            {
                var beltCred = JsonSerializer.Deserialize<GodhaShotokanBeltCredential>(credentialJson);
                return beltCred is not null && VerifyDualKeyShotokanBeltOffline(beltCred);
            }

            // Preserved ECDSA NIST P-256 (ecdsa-rdfc-2019-p256-sha256) GodhaChampionshipRecord envelope
            var payloadEl = root.GetProperty("credentialPayload");
            var proofEl = root.GetProperty("proof");

            // Confirm strict [T] trust ring and zero [A] leakage
            var subject = payloadEl.GetProperty("credentialSubject");
            if (!string.Equals(subject.GetProperty("memKernelTrustRing").GetString(), "tool", StringComparison.Ordinal))
                return false;
            if (subject.GetProperty("containsProvisionalOrAssistantNotes").GetBoolean())
                return false;

            var canonicalPayloadJson = JsonSerializer.Serialize(payloadEl);
            var payloadBytes = Encoding.UTF8.GetBytes(canonicalPayloadJson);
            var actualSha = Convert.ToHexString(SHA256.HashData(payloadBytes)).ToLowerInvariant();
            var declaredSha = proofEl.GetProperty("payloadSha256").GetString();
            if (!string.Equals(actualSha, declaredSha, StringComparison.Ordinal))
                return false;

            var pubBytes = Convert.FromBase64String(proofEl.GetProperty("publicKeySpkiBase64").GetString() ?? string.Empty);
            var sigBytes = Convert.FromBase64String(proofEl.GetProperty("proofValueBase64").GetString() ?? string.Empty);

            using var verifier = ECDsa.Create();
            verifier.ImportSubjectPublicKeyInfo(pubBytes, out _);
            return verifier.VerifyData(payloadBytes, sigBytes, HashAlgorithmName.SHA256);
        }
        catch
        {
            return false;
        }
    }

    /// <summary>
    /// Deterministically generates and writes the signed <c>PSK-DAN1-2026-0042</c> cross-app
    /// <c>Godha &lt;-&gt; Folium</c> dual-key Composite <c>Ed25519 + ML-DSA-87</c> verification fixture bundle
    /// (<c>vc-valid.json</c>, <c>vc-tampered.json</c>, <c>vc-tampered-pqc.json</c>, <c>did-web.json</c>,
    /// <c>status-list-active.json</c>, <c>status-list-revoked.json</c>, and <c>SHA256SUMS.txt</c>)
    /// to <paramref name="outputDirectory"/>, and self-verifies all round-tripped JSON artifacts from disk.
    /// </summary>
    public static GodhaFoliumInteropFixtureBundle ExportPuliyanmakkalFoliumInteropFixtureBundle(string outputDirectory)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(outputDirectory);
        var fullOutDir = Path.GetFullPath(outputDirectory);
        Directory.CreateDirectory(fullOutDir);

        const string tenantSlug = "puliyanmakkal-shotokan";
        const string certCode = "PSK-DAN1-2026-0042";
        const string issuerDidWeb = "did:web:puliyanmakkalshotokankarate.org";
        const string statusListUrl = "https://puliyanmakkalshotokankarate.org/.well-known/bitstring-status/v1.json";
        const int statusListIndex = 42;

        var pack = ShotokanKarateEngine.LoadDefaultEmbeddedPack();
        var keySet = CreatePuliyanmakkalPilotKeySet(issuerDidWeb);
        var baseUtc = new DateTimeOffset(2026, 12, 29, 6, 0, 0, TimeSpan.Zero);
        var ratifiedUtc = baseUtc.AddMinutes(-15);

        var senseiSig = new OfficerSignature("BranchSensei", "SENSEI-PSK-02", "Sensei Rajesh Nair", "branch-sensei-1", "11aa22bb", baseUtc);
        var shihanSig = new OfficerSignature("ChiefInstructor", "SHIHAN-PSK-01", "Shihan Puliyanmakkal", "chief-instructor-1", "33cc44dd", baseUtc);
        var karateEngine = new ShotokanKarateEngine(pack);
        _ = karateEngine.RatifyAndAppendGrading(
            "org-psk-001", "dojo-hombu", "grd-2026-q4-hombu", "ATH-MINOR-01",
            "KYU_2", "KYU_1", 82, 84, 83, true, [senseiSig, shihanSig], baseUtc.AddMinutes(-30));
        var minorDanEv = karateEngine.RatifyAndAppendGrading(
            "org-psk-001", "dojo-hombu", "grd-2026-q4-hombu", "ATH-MINOR-01",
            "KYU_1", "DAN_1", 85, 87, 86, true, [senseiSig, shihanSig], ratifiedUtc);

        var beltRecord = new RatifiedBeltCredentialRecord(
            CertificateCode: certCode,
            TenantId: "org-psk-001",
            TenantSlug: tenantSlug,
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
            LedgerRootSha256: minorDanEv.EntryHashHex,
            IssuerDidWeb: issuerDidWeb,
            BitstringStatusListUrl: statusListUrl,
            BitstringStatusListIndex: statusListIndex,
            BitstringStatusListVersion: "2026-v1",
            ExaminerSignatures: [senseiSig, shihanSig],
            RatifiedAtUtc: ratifiedUtc);

        var export = ExportVerifiedMartialArtsRankCredential(
            record: beltRecord,
            athleteFoliumDid: keySet.MinorHolderKey.DidKey,
            examinerSigningKeys: keySet.DualExaminerKeys,
            issuerName: "Puliyanmakkal Shotokan Karate",
            hasRevocableGuardianConsent: false);

        if (!export.Succeeded || string.IsNullOrWhiteSpace(export.CredentialJson) || string.IsNullOrWhiteSpace(export.PayloadSha256Hex))
            throw new InvalidOperationException($"Failed to export Composite Ed25519+ML-DSA-87 Folium fixture: {export.RefusalCode} ({export.RefusalReason})");

        var validCred = JsonSerializer.Deserialize<GodhaShotokanBeltCredential>(export.CredentialJson)
            ?? throw new InvalidOperationException("Failed to deserialize generated valid credential.");
        var tamperedCred = validCred with { RankOrAwardTitle = "5th Dan · Black Belt (Godan)" };

        // Construct vc-tampered-pqc.json: 100% VALID payload + 100% VALID classical Ed25519 signature +
        // 100% VALID Ed25519 half [0..64] of CompositeSignatureBase64, with 1-byte flip in ML-DSA-87 half [64..]!
        var p0 = validCred.ExaminerProofs[0];
        var tamperedCompBytes = Convert.FromBase64String(p0.CompositeSignatureBase64!);
        tamperedCompBytes[InnvtPqcConstants.Ed25519SignatureBytes] ^= 0x01;
        var tamperedMlBytes = tamperedCompBytes[InnvtPqcConstants.Ed25519SignatureBytes..];
        var tamperedP0 = p0 with
        {
            CompositeSignatureBase64 = Convert.ToBase64String(tamperedCompBytes),
            MlDsa87SignatureBase64 = Convert.ToBase64String(tamperedMlBytes),
        };
        var tamperedPqcCred = validCred with
        {
            ExaminerProofs = validCred.ExaminerProofs.SetItem(0, tamperedP0),
        };

        var activeStatusList = CreateSignedDidWebBitstringStatusList(
            statusListId: statusListUrl,
            issuerDidWeb: issuerDidWeb,
            issuerStatusKeys: keySet.StatusListKey,
            bitLength: 16384,
            revokedIndices: null,
            capturedAtUtc: baseUtc);

        var revokedStatusList = RevokeIndexInDidWebStatusList(
            existing: activeStatusList,
            issuerStatusKeys: keySet.StatusListKey,
            indexToRevoke: statusListIndex,
            capturedAtUtc: baseUtc.AddMinutes(5));

        var validPath = Path.Combine(fullOutDir, "vc-valid.json");
        var tamperedPath = Path.Combine(fullOutDir, "vc-tampered.json");
        var tamperedPqcPath = Path.Combine(fullOutDir, "vc-tampered-pqc.json");
        var didWebPath = Path.Combine(fullOutDir, "did-web.json");
        var activePath = Path.Combine(fullOutDir, "status-list-active.json");
        var revokedPath = Path.Combine(fullOutDir, "status-list-revoked.json");
        var checksumsPath = Path.Combine(fullOutDir, "SHA256SUMS.txt");

        var validJson = export.CredentialJson;
        var tamperedJson = JsonSerializer.Serialize(tamperedCred, IndentedJsonOptions);
        var tamperedPqcJson = JsonSerializer.Serialize(tamperedPqcCred, IndentedJsonOptions);
        var didWebJson = JsonSerializer.Serialize(keySet.DidWebDocument, IndentedJsonOptions);
        var activeJson = JsonSerializer.Serialize(activeStatusList, IndentedJsonOptions);
        var revokedJson = JsonSerializer.Serialize(revokedStatusList, IndentedJsonOptions);

        var utf8NoBom = new UTF8Encoding(encoderShouldEmitUTF8Identifier: false);
        File.WriteAllText(validPath, validJson + "\n", utf8NoBom);
        File.WriteAllText(tamperedPath, tamperedJson + "\n", utf8NoBom);
        File.WriteAllText(tamperedPqcPath, tamperedPqcJson + "\n", utf8NoBom);
        File.WriteAllText(didWebPath, didWebJson + "\n", utf8NoBom);
        File.WriteAllText(activePath, activeJson + "\n", utf8NoBom);
        File.WriteAllText(revokedPath, revokedJson + "\n", utf8NoBom);

        // Round-trip self-verification directly from persisted JSON files
        var diskValid = JsonSerializer.Deserialize<GodhaShotokanBeltCredential>(File.ReadAllText(validPath))!;
        var diskTampered = JsonSerializer.Deserialize<GodhaShotokanBeltCredential>(File.ReadAllText(tamperedPath))!;
        var diskTamperedPqc = JsonSerializer.Deserialize<GodhaShotokanBeltCredential>(File.ReadAllText(tamperedPqcPath))!;
        var diskDidWeb = JsonSerializer.Deserialize<GodhaDidWebKeyDocument>(File.ReadAllText(didWebPath))!;
        var diskActive = JsonSerializer.Deserialize<GodhaBitstringStatusListV1>(File.ReadAllText(activePath))!;
        var diskRevoked = JsonSerializer.Deserialize<GodhaBitstringStatusListV1>(File.ReadAllText(revokedPath))!;

        if (!VerifyDualKeyShotokanBeltOffline(diskValid, diskDidWeb, diskActive, baseUtc.AddMinutes(1)))
            throw new InvalidOperationException("Round-trip self-check FAILED: vc-valid.json + status-list-active.json did not verify.");
        if (VerifyDualKeyShotokanBeltOffline(diskTampered, diskDidWeb, diskActive, baseUtc.AddMinutes(1)))
            throw new InvalidOperationException("Round-trip self-check FAILED: vc-tampered.json was unexpectedly accepted.");

        // Confirm vc-tampered-pqc.json keeps classical Ed25519 valid while FAIL-CLOSED rejecting PQC ML-DSA-87!
        var canonicalPqcBytes = BuildShotokanCanonicalSigningBytes(diskTamperedPqc);
        var classicalStillValid = GodhaEd25519.Verify(
            canonicalPqcBytes,
            Convert.FromBase64String(diskTamperedPqc.ExaminerProofs[0].SignatureBase64),
            diskDidWeb.VerificationMethodPublicKeys[diskTamperedPqc.ExaminerProofs[0].VerificationMethod]);
        if (!classicalStillValid)
            throw new InvalidOperationException("Round-trip self-check FAILED: vc-tampered-pqc.json classical Ed25519 proof should remain intact.");
        if (VerifyDualKeyShotokanBeltOffline(diskTamperedPqc, diskDidWeb, diskActive, baseUtc.AddMinutes(1)))
            throw new InvalidOperationException("Round-trip self-check FAILED: vc-tampered-pqc.json (1-byte ML-DSA-87 tamper) was unexpectedly accepted.");

        if (VerifyDualKeyShotokanBeltOffline(diskValid, diskDidWeb, diskRevoked, baseUtc.AddMinutes(6)))
            throw new InvalidOperationException("Round-trip self-check FAILED: status-list-revoked.json did not reject bit #42.");
        if (validJson.Contains("Aarav Menon", StringComparison.OrdinalIgnoreCase) ||
            tamperedPqcJson.Contains("Aarav Menon", StringComparison.OrdinalIgnoreCase))
        {
            throw new InvalidOperationException("DPDP minor privacy self-check FAILED: raw minor full name leaked into exported VC JSON.");
        }

        string[] orderedFiles =
        [
            "did-web.json",
            "status-list-active.json",
            "status-list-revoked.json",
            "vc-tampered-pqc.json",
            "vc-tampered.json",
            "vc-valid.json",
        ];
        var sumLines = orderedFiles.Select(name =>
        {
            var sha = GodhaEd25519.ComputeSha256Hex(File.ReadAllBytes(Path.Combine(fullOutDir, name)));
            return $"{sha}  {name}";
        });
        File.WriteAllText(checksumsPath, string.Join("\n", sumLines) + "\n", utf8NoBom);

        return new GodhaFoliumInteropFixtureBundle(
            OutputDirectory: fullOutDir,
            CertificateCode: certCode,
            IssuerDidWeb: issuerDidWeb,
            Cryptosuite: CryptosuiteEdDsaJcs2022,
            PqcCryptosuite: PqcCryptosuiteMlDsa87Jcs2026,
            CompositeContext: CompositeContextGodhaFoliumV2,
            CanonicalPayloadSha256Hex: export.PayloadSha256Hex,
            ValidCredentialPath: validPath,
            TamperedCredentialPath: tamperedPath,
            TamperedPqcCredentialPath: tamperedPqcPath,
            DidWebKeyDocumentPath: didWebPath,
            ActiveStatusListPath: activePath,
            RevokedStatusListPath: revokedPath,
            ChecksumsPath: checksumsPath);
    }

    private static List<GodhaExaminerSigningKey> ValidateExplicitExaminerSigningKeys(
        IReadOnlyList<GodhaExaminerSigningKey>? supplied)
    {
        var valid = new List<GodhaExaminerSigningKey>();
        if (supplied is null || supplied.Count == 0)
            return valid;

        foreach (var key in supplied)
        {
            if (key is null || string.IsNullOrWhiteSpace(key.KeyFragment))
                continue;
            if (key.Seed32 is not { Length: InnvtPqcConstants.Ed25519PrivateKeyBytes } ||
                key.PublicKey32 is not { Length: InnvtPqcConstants.Ed25519PublicKeyBytes } ||
                key.MlDsa87Seed32 is not { Length: InnvtPqcConstants.MlDsa87SeedBytes } ||
                key.MlDsa87PublicKey2592 is not { Length: InnvtPqcConstants.MlDsa87PublicKeyBytes })
            {
                continue;
            }
            if (!GodhaEd25519.DerivePublicKey(key.Seed32).AsSpan().SequenceEqual(key.PublicKey32))
                continue;

            valid.Add(key);
        }

        return valid;
    }

    private static bool TryDecodeExactBase64(string? value, int expectedByteLength, out byte[] bytes)
    {
        bytes = [];
        if (string.IsNullOrWhiteSpace(value))
            return false;

        try
        {
            var decoded = Convert.FromBase64String(value);
            if (decoded.Length != expectedByteLength)
                return false;
            bytes = decoded;
            return true;
        }
        catch (FormatException)
        {
            return false;
        }
    }

    private static bool VerifyBitstringStatusListOffline(
        GodhaBitstringStatusListV1 list,
        GodhaDidWebKeyDocument pinnedDidWebDocument)
    {
        byte[]? pubKey = null;
        if (string.Equals(list.IssuerDid, pinnedDidWebDocument.DidWeb, StringComparison.Ordinal))
            pubKey = pinnedDidWebDocument.StatusListPublicKey;
        else if (GodhaEd25519.TryDecodeDidKey(list.IssuerDid, out var decoded))
            pubKey = decoded;

        if (pubKey is null || pubKey.Length != InnvtPqcConstants.Ed25519PublicKeyBytes)
            return false;

        try
        {
            var signBytes = Encoding.UTF8.GetBytes(
                $"bitstring-v1|{list.StatusListId}|{list.IssuerDid}|{list.StatusPurpose}|{list.CapturedAtUtc:O}|{list.CompressedBitstringBase64}");
            var sig = Convert.FromBase64String(list.IssuerSignatureBase64);
            return GodhaEd25519.Verify(signBytes, sig, pubKey);
        }
        catch (FormatException)
        {
            return false;
        }
    }

    private static byte[] DecompressBitstring(string compressedBase64)
    {
        var bytes = Convert.FromBase64String(compressedBase64);
        using var input = new MemoryStream(bytes);
        using var gz = new GZipStream(input, CompressionMode.Decompress);
        using var output = new MemoryStream();
        gz.CopyTo(output);
        return output.ToArray();
    }

    private static bool IsBitSetInCompressedBitstring(string compressedBase64, int bitIndex)
    {
        var raw = DecompressBitstring(compressedBase64);
        if (bitIndex < 0 || bitIndex >= raw.Length * 8)
            return false;
        return (raw[bitIndex / 8] & (1 << (7 - (bitIndex % 8)))) != 0;
    }
}
