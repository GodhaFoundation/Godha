// SPDX-License-Identifier: MIT
// Copyright 2026 Godha / Innvt contributors.

using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Shapes;
using Avalonia.Layout;
using Avalonia.Media;

namespace Godha.UI.Controls;

/// <summary>
/// Reusable 24x24 (r=8) Concentric Arena-Reticle Logo Slot mirroring Figma master component 3:2.
/// Enables a single atomic asset swap once Human delivers final custom Logo/Godha.svg.
/// </summary>
public sealed class GodhaLogoSlot : ContentControl
{
    public static readonly StyledProperty<double> SlotSizeProperty =
        AvaloniaProperty.Register<GodhaLogoSlot, double>(nameof(SlotSize), 24d);

    public static readonly StyledProperty<bool> ShowBadgeContainerProperty =
        AvaloniaProperty.Register<GodhaLogoSlot, bool>(nameof(ShowBadgeContainer), true);

    public double SlotSize
    {
        get => GetValue(SlotSizeProperty);
        set => SetValue(SlotSizeProperty, value);
    }

    public bool ShowBadgeContainer
    {
        get => GetValue(ShowBadgeContainerProperty);
        set => SetValue(ShowBadgeContainerProperty, value);
    }

    public GodhaLogoSlot()
    {
        RebuildVisual();
    }

    protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
    {
        base.OnPropertyChanged(change);
        if (change.Property == SlotSizeProperty || change.Property == ShowBadgeContainerProperty)
            RebuildVisual();
    }

    private void RebuildVisual()
    {
        var iconDim = ShowBadgeContainer ? Math.Max(14d, SlotSize - 6d) : SlotSize;
        var canvas = new Canvas { Width = 24, Height = 24 };

        var outerRing = new Ellipse { Width = 17, Height = 17, StrokeThickness = 1.2, Opacity = 0.55 };
        Canvas.SetLeft(outerRing, 3.5);
        Canvas.SetTop(outerRing, 3.5);
        outerRing.Bind(Shape.StrokeProperty, this.GetResourceObservable("InnvtBrandSecondaryBrush"));

        var voltRing = new Ellipse { Width = 10.6, Height = 10.6, StrokeThickness = 1.6 };
        Canvas.SetLeft(voltRing, 6.7);
        Canvas.SetTop(voltRing, 6.7);
        voltRing.Bind(Shape.StrokeProperty, this.GetResourceObservable("InnvtAccentBrush"));

        var apex = new Polyline
        {
            Points = [new Point(7.8, 16.5), new Point(12, 6.2), new Point(16.2, 16.5)],
            StrokeThickness = 1.6,
            StrokeLineCap = PenLineCap.Round,
            StrokeJoin = PenLineJoin.Round,
        };
        apex.Bind(Shape.StrokeProperty, this.GetResourceObservable("InnvtTextBrush"));

        var centerPin = new Ellipse { Width = 3.4, Height = 3.4 };
        Canvas.SetLeft(centerPin, 10.3);
        Canvas.SetTop(centerPin, 10.3);
        centerPin.Bind(Shape.FillProperty, this.GetResourceObservable("InnvtBrandReticleBrush"));

        canvas.Children.Add(outerRing);
        canvas.Children.Add(voltRing);
        canvas.Children.Add(apex);
        canvas.Children.Add(centerPin);

        var viewbox = new Viewbox
        {
            Width = iconDim,
            Height = iconDim,
            Child = canvas,
            HorizontalAlignment = HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Center,
        };

        if (!ShowBadgeContainer)
        {
            Content = viewbox;
            return;
        }

        var badge = new Border
        {
            Width = SlotSize,
            Height = SlotSize,
            CornerRadius = new CornerRadius(Math.Min(10d, SlotSize / 3d)),
            BorderThickness = new Thickness(1),
            Child = viewbox,
        };
        badge.Bind(Border.BackgroundProperty, this.GetResourceObservable("InnvtAccentSoftBrush"));
        badge.Bind(Border.BorderBrushProperty, this.GetResourceObservable("InnvtAccentBorderBrush"));
        Content = badge;
    }
}
