// SPDX-License-Identifier: MIT
// Copyright 2026 Godha / Innvt contributors.

using System.Collections.Immutable;
using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using Godha.Core.Domain;

namespace Godha.Core.Services;

/// <summary>
/// Canonical <b>Godha Connect v1</b> multi-tenant external website integration runtime matching
/// <c>docs/contracts/godha-connect-v1.openapi.yaml</c> and
/// <c>docs/contracts/godha-connect-webhooks-v1.schema.json</c>.
/// Enforces tenant isolation, <c>gdc_pub_*</c>/<c>gdc_sec_*</c> API key &amp; CORS allowlists,
/// India DPDP Act 2023 minor (&lt;18) guardian consent + <c>InitialsOnly</c> defaults,
/// exact-code credential lookup ONLY, strong <c>ETag</c> + <c>stale-while-revalidate=86400</c>,
/// and HMAC-SHA256 signed webhook emission with <c>&lt;=300s</c> replay protection.
/// </summary>
public sealed partial class GodhaConnectService
{
    public const string PublicSwrCacheControl = "public, max-age=60, stale-while-revalidate=86400";
    public const string CredentialVerifyCacheControl = "public, max-age=30, stale-while-revalidate=86400";
    public const int DefaultWebhookReplayMaxSkewSeconds = 300;

