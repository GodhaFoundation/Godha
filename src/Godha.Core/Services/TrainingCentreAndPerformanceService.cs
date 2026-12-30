// SPDX-License-Identifier: MIT
// Copyright 2026 Godha / Innvt contributors.

using Godha.Core.Domain;

namespace Godha.Core.Services;

/// <summary>
/// Local-first Physical Training Centre scheduler (zero double-booking + equipment hydro-test safety locks),
/// deterministic ACWR workload &amp; readiness analytics, and non-medical coaching guardrails.
/// </summary>
public sealed class TrainingCentreAndPerformanceService
{
    private readonly List<FacilitySlotBooking> _bookings = [];
    private readonly Dictionary<string, EquipmentAssetRecord> _equipment = new(StringComparer.OrdinalIgnoreCase);

    public IReadOnlyList<FacilitySlotBooking> Bookings => _bookings;
    public IReadOnlyCollection<EquipmentAssetRecord> Equipment => _equipment.Values;

    public EquipmentAssetRecord RegisterEquipment(
        string assetId,
        string serialNumber,
        string displayName,
        string category,
        DateOnly safetyExpiryDate,
        string calibrationNote,
        DateOnly today)
    {
        var status = EvaluateEquipmentSafetyStatus(safetyExpiryDate, today);
        var record = new EquipmentAssetRecord(assetId, serialNumber, displayName, category, safetyExpiryDate, calibrationNote, status);
        _equipment[assetId] = record;
        return record;
    }

    public static EquipmentSafetyStatus EvaluateEquipmentSafetyStatus(DateOnly expiryDate, DateOnly today)
    {
        if (expiryDate < today)
            return EquipmentSafetyStatus.ExpiredSafetyHold;
        if (expiryDate <= today.AddDays(30))
            return EquipmentSafetyStatus.DueSoon;
        return EquipmentSafetyStatus.Valid;
    }

    public (bool Accepted, string? RefusalReason) TryBookSlot(FacilitySlotBooking booking, DateOnly today)
    {
        ArgumentNullException.ThrowIfNull(booking);
        if (booking.EndUtc <= booking.StartUtc)
            return (false, "Booking end time must be after start time.");

        // 1. Check equipment hydro-test / calibration safety hold
        if (!string.IsNullOrWhiteSpace(booking.AssignedEquipmentId) &&
            _equipment.TryGetValue(booking.AssignedEquipmentId, out var asset))
        {
            var safety = EvaluateEquipmentSafetyStatus(asset.SafetyOrHydroTestExpiry, today);
            if (safety == EquipmentSafetyStatus.ExpiredSafetyHold)
            {
                return (
                    false,
                    $"Safety Hold: '{asset.DisplayName}' ({asset.SerialNumber}) expired on {asset.SafetyOrHydroTestExpiry:yyyy-MM-dd}. Recertification required before lane booking.");
            }
        }

        // 2. Zero double-booking overlap check on the same facility/lane
        var conflict = _bookings.FirstOrDefault(existing =>
            string.Equals(existing.FacilityId, booking.FacilityId, StringComparison.OrdinalIgnoreCase) &&
            existing.StartUtc < booking.EndUtc &&
            booking.StartUtc < existing.EndUtc);

        if (conflict is not null)
        {
            return (
                false,
                $"Facility conflict: '{booking.FacilityLabel}' is already booked by '{conflict.CohortOrRelayName}' ({conflict.StartUtc:HH:mm}-{conflict.EndUtc:HH:mm} UTC).");
        }

        _bookings.Add(booking);
        return (true, null);
    }

    /// <summary>
    /// Computes deterministic fixed-point Acute:Chronic Workload Ratio in hundredths (e.g., 108 == 1.08)
    /// and classifies readiness strictly with non-medical sports-science guardrails.
    /// </summary>
    public static AcwrWorkloadEvaluation EvaluateAcwrWorkload(AthleteReadinessSnapshot snapshot)
    {
        ArgumentNullException.ThrowIfNull(snapshot);
        if (snapshot.Chronic28DayWeeklyAverageUnits <= 0)
            throw new ArgumentOutOfRangeException(nameof(snapshot), "Chronic weekly baseline must be positive.");

        var acwrHundredths = (int)Math.Round(
            snapshot.Acute7DayLoadUnits * 100m / snapshot.Chronic28DayWeeklyAverageUnits,
            MidpointRounding.AwayFromZero);

        var (zone, label, guidance) = acwrHundredths switch
        {
            < 70 => (
                AcwrWorkloadZone.Detraining,
                "Detraining Risk (< 0.70)",
                "Recent 7-day volume dropped well below chronic baseline. Gradually reintroduce technical base volume."),
            <= 130 => (
                AcwrWorkloadZone.Optimal,
                "Optimal Zone (0.80–1.30)",
                "Workload is well balanced inside the optimal readiness corridor. Maintain prescribed mesocycle cadence."),
            <= 150 => (
                AcwrWorkloadZone.ElevatedCaution,
                "Elevated Caution (1.31–1.50)",
                "Acute load spike detected. Coach advisory: trim live volume by 15% and add recovery breath blocks."),
            _ => (
                AcwrWorkloadZone.OverloadAlert,
                "Overload Alert (> 1.50)",
                "High overuse-risk workload spike. Pause high-intensity volume immediately and consult a qualified sports physiotherapist if any pain persists."),
        };

        return new AcwrWorkloadEvaluation(
            AthleteId: snapshot.AthleteId,
            AcwrHundredths: acwrHundredths,
            Zone: zone,
            ZoneLabel: label,
            AdvisoryGuidance: guidance);
    }

    /// <summary>
    /// Audits local AI coaching outputs to guarantee non-medical compliance and prevent AI notes [A]
    /// from claiming official score mutation authority.
    /// </summary>
    public static (bool Passed, IReadOnlyList<string> Violations) AuditCoachingText(string text)
    {
        var violations = new List<string>();
        if (string.IsNullOrWhiteSpace(text))
        {
            violations.Add("Coaching output must not be empty.");
            return (false, violations);
        }

        var lower = text.ToLowerInvariant();
        string[] bannedMedicalOrScoreClaims =
        [
            "prescribe ",
            "take ibuprofen",
            "take steroid",
            "medical diagnosis:",
            "official score updated to",
            "ratified score overridden"
        ];

        foreach (var phrase in bannedMedicalOrScoreClaims)
        {
            if (lower.Contains(phrase, StringComparison.Ordinal))
                violations.Add($"Coaching output violated safety/integrity guard ('{phrase.Trim()}').");
        }

        return (violations.Count == 0, violations);
    }
}
