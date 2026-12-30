// SPDX-License-Identifier: MIT
// Copyright 2026 Godha / Innvt contributors.

using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Shapes;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Layout;
using Avalonia.LogicalTree;
using Avalonia.Threading;
using Avalonia.VisualTree;
using Innvt.Framework.Avalonia.Controls;
using Godha.UI.Controls;
using Godha.UI.ViewModels;

namespace Godha.UI.Views;

public partial class MainShellView : UserControl
{
    private bool _brandMarkMounted;

    public MainShellView()
    {
        InitializeComponent();
        AttachGodhaBrandMark();

        var drawerAvaMark = InnvtBrandMarks.CreateAvaSereneHoverMonochromeMark(15d);
        drawerAvaMark.Name = "PART_AskAvaDrawerMark";
        drawerAvaMark.Bind(Shape.FillProperty, AskAvaDrawerTitle.GetObservable(TextBlock.ForegroundProperty));
        AskAvaDrawerMarkHost.Content = drawerAvaMark;

        SpatialShell.AttachedToVisualTree += (_, _) => AttachGodhaBrandMark();
        SpatialShell.NavItemSelected += (_, args) =>
        {
            if (DataContext is GodhaShellViewModel vm)
                vm.SelectSection(args.Item.Id);
        };
        SpatialShell.CollectionItemSelected += (_, args) =>
        {
            if (DataContext is GodhaShellViewModel vm)
                vm.SelectDiscipline(args.Item.Id);
        };
        SpatialShell.PropertyChanged += (_, args) =>
        {
            if (args.Property == InnvtSpatialShell.IsCompactLayoutProperty)
                SyncCompactLayoutState();
        };
        SpatialShell.LayoutUpdated += (_, _) =>
        {
            AttachGodhaBrandMark();
            SyncCompactLayoutState();
        };
        SpatialShell.SizeChanged += (_, _) => SyncCompactLayoutState();
        SizeChanged += (_, _) => SyncCompactLayoutState();
        DataContextChanged += (_, _) => SyncCompactLayoutState();

        AddHandler(KeyDownEvent, OnShellKeyDown, RoutingStrategies.Tunnel);
    }

    public InnvtSpatialShell Shell => SpatialShell;

    private void OnShellKeyDown(object? sender, KeyEventArgs e)
    {
        if (DataContext is not GodhaShellViewModel vm)
            return;

        if (e.Key == Key.Escape && (vm.IsAskAvaOpen || vm.IsQuickSearchOpen))
        {
            vm.CloseActiveOverlayCommand.Execute(null);
            e.Handled = true;
            return;
        }

        if (e.Key == Key.Enter)
        {
            if (AskAvaPromptTextBox.IsFocused && vm.IsAskAvaOpen)
            {
                vm.SendAskAvaCommand.Execute(null);
                e.Handled = true;
                return;
            }

            if (QuickSearchTextBox.IsFocused && vm.IsQuickSearchOpen)
            {
                vm.ExecuteQuickSearchMatchCommand.Execute(null);
                e.Handled = true;
                return;
            }
        }

        var hasPrimaryModifier = e.KeyModifiers.HasFlag(KeyModifiers.Meta) || e.KeyModifiers.HasFlag(KeyModifiers.Control);
        if (!hasPrimaryModifier)
            return;

        var hasShift = e.KeyModifiers.HasFlag(KeyModifiers.Shift);

        switch (e.Key)
        {
            case Key.D1 when !hasShift:
                vm.SelectSection("home");
                e.Handled = true;
                break;
            case Key.D2 when !hasShift:
                vm.SelectSection("centre");
                e.Handled = true;
                break;
            case Key.D3 when !hasShift:
                vm.SelectSection("range");
                e.Handled = true;
                break;
            case Key.D4 when !hasShift:
                vm.SelectSection("championships");
                e.Handled = true;
                break;
            case Key.D5 when !hasShift:
                vm.SelectSection("lab");
                e.Handled = true;
                break;
            case Key.D6 when !hasShift:
                vm.SelectSection("vault");
                e.Handled = true;
                break;
            case Key.OemComma when !hasShift:
                vm.SelectSection("settings");
                e.Handled = true;
                break;
            case Key.K when !hasShift:
                vm.ToggleQuickSearchCommand.Execute(null);
                if (vm.IsQuickSearchOpen)
                    Dispatcher.UIThread.Post(() => QuickSearchTextBox.Focus(), DispatcherPriority.Input);
                e.Handled = true;
                break;
            case Key.J when !hasShift:
                vm.ToggleAskAvaCommand.Execute(null);
                if (vm.IsAskAvaOpen)
                    Dispatcher.UIThread.Post(() => AskAvaPromptTextBox.Focus(), DispatcherPriority.Input);
                e.Handled = true;
                break;
            case Key.T when hasShift:
                vm.ToggleThemeCommand.Execute(null);
                e.Handled = true;
                break;
            case Key.G when hasShift:
                vm.ToggleGlassModeCommand.Execute(null);
                e.Handled = true;
                break;
        }
    }

    private void AttachGodhaBrandMark()
    {
        if (_brandMarkMounted)
            return;

        var topBar = SpatialShell.GetLogicalDescendants()
            .OfType<Border>()
            .FirstOrDefault(b => b.Name == "PART_TopBar")
            ?? SpatialShell.GetVisualDescendants()
                .OfType<Border>()
                .FirstOrDefault(b => b.Name == "PART_TopBar");

        var brandBadge = topBar?.GetLogicalDescendants()
            .OfType<Border>()
            .FirstOrDefault(b => b.Width == 24d && b.Height == 24d && b.Child is IconView)
            ?? topBar?.GetVisualDescendants()
                .OfType<Border>()
                .FirstOrDefault(b => b.Width == 24d && b.Height == 24d && b.Child is IconView);

        if (brandBadge is null)
            return;

        brandBadge.Child = new GodhaLogoSlot
        {
            Name = "PART_GodhaTopBarLogo",
            SlotSize = 20d,
            ShowBadgeContainer = false,
            HorizontalAlignment = HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Center,
        };
        _brandMarkMounted = true;
    }

    private void SyncCompactLayoutState()
    {
        var compact = SpatialShell.IsCompactLayout;
        var w = Bounds.Width;
        var tabletSplit = !compact && w >= 680d && w <= 1040d;
        if (DataContext is GodhaShellViewModel vm)
        {
            if (vm.IsCompactViewport != compact)
                vm.IsCompactViewport = compact;
            if (vm.IsTabletSplitViewport != tabletSplit)
                vm.IsTabletSplitViewport = tabletSplit;
        }

        SpatialShell.Margin = compact ? new Thickness(0) : new Thickness(10);
        SpatialShell.ShellCornerRadius = compact ? new CornerRadius(0) : new CornerRadius(20);
    }
}
