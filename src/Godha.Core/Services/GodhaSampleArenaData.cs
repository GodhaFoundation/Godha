// SPDX-License-Identifier: MIT
// Copyright 2026 Godha / Innvt contributors.

using System.Collections.Immutable;
using Godha.Core.Domain;

namespace Godha.Core.Services;

/// <summary>
/// Realistic offline sample dataset matching Godha's Phase 1 Figma screens (D01–D07, M01–M02, T01, S01–S02).
/// </summary>
public static class GodhaSampleArenaData
{
    public const string SampleMatchId = "state-68th-ar60-2026";
    public const string SampleChampionshipName = "68th State Precision Shooting Championship";
    public const string SampleVenue = "Kozhikode Precision Range · Kerala";

    public static EscoresChampionshipEngine CreateSampleLiveChampionshipEngine(SportRulePack issfPack)
    {
        var engine = new EscoresChampionshipEngine(issfPack);
        var baseTime = new DateTimeOffset(2026, 12, 28, 9, 0, 0, TimeSpan.Zero);

        // Ananya Nair (Lane 04): 60-shot qualification totaling 631.4 (48x), finishing with Shot #60: 10.9 X
        int[] ananyaSeries6 = [105, 107, 103, 106, 104, 108, 102, 105, 104, 109]; // 105.3 (9x)
        int[] ananyaSeriesTargets = [1054, 1051, 1048, 1056, 1052, 1053]; // Sum = 6314 (631.4)
        var seq = 1;
        for (var s = 0; s < 6; s++)
        {
            var rem = ananyaSeriesTargets[s];
            for (var i = 0; i < 10; i++)
            {
                int val;
                if (s == 5)
                {
                    val = ananyaSeries6[i];
                }
                else
                {
                    val = i == 9 ? rem : (rem / (10 - i));
                    rem -= val;
                }
                var isX = val >= 103 || (s == 5 && val >= 102 && i != 6);
                var dx = (s == 5 && i == 9) ? 120 : ((i - 4) * 95);
                var dy = (s == 5 && i == 9) ? -90 : ((s - 2) * 80);
                engine.AppendShot(
                    matchId: SampleMatchId,
                    relayId: "R1",
                    laneNumber: 4,
                    athleteId: "KER-1042",
                    sequenceNumber: seq++,
                    scoreTenths: val,
                    isInnerTen: isX,
                    xMicrometers: dx,
                    yMicrometers: dy,
                    sourceKind: ScoreEventSourceKind.ElectronicTarget,
                    actorId: "EST-L04",
                    recordedAtUtc: baseTime.AddSeconds(seq * 45));
            }
        }

        // Neha Sharma (Lane 05): 630.2 (45x)
        for (var q = 1; q <= 60; q++)
        {
            var val = q <= 2 ? 106 : 105; // 2*106 + 58*105 = 212 + 6090 = 6302 (630.2)
            engine.AppendShot(
                SampleMatchId, "R1", 5, "CHD-2018", q, val, q <= 45, 180, -140,
                ScoreEventSourceKind.ElectronicTarget, "EST-L05", recordedAtUtc: baseTime.AddSeconds(q * 44));
        }

        // Diya Menon (Lane 02): 629.1 (43x)
        for (var q = 1; q <= 60; q++)
        {
            var val = q <= 51 ? 105 : 104; // 51*105 + 9*104 = 5355 + 936 = 6291 (629.1)
            engine.AppendShot(
                SampleMatchId, "R1", 2, "KER-1019", q, val, q <= 43, -210, 160,
                ScoreEventSourceKind.ElectronicTarget, "EST-L02", recordedAtUtc: baseTime.AddSeconds(q * 46));
        }

        // Riya Patel (Lane 06): 628.9 (41x) — Protest #P-04 on shot 18
        ScoreLedgerEvent? riyaShot18 = null;
        for (var q = 1; q <= 60; q++)
        {
            var val = q <= 49 ? 105 : 104; // 49*105 + 11*104 = 5145 + 1144 = 6289 (628.9)
            var ev = engine.AppendShot(
                SampleMatchId, "R1", 6, "GUJ-3011", q, val, q <= 41, 1080, 420,
                ScoreEventSourceKind.ElectronicTarget, "EST-L06", recordedAtUtc: baseTime.AddSeconds(q * 47));
            if (q == 18) riyaShot18 = ev;
        }

        if (riyaShot18 is not null)
        {
            engine.OpenProtest(
                protestId: "P-04",
                matchId: SampleMatchId,
                athleteId: "GUJ-3011",
                laneNumber: 6,
                contestedEventId: riyaShot18.EventId,
                ruleClause: "ISSF 6.17.4",
                claimedSummary: "Claimed 10.6 inner gauge vs. EST registered 10.5 (dx +1.08mm, dy +0.42mm)",
                openedAtUtc: baseTime.AddMinutes(55));
        }

        return engine;
    }

    public static IReadOnlyDictionary<string, (string AthleteName, string CentreName)> SampleRoster() =>
        new Dictionary<string, (string, string)>(StringComparer.Ordinal)
        {
            ["KER-1042"] = ("Ananya Nair", "Kozhikode"),
            ["CHD-2018"] = ("Neha Sharma", "Chandigarh"),
            ["KER-1019"] = ("Diya Menon", "Kochi"),
            ["GUJ-3011"] = ("Riya Patel", "Ahmedabad"),
            ["KER-1088"] = ("Meera Thomas", "Thrissur"),
            ["KER-1102"] = ("Sana Fathima", "Malappuram"),
            ["TN-4012"] = ("Kavya S.", "Coimbatore"),
            ["KER-1129"] = ("Pooja Nair", "Kollam"),
        };