    private static readonly JsonSerializerOptions CanonicalJsonOptions = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        WriteIndented = false,
    };

    private readonly Dictionary<string, TenantOrganizationRecord> _tenantsBySlug = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, List<TenantBranchRecord>> _branchesByTenant = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, List<TenantInstructorRecord>> _instructorsByTenant = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, List<TenantBatchScheduleRecord>> _schedulesByTenant = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, Dictionary<string, EnrollmentIntakeRecord>> _enrollmentsByTenantIdempotency = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, Dictionary<string, RatifiedBeltCredentialRecord>> _credentialsByTenantCode = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, Dictionary<string, TournamentBracketRecord>> _tournamentsByTenantEvent = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, ConnectApiKeyRecord> _apiKeysByRawValue = new(StringComparer.Ordinal);
    private readonly Dictionary<string, string> _webhookSecretsByTenant = new(StringComparer.OrdinalIgnoreCase);
    private readonly List<SignedWebhookDelivery> _emittedWebhooks = [];

    [GeneratedRegex("^[A-Za-z0-9][A-Za-z0-9\\-]{5,63}$", RegexOptions.CultureInvariant)]
    private static partial Regex ExactCertificateCodeRegex();

    public IReadOnlyList<SignedWebhookDelivery> EmittedWebhooks => _emittedWebhooks;

    public void RegisterTenant(TenantOrganizationRecord tenant, string webhookSecret)
    {
        ArgumentNullException.ThrowIfNull(tenant);
        ArgumentException.ThrowIfNullOrWhiteSpace(webhookSecret);
        _tenantsBySlug[tenant.TenantSlug] = tenant;
        _webhookSecretsByTenant[tenant.TenantSlug] = webhookSecret;
        _branchesByTenant.TryAdd(tenant.TenantSlug, []);
        _instructorsByTenant.TryAdd(tenant.TenantSlug, []);
        _schedulesByTenant.TryAdd(tenant.TenantSlug, []);
        _enrollmentsByTenantIdempotency.TryAdd(tenant.TenantSlug, new Dictionary<string, EnrollmentIntakeRecord>(StringComparer.Ordinal));
        _credentialsByTenantCode.TryAdd(tenant.TenantSlug, new Dictionary<string, RatifiedBeltCredentialRecord>(StringComparer.OrdinalIgnoreCase));
        _tournamentsByTenantEvent.TryAdd(tenant.TenantSlug, new Dictionary<string, TournamentBracketRecord>(StringComparer.OrdinalIgnoreCase));
    }

    public void RegisterApiKey(ConnectApiKeyRecord keyRecord)
    {
        ArgumentNullException.ThrowIfNull(keyRecord);
        if (keyRecord.Scope == ConnectApiKeyScope.PublishableReadAndIntake &&
            !keyRecord.RawKeyValue.StartsWith("gdc_pub_", StringComparison.Ordinal))
        {
            throw new ArgumentException("Publishable keys must use the 'gdc_pub_' prefix.", nameof(keyRecord));
        }

        if (keyRecord.Scope == ConnectApiKeyScope.SecretServerFull &&
            !keyRecord.RawKeyValue.StartsWith("gdc_sec_", StringComparison.Ordinal))
        {
            throw new ArgumentException("Server secret keys must use the 'gdc_sec_' prefix.", nameof(keyRecord));
        }

        _apiKeysByRawValue[keyRecord.RawKeyValue] = keyRecord;
    }

    public void AddBranch(string tenantSlug, TenantBranchRecord branch)
    {
        ArgumentNullException.ThrowIfNull(branch);
        var tenant = RequireTenant(tenantSlug);
        if (!string.Equals(tenant.TenantId, branch.TenantId, StringComparison.Ordinal))
            throw new InvalidOperationException("Branch tenantId mismatch — cross-tenant registration denied.");
        _branchesByTenant[tenantSlug].Add(branch);
    }

    public void AddInstructor(string tenantSlug, TenantInstructorRecord instructor)
    {
        ArgumentNullException.ThrowIfNull(instructor);
        var tenant = RequireTenant(tenantSlug);
        if (!string.Equals(tenant.TenantId, instructor.TenantId, StringComparison.Ordinal))
            throw new InvalidOperationException("Instructor tenantId mismatch — cross-tenant registration denied.");
        _instructorsByTenant[tenantSlug].Add(instructor);
    }

    public void AddSchedule(string tenantSlug, TenantBatchScheduleRecord schedule)
    {
        ArgumentNullException.ThrowIfNull(schedule);
        var tenant = RequireTenant(tenantSlug);
        if (!string.Equals(tenant.TenantId, schedule.TenantId, StringComparison.Ordinal))
            throw new InvalidOperationException("Schedule tenantId mismatch — cross-tenant registration denied.");
        _schedulesByTenant[tenantSlug].Add(schedule);
    }

    public SignedWebhookDelivery RegisterRatifiedBeltCredential(
        RatifiedBeltCredentialRecord credential,
        DateTimeOffset? emittedAtUtc = null)
    {
        ArgumentNullException.ThrowIfNull(credential);
        var tenant = RequireTenant(credential.TenantSlug);
        if (!string.Equals(tenant.TenantId, credential.TenantId, StringComparison.Ordinal))
            throw new InvalidOperationException("Credential tenantId mismatch — cross-tenant write denied.");
        if (!ExactCertificateCodeRegex().IsMatch(credential.CertificateCode))
            throw new ArgumentException($"Invalid certificateCode '{credential.CertificateCode}'.");

        _credentialsByTenantCode[credential.TenantSlug][credential.CertificateCode] = credential;

        var delivery = EmitTenantWebhook(
            tenant.TenantSlug,
            GodhaWebhookEventType.CertificateIssued,
            "certificate.issued",
            cacheTags:
            [
                $"tenant:{tenant.TenantSlug}",
                $"credential:{tenant.TenantSlug}:{credential.CertificateCode.ToUpperInvariant()}",
            ],
            payload: new
            {
                certificateCode = credential.CertificateCode,
                credentialType = "GodhaMartialArtsRankCredential",
                issuerDidWeb = credential.IssuerDidWeb,
                ledgerRootSha256 = credential.LedgerRootSha256,
                bitstringStatusListUrl = credential.BitstringStatusListUrl,
                bitstringStatusListIndex = credential.BitstringStatusListIndex,
            },
            forceBitstringRefresh: false,
            occurredAtUtc: emittedAtUtc);

        return delivery;
    }

    public SignedWebhookDelivery RegisterTournamentBracket(
        TournamentBracketRecord bracket,
        DateTimeOffset? emittedAtUtc = null)
    {
        ArgumentNullException.ThrowIfNull(bracket);
        var tenant = RequireTenant(bracket.TenantSlug);
        if (!string.Equals(tenant.TenantId, bracket.TenantId, StringComparison.Ordinal))
            throw new InvalidOperationException("Tournament tenantId mismatch — cross-tenant write denied.");

        _tournamentsByTenantEvent[bracket.TenantSlug][bracket.EventId] = bracket;

        var isRatified = bracket.LifecycleState == MatchLifecycleState.RatifiedOfficial;
        return EmitTenantWebhook(
            tenant.TenantSlug,
            isRatified ? GodhaWebhookEventType.TournamentResultsRatified : GodhaWebhookEventType.TournamentBracketPublished,
            isRatified ? "tournament.results.ratified" : "tournament.bracket.published",
            cacheTags:
            [
                $"tenant:{tenant.TenantSlug}",
                $"tournament:{tenant.TenantSlug}:{bracket.EventId}",
            ],
            payload: new
            {
                eventId = bracket.EventId,
                disciplinePackId = bracket.DisciplinePackId,
                lifecycleState = bracket.LifecycleState.ToString(),
                ledgerRootSha256 = bracket.LedgerRootSha256,
            },
            forceBitstringRefresh: false,
            occurredAtUtc: emittedAtUtc ?? bracket.UpdatedAtUtc);
    }

    /// <summary>GET /connect/v1/tenants/{slug}/tournaments/{eventId}/brackets</summary>
    public ConnectHttpResponse<TournamentBracketRecord> GetTournamentBrackets(
        string tenantSlug,
        string eventId,
        string apiKey,
        string? originHeader = null,
        string? ifNoneMatch = null)
    {
        var auth = Authorize(tenantSlug, apiKey, originHeader);
        if (auth.Error is not null)
            return ErrorResponse<TournamentBracketRecord>(auth.StatusCode, auth.Error, auth.Detail);

        if (string.IsNullOrWhiteSpace(eventId) || !_tournamentsByTenantEvent[tenantSlug].TryGetValue(eventId, out var bracket))
            return ErrorResponse<TournamentBracketRecord>(404, "tournament_not_found", $"Tournament '{eventId}' not found in tenant '{tenantSlug}'.");

        var etag = ComputeStrongEtag(bracket);
        var tags = $"tenant:{tenantSlug},tournament:{tenantSlug}:{bracket.EventId}";
        if (string.Equals(ifNoneMatch, etag, StringComparison.Ordinal))
            return new ConnectHttpResponse<TournamentBracketRecord>(304, null, etag, PublicSwrCacheControl, tags, auth.AllowedOrigin);

        return new ConnectHttpResponse<TournamentBracketRecord>(200, bracket, etag, PublicSwrCacheControl, tags, auth.AllowedOrigin);
    }

    /// <summary>GET /connect/v1/tenants/{slug}/profile</summary>
    public ConnectHttpResponse<TenantOrganizationRecord> GetTenantProfile(
        string tenantSlug,
        string apiKey,
        string? originHeader = null,
        string? ifNoneMatch = null)
    {
        var auth = Authorize(tenantSlug, apiKey, originHeader);
        if (auth.Error is not null)
            return ErrorResponse<TenantOrganizationRecord>(auth.StatusCode, auth.Error, auth.Detail);

        var tenant = _tenantsBySlug[tenantSlug];
        var etag = ComputeStrongEtag(tenant);
        var tags = $"tenant:{tenant.TenantSlug},profile:{tenant.TenantSlug}";
        if (string.Equals(ifNoneMatch, etag, StringComparison.Ordinal))
            return new ConnectHttpResponse<TenantOrganizationRecord>(304, null, etag, PublicSwrCacheControl, tags, auth.AllowedOrigin);

        return new ConnectHttpResponse<TenantOrganizationRecord>(200, tenant, etag, PublicSwrCacheControl, tags, auth.AllowedOrigin);
    }

    /// <summary>GET /connect/v1/tenants/{slug}/branches (Level 1 regionCode optional/bypassable per A1)</summary>
    public ConnectHttpResponse<ImmutableArray<TenantBranchRecord>> ListBranches(
        string tenantSlug,
        string apiKey,
        string? originHeader = null,
        string? regionCode = null,
        string? discipline = null,
        string? ifNoneMatch = null)
    {
        var auth = Authorize(tenantSlug, apiKey, originHeader);
        if (auth.Error is not null)
            return ErrorResponse<ImmutableArray<TenantBranchRecord>>(auth.StatusCode, auth.Error, auth.Detail);

        IEnumerable<TenantBranchRecord> query = _branchesByTenant[tenantSlug];
        if (!string.IsNullOrWhiteSpace(regionCode))
            query = query.Where(b => string.Equals(b.RegionCode, regionCode, StringComparison.OrdinalIgnoreCase));
        if (!string.IsNullOrWhiteSpace(discipline))
            query = query.Where(b => b.Disciplines.Any(d => string.Equals(d, discipline, StringComparison.OrdinalIgnoreCase)));

        var items = query.ToImmutableArray();
        var etag = ComputeStrongEtag(items);
        var tags = $"tenant:{tenantSlug},branches:{tenantSlug}";
        if (string.Equals(ifNoneMatch, etag, StringComparison.Ordinal))
            return new ConnectHttpResponse<ImmutableArray<TenantBranchRecord>>(304, default, etag, PublicSwrCacheControl, tags, auth.AllowedOrigin);

        return new ConnectHttpResponse<ImmutableArray<TenantBranchRecord>>(200, items, etag, PublicSwrCacheControl, tags, auth.AllowedOrigin);
    }

    /// <summary>GET /connect/v1/tenants/{slug}/instructors (strictly opted-in public Sensei roll per A3)</summary>
    public ConnectHttpResponse<ImmutableArray<TenantInstructorRecord>> ListOptedInInstructors(
        string tenantSlug,
        string apiKey,
        string? originHeader = null,
        string? branchId = null,
        string? ifNoneMatch = null)
    {
        var auth = Authorize(tenantSlug, apiKey, originHeader);
        if (auth.Error is not null)
            return ErrorResponse<ImmutableArray<TenantInstructorRecord>>(auth.StatusCode, auth.Error, auth.Detail);

        IEnumerable<TenantInstructorRecord> query = _instructorsByTenant[tenantSlug].Where(i => i.OptedInPublic);
        if (!string.IsNullOrWhiteSpace(branchId))
            query = query.Where(i => i.BranchIds.Any(b => string.Equals(b, branchId, StringComparison.OrdinalIgnoreCase)));

        var items = query.ToImmutableArray();
        var etag = ComputeStrongEtag(items);
        var tags = $"tenant:{tenantSlug},instructors:{tenantSlug}";
        if (string.Equals(ifNoneMatch, etag, StringComparison.Ordinal))
            return new ConnectHttpResponse<ImmutableArray<TenantInstructorRecord>>(304, default, etag, PublicSwrCacheControl, tags, auth.AllowedOrigin);

        return new ConnectHttpResponse<ImmutableArray<TenantInstructorRecord>>(200, items, etag, PublicSwrCacheControl, tags, auth.AllowedOrigin);
    }

    /// <summary>GET /connect/v1/tenants/{slug}/schedules</summary>
    public ConnectHttpResponse<ImmutableArray<TenantBatchScheduleRecord>> ListSchedules(
        string tenantSlug,
        string apiKey,
        string? originHeader = null,
        string? branchId = null,
        string? discipline = null,
        string? ageGroup = null,
        string? beltBand = null,
        string? ifNoneMatch = null)
    {
        var auth = Authorize(tenantSlug, apiKey, originHeader);
        if (auth.Error is not null)
            return ErrorResponse<ImmutableArray<TenantBatchScheduleRecord>>(auth.StatusCode, auth.Error, auth.Detail);

        IEnumerable<TenantBatchScheduleRecord> query = _schedulesByTenant[tenantSlug];
        if (!string.IsNullOrWhiteSpace(branchId))
            query = query.Where(s => string.Equals(s.BranchId, branchId, StringComparison.OrdinalIgnoreCase));
        if (!string.IsNullOrWhiteSpace(discipline))
            query = query.Where(s => string.Equals(s.DisciplinePackId, discipline, StringComparison.OrdinalIgnoreCase));
        if (!string.IsNullOrWhiteSpace(ageGroup))
            query = query.Where(s => string.Equals(s.AgeGroup, ageGroup, StringComparison.OrdinalIgnoreCase));
        if (!string.IsNullOrWhiteSpace(beltBand))
            query = query.Where(s => s.BeltBand is not null && s.BeltBand.Contains(beltBand, StringComparison.OrdinalIgnoreCase));

        var items = query.ToImmutableArray();
        var etag = ComputeStrongEtag(items);
        var tags = $"tenant:{tenantSlug},schedules:{tenantSlug}";
        if (string.Equals(ifNoneMatch, etag, StringComparison.Ordinal))
            return new ConnectHttpResponse<ImmutableArray<TenantBatchScheduleRecord>>(304, default, etag, PublicSwrCacheControl, tags, auth.AllowedOrigin);

        return new ConnectHttpResponse<ImmutableArray<TenantBatchScheduleRecord>>(200, items, etag, PublicSwrCacheControl, tags, auth.AllowedOrigin);
    }

    /// <summary>
    /// POST /connect/v1/tenants/{slug}/enrollments
    /// Enforces mandatory <c>Idempotency-Key</c> deduplication and India DPDP Act 2023
    /// <c>&lt;18</c> Guardian Consent defaulting <c>PublicDisplayNameMode</c> to <c>InitialsOnly</c>.
    /// </summary>
    public ConnectHttpResponse<EnrollmentIntakeRecord> SubmitEnrollment(
        string tenantSlug,
        string apiKey,
        string idempotencyKey,
        EnrollmentIntakeRequest request,
        string? originHeader = null,
        DateTimeOffset? receivedAtUtc = null)
    {
        ArgumentNullException.ThrowIfNull(request);
        var auth = Authorize(tenantSlug, apiKey, originHeader);
        if (auth.Error is not null)
            return ErrorResponse<EnrollmentIntakeRecord>(auth.StatusCode, auth.Error, auth.Detail);

        if (string.IsNullOrWhiteSpace(idempotencyKey))
            return ErrorResponse<EnrollmentIntakeRecord>(400, "idempotency_key_required", "Idempotency-Key header is required.");

        if (!request.DpdpNoticeAccepted)
            return ErrorResponse<EnrollmentIntakeRecord>(422, "dpdp_notice_required", "DPDP Act 2023 privacy notice acceptance is required.");

        var tenant = _tenantsBySlug[tenantSlug];
        var branchExists = _branchesByTenant[tenantSlug].Any(b => string.Equals(b.BranchId, request.BranchId, StringComparison.Ordinal));
        if (!branchExists)
            return ErrorResponse<EnrollmentIntakeRecord>(404, "branch_not_found", $"Branch '{request.BranchId}' does not exist in tenant '{tenantSlug}'.");

        var idempStore = _enrollmentsByTenantIdempotency[tenantSlug];
        if (idempStore.TryGetValue(idempotencyKey, out var existing))
        {
            return string.Equals(existing.ApplicantFullName, request.ApplicantFullName, StringComparison.Ordinal) &&
                   string.Equals(existing.BranchId, request.BranchId, StringComparison.Ordinal)
                ? new ConnectHttpResponse<EnrollmentIntakeRecord>(201, existing, AccessControlAllowOrigin: auth.AllowedOrigin)
                : ErrorResponse<EnrollmentIntakeRecord>(409, "idempotency_key_conflict", "Idempotency-Key already used with a different enrollment payload.");
        }

        // Strict India DPDP Act 2023 Minor (<18) Guardian Consent enforcement
        PublicDisplayNameMode effectiveDisplayMode;
        var guardianCaptured = false;
        if (request.IsMinor)
        {
            if (request.GuardianConsent is null ||
                !request.GuardianConsent.IsActive ||
                string.IsNullOrWhiteSpace(request.GuardianConsent.GuardianFullName) ||
                string.IsNullOrWhiteSpace(request.GuardianConsent.GuardianPhone))
            {
                return ErrorResponse<EnrollmentIntakeRecord>(
                    422,
                    "dpdp_guardian_consent_required",
                    "Minor (<18) enrollments require active India DPDP Act 2023 Guardian Consent (guardian name, phone, and explicit consentGranted=true).");
            }

            guardianCaptured = true;
            effectiveDisplayMode = request.GuardianConsent.PublicDisplayNameMode == PublicDisplayNameMode.FullNameAdult
                ? PublicDisplayNameMode.InitialsOnly
                : request.GuardianConsent.PublicDisplayNameMode;
        }
        else
        {
            effectiveDisplayMode = PublicDisplayNameMode.FullNameAdult;
        }

        var ts = receivedAtUtc ?? DateTimeOffset.UtcNow;
        var enrollmentId = $"enr-{tenantSlug}-{idempStore.Count + 1:D5}";
        var record = new EnrollmentIntakeRecord(
            EnrollmentId: enrollmentId,
            TenantId: tenant.TenantId,
            TenantSlug: tenantSlug,
            BranchId: request.BranchId,
            IdempotencyKey: idempotencyKey,
            Mode: request.Mode,
            DisciplinePackId: request.DisciplinePackId,
            ApplicantFullName: request.ApplicantFullName.Trim(),
            IsMinor: request.IsMinor,
            GuardianConsentCaptured: guardianCaptured,
            EffectiveDisplayMode: effectiveDisplayMode,
            Status: "PendingSenseiReview",
            ReceivedAtUtc: ts);

        idempStore[idempotencyKey] = record;

        // Emit signed webhook strictly with ZERO raw minor PII!
        _ = EmitTenantWebhook(
            tenantSlug,
            GodhaWebhookEventType.EnrollmentSubmitted,
            "enrollment.submitted",
            cacheTags: [$"tenant:{tenantSlug}", $"enrollments:{tenantSlug}:{request.BranchId}"],
            payload: new
            {
                enrollmentId = record.EnrollmentId,
                branchId = record.BranchId,
                mode = record.Mode.ToString().ToLowerInvariant(),
                isMinor = record.IsMinor,
                guardianConsentCaptured = record.GuardianConsentCaptured,
            },
            forceBitstringRefresh: false,
            occurredAtUtc: ts);

        return new ConnectHttpResponse<EnrollmentIntakeRecord>(201, record, AccessControlAllowOrigin: auth.AllowedOrigin);
    }

    /// <summary>
    /// GET /connect/v1/tenants/{slug}/credentials/verify/{certificateCode}
    /// Strict A4 contract: exact certificateCode lookup ONLY (zero wildcard/name search,
    /// zero student directory browsing, zero private PII, zero [A] coaching notes,
    /// and DPDP Act 2023 &lt;18 InitialsOnly default).
    /// </summary>
    public ConnectHttpResponse<CredentialVerificationResponse> VerifyCredentialByExactCode(
        string tenantSlug,
        string certificateCode,
        string apiKey,
        string? originHeader = null,
        string? ifNoneMatch = null)
    {
        var auth = Authorize(tenantSlug, apiKey, originHeader);
        if (auth.Error is not null)
            return ErrorResponse<CredentialVerificationResponse>(auth.StatusCode, auth.Error, auth.Detail);

        if (string.IsNullOrWhiteSpace(certificateCode) || !ExactCertificateCodeRegex().IsMatch(certificateCode))
        {
            return ErrorResponse<CredentialVerificationResponse>(
                400,
                "invalid_certificate_code",
                "Exact certificateCode is required (alphanumeric + hyphen, 6–64 chars); wildcard or name queries are strictly prohibited.");
        }

        var creds = _credentialsByTenantCode[tenantSlug];
        if (!creds.TryGetValue(certificateCode, out var rec))
        {
            var notFound = new CredentialVerificationResponse(
                Status: CredentialVerificationStatus.NotFound,
                CertificateCode: certificateCode,
                TenantSlug: null,
                CredentialType: null,
                DisplayName: null,
                DisplayNameMode: null,
                RankOrAwardTitle: null,
                BranchName: null,
                DisciplinePackId: null,
                SyllabusPackSha256: null,
                RatifiedAtUtc: null,
                RevokedAtUtc: null,
                RevocationReasonCode: null,
                LedgerRootSha256: null,
                IssuerDidWeb: null,
                BitstringStatusListUrl: null,
                BitstringStatusListIndex: null,
                FoliumVc20ProofSuite: null,
                ExaminerSigners: []);
            return new ConnectHttpResponse<CredentialVerificationResponse>(404, notFound, AccessControlAllowOrigin: auth.AllowedOrigin);
        }

        // Enforce minor (<18) display mode fail-closed
        var effectiveMode = rec.IsMinor && rec.DisplayNameMode == PublicDisplayNameMode.FullNameAdult
            ? PublicDisplayNameMode.InitialsOnly
            : rec.DisplayNameMode;

        var formattedName = FoliumCredentialBridgeService.FormatPublicDisplayName(rec.AthleteFullName, effectiveMode);
        var witnesses = rec.ExaminerSignatures
            .Select(s => new PublicExaminerWitness(s.Role, s.OfficerName, s.PublicKeyId))
            .ToImmutableArray();

        var response = new CredentialVerificationResponse(
            Status: rec.RevokedAtUtc is null ? CredentialVerificationStatus.Valid : CredentialVerificationStatus.Revoked,
            CertificateCode: rec.CertificateCode,
            TenantSlug: rec.TenantSlug,
            CredentialType: "GodhaMartialArtsRankCredential",
            DisplayName: formattedName,
            DisplayNameMode: effectiveMode,
            RankOrAwardTitle: rec.RankDisplayTitle,
            BranchName: rec.BranchName,
            DisciplinePackId: rec.DisciplinePackId,
            SyllabusPackSha256: rec.SyllabusPackSha256,
            RatifiedAtUtc: rec.RatifiedAtUtc,
            RevokedAtUtc: rec.RevokedAtUtc,
            RevocationReasonCode: rec.RevocationReasonCode,
            LedgerRootSha256: rec.LedgerRootSha256,
            IssuerDidWeb: rec.IssuerDidWeb,
            BitstringStatusListUrl: rec.BitstringStatusListUrl,
            BitstringStatusListIndex: rec.BitstringStatusListIndex,
            FoliumVc20ProofSuite: "eddsa-jcs-2022",
            ExaminerSigners: witnesses);

        var etag = ComputeStrongEtag(response);
        var tags = $"tenant:{tenantSlug},credential:{tenantSlug}:{rec.CertificateCode.ToUpperInvariant()},bitstring:{tenantSlug}:{rec.BitstringStatusListVersion}";
        if (string.Equals(ifNoneMatch, etag, StringComparison.Ordinal))
            return new ConnectHttpResponse<CredentialVerificationResponse>(304, null, etag, CredentialVerifyCacheControl, tags, auth.AllowedOrigin);

        return new ConnectHttpResponse<CredentialVerificationResponse>(200, response, etag, CredentialVerifyCacheControl, tags, auth.AllowedOrigin);
    }

    /// <summary>
    /// Revokes a previously issued belt credential, bumps the W3C Bitstring Status List version,
    /// and emits a signed <c>certificate.revoked</c> webhook with <c>forceBitstringRefresh: true</c>.
    /// </summary>
    public SignedWebhookDelivery RevokeCredential(
        string tenantSlug,
        string certificateCode,
        string reasonCode,
        string newBitstringStatusListVersion,
        DateTimeOffset? revokedAtUtc = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(reasonCode);
        ArgumentException.ThrowIfNullOrWhiteSpace(newBitstringStatusListVersion);

        var tenant = RequireTenant(tenantSlug);
        var creds = _credentialsByTenantCode[tenantSlug];
        if (!creds.TryGetValue(certificateCode, out var existing))
            throw new KeyNotFoundException($"Credential '{certificateCode}' not found in tenant '{tenantSlug}'.");

        var ts = revokedAtUtc ?? DateTimeOffset.UtcNow;
        var updated = existing with
        {
            RevokedAtUtc = ts,
            RevocationReasonCode = reasonCode,
            BitstringStatusListVersion = newBitstringStatusListVersion,
        };
        creds[certificateCode] = updated;

        return EmitTenantWebhook(
            tenant.TenantSlug,
            GodhaWebhookEventType.CertificateRevoked,
            "certificate.revoked",
            cacheTags:
            [
                $"tenant:{tenant.TenantSlug}",
                $"credential:{tenant.TenantSlug}:{certificateCode.ToUpperInvariant()}",
                $"bitstring:{tenant.TenantSlug}",
            ],
            payload: new
            {
                certificateCode = updated.CertificateCode,
                revokedAtUtc = ts.ToUniversalTime().ToString("O", CultureInfo.InvariantCulture),
                reasonCode,
                issuerDidWeb = updated.IssuerDidWeb,
                bitstringStatusListUrl = updated.BitstringStatusListUrl,
                bitstringStatusListVersion = newBitstringStatusListVersion,
                bitstringStatusListIndex = updated.BitstringStatusListIndex,
                forceBitstringRefresh = true,
            },
            forceBitstringRefresh: true,
            occurredAtUtc: ts);
    }

    private SignedWebhookDelivery EmitTenantWebhook(
        string tenantSlug,
        GodhaWebhookEventType eventType,
        string eventName,
        ImmutableArray<string> cacheTags,
        object payload,
        bool forceBitstringRefresh,
        DateTimeOffset? occurredAtUtc)
    {
        var secret = _webhookSecretsByTenant[tenantSlug];
        var delivery = GodhaWebhookSigner.CreateSignedDelivery(
            tenantSlug,
            secret,
            eventType,
            eventName,
            cacheTags,
            payload,
            forceBitstringRefresh,
            occurredAtUtc);
        _emittedWebhooks.Add(delivery);
        return delivery;
    }

    private TenantOrganizationRecord RequireTenant(string tenantSlug) =>
        _tenantsBySlug.TryGetValue(tenantSlug, out var tenant)
            ? tenant
            : throw new KeyNotFoundException($"Tenant '{tenantSlug}' is not registered.");

    private (int StatusCode, string? Error, string? Detail, string? AllowedOrigin) Authorize(
        string tenantSlug,
        string apiKey,
        string? originHeader)
    {
        if (!_tenantsBySlug.TryGetValue(tenantSlug, out var tenant))
            return (404, "tenant_not_found", $"Tenant '{tenantSlug}' was not found.", null);

        if (string.IsNullOrWhiteSpace(apiKey) || !_apiKeysByRawValue.TryGetValue(apiKey, out var keyRec))
            return (401, "invalid_api_key", "Missing or unrecognized Godha Connect API key.", null);

        if (!string.Equals(keyRec.TenantSlug, tenantSlug, StringComparison.OrdinalIgnoreCase))
            return (403, "cross_tenant_key_denied", "API key is not scoped to the requested tenant.", null);

        if (keyRec.Scope == ConnectApiKeyScope.SecretServerFull)
        {
            var echoed = !string.IsNullOrWhiteSpace(originHeader) &&
                         tenant.AllowedCorsOrigins.Any(o => string.Equals(o, originHeader, StringComparison.OrdinalIgnoreCase))
                ? originHeader
                : null;
            return (200, null, null, echoed);
        }

        // Publishable keys MUST match an allowlisted origin (strict CORS enforcement)
        if (string.IsNullOrWhiteSpace(originHeader))
            return (403, "origin_required_for_publishable_key", "Publishable browser keys require an allowlisted Origin header.", null);

        var allowed = keyRec.AllowedOrigins.Any(o => string.Equals(o, originHeader, StringComparison.OrdinalIgnoreCase)) &&
                      tenant.AllowedCorsOrigins.Any(o => string.Equals(o, originHeader, StringComparison.OrdinalIgnoreCase));
        if (!allowed)
            return (403, "cors_origin_denied", $"Origin '{originHeader}' is not allowlisted for tenant '{tenantSlug}'.", null);

        return (200, null, null, originHeader);
    }

    private static ConnectHttpResponse<T> ErrorResponse<T>(int status, string code, string? detail) =>
        new(status, default, ErrorCode: code, ErrorDetail: detail);

    private static string ComputeStrongEtag(object value)
    {
        var json = JsonSerializer.Serialize(value, CanonicalJsonOptions);
        var sha = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(json))).ToLowerInvariant();
        return $"\"sha256-{sha[..16]}\"";
    }

    /// <summary>
    /// Creates a deterministic seeded instance representing Flagship External Partner #1
    /// (<b>Puliyanmakkal Shotokan Karate</b> · <c>puliyanmakkal-shotokan</c>).
    /// </summary>
    public static (GodhaConnectService Service, string PublishableKey, string SecretKey, string WebhookSecret)
        CreatePuliyanmakkalSampleService(ShotokanDisciplinePack? pack = null)
    {
        var activePack = pack ?? ShotokanKarateEngine.LoadDefaultEmbeddedPack();
        var service = new GodhaConnectService();
        const string slug = "puliyanmakkal-shotokan";
        const string origin = "https://puliyanmakkalshotokankarate.org";
        const string pubKey = "gdc_pub_puliyanmakkal_demo_2026";
        const string secKey = "gdc_sec_puliyanmakkal_server_2026";
        const string whSecret = "whsec_puliyanmakkal_hmac_2026_secret";

        service.RegisterTenant(
            new TenantOrganizationRecord(
                TenantId: "org-psk-001",
                TenantSlug: slug,
                OrganizationName: "Puliyanmakkal Shotokan Karate",
                NativeName: "പുളിയന്മക്കൽ ഷോട്ടോകാൻ കരാട്ടെ",
                Tagline: "Discipline, Precision & Traditional Shotokan Budo",
                RegistrationNumber: "KER-KARATE-REG-PENDING",
                Affiliations: ["Traditional Shotokan Lineage"],
                ActiveDisciplines: [activePack.PackId],
                IssuerDidWeb: "did:web:puliyanmakkalshotokankarate.org",
                HierarchyMode: TenantHierarchyMode.AssociationToBranchDirect,
                AllowedCorsOrigins: [origin],
                UpdatedAtUtc: new DateTimeOffset(2026, 12, 28, 12, 0, 0, TimeSpan.Zero)),
            whSecret);

        service.RegisterApiKey(new ConnectApiKeyRecord("key-pub-1", slug, pubKey, ConnectApiKeyScope.PublishableReadAndIntake, [origin]));
        service.RegisterApiKey(new ConnectApiKeyRecord("key-sec-1", slug, secKey, ConnectApiKeyScope.SecretServerFull, [origin]));

        service.AddBranch(slug, new TenantBranchRecord(
            "org-psk-001", "dojo-hombu", "Hombu Main Dojo", null,
            "Main Road Dojo Hall", "Kottayam", "Kerala", "686001", "IN",
            "Chief Instructor (Shihan)", [activePack.PackId], true, null));

        service.AddBranch(slug, new TenantBranchRecord(
            "org-psk-001", "dojo-kochi", "Kochi Branch Dojo", null,
            "Ernakulam Sports Complex", "Kochi", "Kerala", "682011", "IN",
            "Senior Branch Sensei", [activePack.PackId], true, null));

        service.AddInstructor(slug, new TenantInstructorRecord(
            "org-psk-001", "inst-shihan-01", "Shihan Puliyanmakkal", "Chief Instructor (Shihan)",
            "6th Dan Black Belt", ["dojo-hombu", "dojo-kochi"], [activePack.PackId], OptedInPublic: true));

        service.AddInstructor(slug, new TenantInstructorRecord(
            "org-psk-001", "inst-private-02", "Assistant Sensei Private", "Assistant Instructor",
            "2nd Dan Black Belt", ["dojo-kochi"], [activePack.PackId], OptedInPublic: false));

        service.AddSchedule(slug, new TenantBatchScheduleRecord(
            "org-psk-001", "sch-kids-01", "dojo-hombu", activePack.PackId,
            "Juniors Traditional Shotokan", "juniors", "10th–5th Kyu",
            ["Mon", "Wed", "Fri"], "17:30", "19:00", "Asia/Kolkata", "Shihan Puliyanmakkal", "Open"));

        service.RegisterTournamentBracket(new TournamentBracketRecord(
            TenantId: "org-psk-001",
            TenantSlug: slug,
            EventId: "kerala-shotokan-open-2026",
            EventTitle: "Kerala Traditional Shotokan Championship 2026",
            DisciplinePackId: activePack.PackId,
            LifecycleState: MatchLifecycleState.RatifiedOfficial,
            LedgerRootSha256: "9e4b82c1a0f7e5d2c4b6a890123456789abcdef0123456789abcdef01234f09d",
            Divisions:
            [
                new TournamentDivisionRecord(
                    DivisionId: "div-junior-kata",
                    DivisionTitle: "Junior Kata (Fixed-Point Tenths)",
                    Format: "KataFixedPointTenths",
                    Standings:
                    [
                        new TournamentStandingRecord(1, "A. M.", PublicDisplayNameMode.InitialsOnly, "Hombu Main Dojo", "39.0", "GOLD · RATIFIED [T]"),
                        new TournamentStandingRecord(2, "D. K.", PublicDisplayNameMode.InitialsOnly, "Kochi Branch Dojo", "38.4", "SILVER · RATIFIED [T]")
                    ])
            ],
            UpdatedAtUtc: new DateTimeOffset(2026, 12, 28, 12, 0, 0, TimeSpan.Zero)));

        service._emittedWebhooks.Clear();

        return (service, pubKey, secKey, whSecret);
    }
}

