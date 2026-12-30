// SPDX-License-Identifier: MIT
// Copyright 2026 Godha / Innvt contributors.

using Innvt.Framework.Abstractions.Presentation;
using Innvt.Framework.Core.Presentation;

namespace Godha.UI.Tokens;

/// <summary>
/// Canonical Kinetic Championship Volt &amp; Stadium Carbon Glassmorphism token registry and Figma bridge
/// linking Godha's Figma file (urvyd0YL71MeV7EOUSiXiJ) to Innvt Framework's
/// <c>brands.godha</c> overlay in <c>design/tokens.json</c> and <c>GodhaBrandTokens.axaml</c>.
/// </summary>
public static class GodhaDesignTokenBridge
{
    public const string ProductName = "Godha";
    public const string Tagline = "Achieve beyond your imagination.";
    public const string ApplicationId = "com.godha.app";
    public const string SnapName = "godha";
    public const string FigmaFileKey = "urvyd0YL71MeV7EOUSiXiJ";
    public const string FigmaSemanticCollectionId = "VariableCollectionId:2:9";

    // Locked Kinetic Championship Volt & Stadium Carbon Glassmorphism Palette (2026-12-28)
    public const string DarkVoltHex = "#C4F135";
    public const string DarkVoltHighlightHex = "#D9F96B";
    public const string DarkOnAccentHex = "#0D1202";
    public const string DarkReticleSlateHex = "#94A3B8";
    public const string DarkTargetCrimsonHex = "#FF5C39";
    public const string DarkCanvasHex = "#0B0E11";

    public const string LightVoltHex = "#4A6B00";
    public const string LightVoltHoverHex = "#3B5600";
    public const string LightOnAccentHex = "#FFFFFF";
    public const string LightReticleSlateHex = "#334155";
    public const string LightTargetCrimsonHex = "#C2351A";
    public const string LightCanvasHex = "#F7F9FA";

    public static DesignBrandOverlayProfile CreateWcagBrandOverlayProfile() => new(
        SchemaVersion: 1,
        PaletteMode: DesignTokenBrandOverlayEvaluator.BrandOverlayModeV1,
        Accent: new DesignBrandColorPair(LightVoltHex, DarkVoltHex),
        OnAccent: new DesignBrandColorPair(LightOnAccentHex, DarkOnAccentHex),
        Name: ProductName,
        Description: "Godha Kinetic Championship Volt & Stadium Carbon Glassmorphism: Volt Accent + Precision Reticle Slate + Target Crimson.");

    public static DesignBrandOverlayEvaluationResult EvaluateWcagOverlay() =>
        DesignTokenBrandOverlayEvaluator.EvaluateBrandOverlay(CreateWcagBrandOverlayProfile());

    public static DesignFigmaBridgeValidationResult ValidateFigmaBridge(
        IReadOnlySet<string> canonicalColorRoles,
        string expectedTokenSourceSha256)
    {
        var entries = new DesignFigmaVariableBridgeEntry[]
        {
            new("Accent", FigmaSemanticCollectionId, $"{FigmaFileKey}:brand/volt:light", "Light", expectedTokenSourceSha256, DesignFeatureReviewTag.Pending),
            new("Accent", FigmaSemanticCollectionId, $"{FigmaFileKey}:brand/volt:dark", "Dark", expectedTokenSourceSha256, DesignFeatureReviewTag.Pending),
            new("OnAccent", FigmaSemanticCollectionId, $"{FigmaFileKey}:brand/on-accent:light", "Light", expectedTokenSourceSha256, DesignFeatureReviewTag.Pending),
            new("OnAccent", FigmaSemanticCollectionId, $"{FigmaFileKey}:brand/on-accent:dark", "Dark", expectedTokenSourceSha256, DesignFeatureReviewTag.Pending),
        };
        return DesignTokenBrandOverlayEvaluator.ValidateFigmaVariableBridge(entries, canonicalColorRoles, expectedTokenSourceSha256);
    }
}