    public static IReadOnlyList<(string AthleteId, string AthleteName, string CentreName, ImmutableArray<int> ShotTenths)> SampleFinalsShot18() =>
    [
        ("KER-1042", "Ananya Nair", "Kozhikode", [105,105,106,105,105, 105,105,105,105,105, 105,106,105,105,106,105,105,109]),
        ("CHD-2018", "Neha Sharma", "Chandigarh", [105,105,105,104,105, 104,104,104,105,104, 105,105,104,105,105,104,105,106]),
        ("KER-1019", "Diya Menon", "Kochi", [104,104,104,105,104, 104,104,104,104,103, 105,104,105,104,105,105,104,105]),
        ("GUJ-3011", "Riya Patel", "Ahmedabad", [104,103,104,104,103, 104,104,104,104,104, 104,104,104,105,104,105,104,104]),
        ("KER-1088", "Meera Thomas", "Thrissur", [103,104,103,104,103, 103,103,104,103,103, 104,104,104,104,104,104,104,102]),
        ("KER-1102", "Sana Fathima", "Malappuram", [103,103,102,103,102, 103,103,103,102,103, 103,103,103,103,103,101]),
        ("TN-4012", "Kavya S.", "Coimbatore", [102,102,102,102,102, 102,102,102,102,101, 102,102,101,99]),
        ("KER-1129", "Pooja Nair", "Kollam", [101,101,101,101,100, 101,101,101,101,102, 101,98])
    ];

    public static IReadOnlyList<PeriodizationPhase> SampleMacrocyclePhases() =>
    [
        new("W1-4", "W1–W4 · Foundation", "Foundation", "Base Endurance & Dry-Fire", false, true),
        new("W5-9", "W5–W9 · Specific Build", "Specific Build", "600 Shots/Wk + Split Work", false, true),
        new("W10-13", "W10–W13 · Pre-Competition", "Pre-Competition", "Match Simulations & Finals", true, false),
        new("W14-16", "W14–W16 · Peak & Taper", "Peak & Taper", "68th Nationals Cut-In", false, false)
    ];

    public static IReadOnlyList<BiomechanicsCoachingCue> SampleCoachingCues() =>
    [
        new(
            "cue-1",
            "1. Late-String Composure (Shots 41–50)",
            "Practice vs. Finals comparison shows a +1.4mm 7-o'clock MPI shift after minute 45.",
            "Add a 90-second seated breath reset between Series 4 and Series 5.",
            GodhaTrustRing.CoachingOrProvisionalNote,
            "Qwen3.5-9B On-Device · Zero Cloud Video"),
        new(
            "cue-2",
            "2. Cheek-Piece & Head Alignment",
            "Local pose trace indicates +4.1° forward neck tension during rapid follow-through.",
            "Dry-fire 15 slow-hold reps focusing on neutral eye relief.",
            GodhaTrustRing.CoachingOrProvisionalNote,
            "Qwen3.5-9B On-Device · Zero Cloud Video"),
        new(
            "cue-3",
            "3. Non-Medical Recovery Guard",
            "ACWR 1.08 sits inside the optimal 0.80–1.30 corridor; sleep 8.1h & hydration 100%.",
            "Consult a qualified sports physiotherapist if any localized shoulder pain develops.",
            GodhaTrustRing.CoachingOrProvisionalNote,
            "Deterministic ACWR Engine · Non-Medical")
    ];

    public static CoachingAudioScript CreateSampleCoachingAudio(string languageCode) => languageCode switch
    {
        "ml-IN" => new CoachingAudioScript(
            "audio-ml-01", "Ananya Nair", "ml-IN", "മലയാളം",
            "സീരീസ് 4 കഴിഞ്ഞാൽ 90 സെക്കൻഡ് വിശ്രമിക്കൂ. 10m എയർ റൈഫിൾ സ്കോർ 631.4 (48x) മികച്ച നിലവാരത്തിലാണ്.",
            "02:15", "Svara-TTS · 134ms TTFT · Offline"),
        "hi-IN" => new CoachingAudioScript(
            "audio-hi-01", "Ananya Nair", "hi-IN", "हिन्दी",
            "सीरीज़ 4 के बाद 90 सेकंड का शांत श्वास विश्राम लें। आपका 631.4 (48x) स्कोर उत्कृष्ट स्थिरता दिखाता है।",
            "02:15", "Svara-TTS · 134ms TTFT · Offline"),
        "ur-IN" => new CoachingAudioScript(
            "audio-ur-01", "Ananya Nair", "ur-IN", "اردو",
            "سیریز 4 کے بعد 90 سیکنڈ کا پرسکون وقفہ لیں۔ آپ کا 631.4 (48x) اسکور بہترین تسلسل دکھاتا ہے۔",
            "02:15", "Svara-TTS · RTL · Offline"),
        _ => new CoachingAudioScript(
            "audio-en-01", "Ananya Nair", "en-IN", "English",
            "Take a 90-second seated breath reset after Series 4 to keep your natural point of aim locked through Shots 41 to 60. Ratified qualification 631.4 (48x).",
            "02:15", "Svara-TTS · 134ms TTFT · Offline")
    };
}
