// SPDX-License-Identifier: MIT
// Copyright 2026 Godha / Innvt contributors.

using Godha.Core.Domain;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;

namespace Godha.UI.Controls;

/// <summary>
/// High-precision vector ISSF 10m Air Rifle/Pistol concentric decimal target plot control
/// (matching Figma D04/T01). Renders exact concentric rings, MPI R50 dispersion ring, historical
/// pellet holes in Reticle Slate + Kinetic Volt (10.5+), and the latest shot in Target Crimson crosshair.
/// </summary>
public sealed class IssfTargetPlotControl : Control
{
    public static readonly StyledProperty<IReadOnlyList<ScoreLedgerEvent>?> ShotsProperty =
        AvaloniaProperty.Register<IssfTargetPlotControl, IReadOnlyList<ScoreLedgerEvent>?>(nameof(Shots));

    public static readonly StyledProperty<bool> IsLightSurfaceProperty =
        AvaloniaProperty.Register<IssfTargetPlotControl, bool>(nameof(IsLightSurface), false);

    public IReadOnlyList<ScoreLedgerEvent>? Shots
    {
        get => GetValue(ShotsProperty);
        set => SetValue(ShotsProperty, value);
    }

    public bool IsLightSurface
    {
        get => GetValue(IsLightSurfaceProperty);
        set => SetValue(IsLightSurfaceProperty, value);
    }

    static IssfTargetPlotControl()
    {
        AffectsRender<IssfTargetPlotControl>(ShotsProperty, IsLightSurfaceProperty);
    }

    public override void Render(DrawingContext context)
    {
        base.Render(context);
        var w = Bounds.Width;
        var h = Bounds.Height;
        if (w <= 20 || h <= 20)
            return;

        var side = Math.Min(w, h);
        var cx = w / 2d;
        var cy = h / 2d;
        var maxR = (side / 2d) - 12d;

        var isLight = IsLightSurface;
        var bgBrush = new SolidColorBrush(Color.Parse(isLight ? "#F1F5F9" : "#0D1217"));
        var borderPen = new Pen(new SolidColorBrush(Color.Parse(isLight ? "#220F172A" : "#1CFFFFFF")), 1);
        var slateColor = Color.Parse(isLight ? "#334155" : "#94A3B8");
        var voltColor = Color.Parse(isLight ? "#4A6B00" : "#C4F135");
        var crimsonColor = Color.Parse(isLight ? "#C2351A" : "#FF5C39");
        var emeraldColor = Color.Parse(isLight ? "#047857" : "#34D399");

        context.DrawRectangle(bgBrush, borderPen, new Rect(0, 0, w, h), 14, 14);

        // Crosshair axes
        var axisPen = new Pen(new SolidColorBrush(Color.FromArgb(46, slateColor.R, slateColor.G, slateColor.B)), 1, DashStyle.Dash);
        context.DrawLine(axisPen, new Point(cx, cy - maxR), new Point(cx, cy + maxR));
        context.DrawLine(axisPen, new Point(cx - maxR, cy), new Point(cx + maxR, cy));

        // Concentric ISSF rings (4x zoom rings 5..10 + inner-ten X)
        double[] ringFractions = [0.95, 0.77, 0.59, 0.41, 0.23, 0.085];
        for (var i = 0; i < ringFractions.Length; i++)
        {
            var r = maxR * ringFractions[i];
            var isInner = i >= 3;
            var col = isInner ? voltColor : slateColor;
            var alpha = (byte)(isInner ? (120 + (i - 3) * 45) : (72 + i * 18));
            var fill = i == 4
                ? new SolidColorBrush(Color.FromArgb(isLight ? (byte)20 : (byte)32, voltColor.R, voltColor.G, voltColor.B))
                : null;
            var pen = new Pen(new SolidColorBrush(Color.FromArgb(alpha, col.R, col.G, col.B)), isInner ? 1.5 : 1.1);
            context.DrawEllipse(fill, pen, new Point(cx, cy), r, r);
        }

        // Center 10.9 dot
        context.DrawEllipse(new SolidColorBrush(voltColor), null, new Point(cx, cy), 2.5, 2.5);

        // R50 dispersion dashed circle
        var r50Pen = new Pen(new SolidColorBrush(Color.FromArgb(180, emeraldColor.R, emeraldColor.G, emeraldColor.B)), 1.4, DashStyle.Dash);
        context.DrawEllipse(null, r50Pen, new Point(cx + 3, cy - 2), maxR * 0.16, maxR * 0.16);

        // Plot recent shots (last 10 shots)
        var list = Shots;
        if (list is null || list.Count == 0)
            return;

        var recent = list.Skip(Math.Max(0, list.Count - 10)).ToList();
        var scalePxPerUm = maxR / 2800d; // 4x zoom scale mapping +/-2.8mm to plot radius
        var pelletR = Math.Clamp(side * 0.019, 4.5, 7.5);

        for (var i = 0; i < recent.Count; i++)
        {
            var shot = recent[i];
            var sx = Math.Clamp(cx + shot.XMicrometers * scalePxPerUm, cx - maxR + 8, cx + maxR - 8);
            var sy = Math.Clamp(cy - shot.YMicrometers * scalePxPerUm, cy - maxR + 8, cy + maxR - 8);
            var isLatest = i == recent.Count - 1;

            if (isLatest)
            {
                var haloBrush = new SolidColorBrush(Color.FromArgb(72, crimsonColor.R, crimsonColor.G, crimsonColor.B));
                var crimsonPen = new Pen(new SolidColorBrush(crimsonColor), 2);
                context.DrawEllipse(haloBrush, crimsonPen, new Point(sx, sy), pelletR + 4.5, pelletR + 4.5);
                context.DrawEllipse(new SolidColorBrush(crimsonColor), null, new Point(sx, sy), pelletR * 0.72, pelletR * 0.72);
                var crossPen = new Pen(new SolidColorBrush(crimsonColor), 1.5);
                context.DrawLine(crossPen, new Point(sx - 15, sy), new Point(sx + 15, sy));
                context.DrawLine(crossPen, new Point(sx, sy - 15), new Point(sx, sy + 15));
            }
            else
            {
                var isHigh = shot.ScoreTenths >= 105;
                var fillCol = isHigh ? voltColor : slateColor;
                var fill = new SolidColorBrush(Color.FromArgb(isHigh ? (byte)205 : (byte)145, fillCol.R, fillCol.G, fillCol.B));
                var stroke = new Pen(new SolidColorBrush(Color.Parse(isHigh ? "#0D1202" : "#F4F6F8")), 1.1);
                context.DrawEllipse(fill, stroke, new Point(sx, sy), pelletR, pelletR);
            }
        }
    }
}