/// <summary>
/// Constant-time HMAC-SHA256 webhook signer and replay-guarded verifier implementing
/// <c>docs/contracts/godha-connect-webhooks-v1.schema.json</c>.
/// </summary>
public static class GodhaWebhookSigner
{
    private static readonly JsonSerializerOptions WebhookJsonOptions = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        WriteIndented = false,
    };

    public static SignedWebhookDelivery CreateSignedDelivery(
        string tenantSlug,
        string webhookSecret,
        GodhaWebhookEventType eventType,
        string eventName,
        ImmutableArray<string> cacheTags,
        object payload,
        bool forceBitstringRefresh = false,
        DateTimeOffset? occurredAtUtc = null,
        string? explicitDeliveryId = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(tenantSlug);
        ArgumentException.ThrowIfNullOrWhiteSpace(webhookSecret);

        var ts = occurredAtUtc ?? DateTimeOffset.UtcNow;
        var deliveryId = explicitDeliveryId ?? Guid.NewGuid().ToString("D");
        var unixSeconds = ts.ToUnixTimeSeconds();

        var envelope = new
        {
            schemaVersion = "godha.connect.webhook.v1",
            deliveryId,
            eventType = eventName,
            tenantSlug,
            occurredAtUtc = ts.ToUniversalTime().ToString("O", CultureInfo.InvariantCulture),
            cacheInvalidation = new
            {
                cacheTags,
                staleWhileRevalidateSeconds = 86400,
                recommendedEtag = (string?)null,
            },
            payload,
        };

        var rawBody = JsonSerializer.Serialize(envelope, WebhookJsonOptions);
        var signatureHeader = ComputeSignatureHeader(webhookSecret, unixSeconds, rawBody);

        return new SignedWebhookDelivery(
            DeliveryId: deliveryId,
            EventType: eventType,
            EventName: eventName,
            TenantSlug: tenantSlug,
            TimestampUnixSeconds: unixSeconds,
            Signature256Header: signatureHeader,
            RawJsonBody: rawBody,
            CacheTags: cacheTags,
            ForceBitstringRefresh: forceBitstringRefresh);
    }

    public static string ComputeSignatureHeader(string webhookSecret, long timestampUnixSeconds, string rawBody)
    {
        var signingInput = $"{timestampUnixSeconds.ToString(CultureInfo.InvariantCulture)}.{rawBody}";
        using var hmac = new HMACSHA256(Encoding.UTF8.GetBytes(webhookSecret));
        var mac = hmac.ComputeHash(Encoding.UTF8.GetBytes(signingInput));
        return $"sha256={Convert.ToHexString(mac).ToLowerInvariant()}";
    }

    public static (bool IsValid, string RefusalCode) VerifyWebhookDelivery(
        string webhookSecret,
        long timestampUnixSeconds,
        string rawBody,
        string signature256Header,
        string deliveryId,
        ISet<string> seenDeliveryIds,
        DateTimeOffset? nowUtc = null,
        int maxSkewSeconds = GodhaConnectService.DefaultWebhookReplayMaxSkewSeconds)
    {
        ArgumentNullException.ThrowIfNull(seenDeliveryIds);
        if (string.IsNullOrWhiteSpace(deliveryId))
            return (false, "missing_delivery_id");

        var nowSeconds = (nowUtc ?? DateTimeOffset.UtcNow).ToUnixTimeSeconds();
        if (Math.Abs(nowSeconds - timestampUnixSeconds) > maxSkewSeconds)
            return (false, "timestamp_replay_window_exceeded");

        if (string.IsNullOrWhiteSpace(signature256Header) || !signature256Header.StartsWith("sha256=", StringComparison.Ordinal))
            return (false, "malformed_signature_header");

        var expected = ComputeSignatureHeader(webhookSecret, timestampUnixSeconds, rawBody);
        var expectedBytes = Encoding.UTF8.GetBytes(expected);
        var actualBytes = Encoding.UTF8.GetBytes(signature256Header);
        if (expectedBytes.Length != actualBytes.Length ||
            !CryptographicOperations.FixedTimeEquals(expectedBytes, actualBytes))
        {
            return (false, "signature_mismatch");
        }

        if (!seenDeliveryIds.Add(deliveryId))
            return (false, "duplicate_delivery_id");

        return (true, "ok");
    }
}
