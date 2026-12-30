// SPDX-License-Identifier: MIT
// Copyright 2026 Godha / Innvt contributors.

using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;

namespace Godha.UI.Controls;

/// <summary>
/// Deterministic vector 28-day ACWR workload corridor chart (0.80-1.30 optimal emerald band,
/// &gt; 1.50 Target Crimson overload line, Kinetic Volt workload curve).
/// </summary>
public sealed class AcwrTelemetryChartControl : Control
{
    private static readonly double[] BaselineCurve = [0.88, 0.94, 1.01, 0.97, 1.09, 1.18, 1.26, 1.14, 1.06, 1.09];

    public static readonly StyledProperty<bool> IsLightSurfaceProperty =
        AvaloniaProperty.Register<AcwrTelemetryChartControl, bool>(nameof(IsLightSurface), false);

    public static readonly StyledProperty<double> CurrentAcwrRatioProperty =
        AvaloniaProperty.Register<AcwrTelemetryChartControl, double>(nameof(CurrentAcwrRatio), 1.08);

    public bool IsLightSurface
    {
        get => GetValue(IsLightSurfaceProperty);
        set => SetValue(IsLightSurfaceProperty, value);
    }

    public double CurrentAcwrRatio
    {
        get => GetValue(CurrentAcwrRatioProperty);
        set => SetValue(CurrentAcwrRatioProperty, value);
    }

    static AcwrTelemetryChartControl()
    {
        AffectsRender<AcwrTelemetryChartControl>(IsLightSurfaceProperty, CurrentAcwrRatioProperty);
    }

    public override void Render(DrawingContext context)
    {
        base.Render(context);
        var w = Bounds.Width;
        var h = Bounds.Height;
        if (w <= 40 || h <= 30)
            return;

        var isLight = IsLightSurface;
        var bg = new SolidColorBrush(Color.Parse(isLight ? "#F1F5F9" : "#0D1217"));
        var border = new Pen(new SolidColorBrush(Color.Parse(isLight ? "#1F0F172A" : "#18FFFFFF")), 1);
        var volt = Color.Parse(isLight ? "#4A6B00" : "#C4F135");
        var warning = Color.Parse(isLight ? "#B45309" : "#FBBF24");
        var crimson = Color.Parse(isLight ? "#C2351A" : "#FF5C39");
        var emerald = Color.Parse(isLight ? "#047857" : "#34D399");

        context.DrawRectangle(bg, border, new Rect(0, 0, w, h), 10, 10);

        var pad = 12d;
        var plotW = w - pad * 2;
        var plotH = h - pad * 2;

        // Overload zone (> 1.50, top 24%)
        context.DrawRectangle(
            new SolidColorBrush(Color.FromArgb(26, crimson.R, crimson.G, crimson.B)),
            null,
            new Rect(pad, pad, plotW, plotH * 0.24));
        var cutY = pad + plotH * 0.24;
        context.DrawLine(
            new Pen(new SolidColorBrush(Color.FromArgb(145, crimson.R, crimson.G, crimson.B)), 1.2, DashStyle.Dash),
            new Point(pad, cutY),
            new Point(w - pad, cutY));

        // Optimal zone (0.80 - 1.30)
        context.DrawRectangle(
            new SolidColorBrush(Color.FromArgb(28, emerald.R, emerald.G, emerald.B)),
            null,
            new Rect(pad, pad + plotH * 0.34, plotW, plotH * 0.42));

        var current = double.IsFinite(CurrentAcwrRatio) ? Math.Clamp(CurrentAcwrRatio, 0.40, 2.00) : 1.08;
        var totalPoints = BaselineCurve.Length + 1;
        var curvePen = new Pen(new SolidColorBrush(volt), 2.4, lineCap: PenLineCap.Round, lineJoin: PenLineJoin.Round);
        Point? prev = null;

        for (var i = 0; i < totalPoints; i++)
        {
            var val = i < BaselineCurve.Length ? BaselineCurve[i] : current;
            var x = pad + (plotW * i / (totalPoints - 1));
            var normalized = Math.Clamp((val - 0.5) / 1.3, 0.05, 0.95);
            var y = pad + plotH * (1d - normalized);
            var pt = new Point(x, y);
            if (prev is { } p)
                context.DrawLine(curvePen, p, pt);
            prev = pt;
        }

        if (prev is { } last)
        {
            var dotColor = current > 1.50 ? crimson : current > 1.30 ? warning : volt;
            context.DrawEllipse(
                new SolidColorBrush(dotColor),
                new Pen(new SolidColorBrush(Color.Parse(isLight ? "#FFFFFF" : "#0D1202")), 1.5),
                last,
                4.8,
                4.8);
        }
    }
}
