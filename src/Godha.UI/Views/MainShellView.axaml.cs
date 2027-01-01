// SPDX-License-Identifier: MIT
// Copyright 2026 Godha / Innvt contributors.

using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Controls.Shapes;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Layout;
using Avalonia.LogicalTree;
using Avalonia.Media;
using Avalonia.Platform.Storage;
using Avalonia.Threading;
using Avalonia.VisualTree;
using Innvt.Framework.Abstractions.Onboarding;
using Innvt.Framework.Avalonia.Controls;
using Innvt.Framework.Avalonia.Controls.Onboarding;
using Innvt.Framework.Avalonia.Presentation;
using Godha.Core.Services;
using Godha.UI.Controls;
using Godha.UI.ViewModels;

namespace Godha.UI.Views;

public partial class MainShellView : UserControl
{
    private const double OverlayDragStripHeight = 44d;
    private bool _brandMarkMounted;

    public MainShellView() : this(isReducedMotion: false)
    {
    }

    public MainShellView(bool isReducedMotion)
    {
        InitializeComponent();

        // Wave 37 Headless Test Tip: set IsReducedMotion at construction time before first Show()/layout.
        if (isReducedMotion)
        {
            OnboardingHost.IsReducedMotion = true;
            WhatsNewOverlay.IsReducedMotion = true;
            SettingsTermsCard.IsReducedMotion = true;
        }

        AttachGodhaBrandMark();
        ConfigureStartupGateSurfaces();
        ConfigureDraggableSettingsOverlays();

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

    public InnvtStartupGateOverlayHost StartupGateHostControl => StartupGateHost;
    public InnvtStartupRecoveryHost StartupRecoveryHostControl => StartupRecoveryHost;
    public InnvtSpatialShell Shell => SpatialShell;
    public InnvtOnboardingFlowHost OnboardingFlowHost => OnboardingHost;
    public InnvtWhatsNewDialog WhatsNewDialogOverlay => WhatsNewOverlay;
    public InnvtBackupPreferenceStep SettingsBackupStep => SettingsBackupPreferenceStep;
    public Grid BackupSettingsOverlayHost => BackupSettingsOverlay;
    public Grid TermsSettingsOverlayHost => TermsSettingsOverlay;
    public InnvtExpandableAgreementCard SettingsTermsCardControl => SettingsTermsCard;

    private void ConfigureDraggableSettingsOverlays()
    {
        // Expose canonical 44px PART_WindowDragStrip (clearing 78px macOS traffic lights) and
        // empty-backdrop BeginMoveDrag on Settings Backup & Terms overlays matching Wave 37 chrome.
        BackupSettingsOverlay.Children.Insert(1, CreateOverlayWindowDragStrip());
        AttachEmptyBackdropDrag(BackupSettingsBackdrop);
        AttachEmptyBackdropDrag(BackupSettingsScroller);

        TermsSettingsOverlay.Children.Insert(1, CreateOverlayWindowDragStrip());
        AttachEmptyBackdropDrag(TermsSettingsBackdrop);
        AttachEmptyBackdropDrag(TermsSettingsScroller);

        SettingsFullTermsScrim.PointerPressed += (_, e) =>
        {
            if (e.GetCurrentPoint(SettingsFullTermsScrim).Properties.IsLeftButtonPressed
                && DataContext is GodhaShellViewModel vm)
            {
                e.Handled = true;
                vm.CloseSettingsFullTermsCommand.Execute(null);
            }
        };

        SettingsOpenFullTermsUrlButton.Click += async (_, _) =>
        {
            if (Uri.TryCreate(GodhaOnboardingContentCatalog.FullTermsUrl, UriKind.Absolute, out var uri)
                && TopLevel.GetTopLevel(this) is { } topLevel)
            {
                try
                {
                    await topLevel.Launcher.LaunchUriAsync(uri);
                }
                catch
                {
                    // Host OS launcher failure never throws out of modal UI.
                }
            }
        };
    }

    private static Border CreateOverlayWindowDragStrip()
    {
        var strip = new Border
        {
            Name = "PART_WindowDragStrip",
            Height = OverlayDragStripHeight,
            HorizontalAlignment = HorizontalAlignment.Stretch,
            VerticalAlignment = VerticalAlignment.Top,
            Margin = new Thickness(OperatingSystem.IsMacOS() ? InnvtWindowChrome.MacOsTrafficLightLeftInset : 0d, 0d, 0d, 0d),
            Background = Brushes.Transparent,
            IsHitTestVisible = true,
            ZIndex = 1,
        };
        strip.PointerPressed += static (sender, e) =>
        {
            if (sender is Visual visual)
                TryBeginWindowMoveDrag(visual, e);
        };
        return strip;
    }

    private static void AttachEmptyBackdropDrag(Control backdrop)
    {
        backdrop.PointerPressed += static (sender, e) =>
        {
            if (sender is Visual visual && !IsFromInteractiveDescendant(e.Source as Visual))
                TryBeginWindowMoveDrag(visual, e);
        };
    }

    private static void TryBeginWindowMoveDrag(Visual visual, PointerPressedEventArgs e)
    {
        if (!e.GetCurrentPoint(visual).Properties.IsLeftButtonPressed)
            return;

        if (TopLevel.GetTopLevel(visual) is Window window)
        {
            e.Handled = true;
            window.BeginMoveDrag(e);
        }
    }

    private static bool IsFromInteractiveDescendant(Visual? source)
    {
        for (var current = source; current is not null; current = current.GetVisualParent())
        {
            if (current is Button or ToggleButton or TextBox or ScrollBar or Thumb or CheckBox or RadioButton or ComboBox)
                return true;
        }
        return false;
    }

    private void ConfigureStartupGateSurfaces()
    {
        StartupRecoveryHost.LogoContent = new GodhaLogoSlot
        {
            Name = "PART_GodhaRecoveryLogo",
            SlotSize = 28d,
            ShowBadgeContainer = true,
            HorizontalAlignment = HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Center,
        };

        OnboardingHost.LogoContent = new GodhaLogoSlot
        {
            Name = "PART_GodhaOnboardingLogo",
            SlotSize = 56d,
            ShowBadgeContainer = true,
            HorizontalAlignment = HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Center,
        };

        WhatsNewOverlay.LogoContent = new GodhaLogoSlot
        {
            Name = "PART_GodhaWhatsNewLogo",
            SlotSize = 48d,
            ShowBadgeContainer = true,
            HorizontalAlignment = HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Center,
        };

        OnboardingHost.ProductQuickStartContent = BuildQuickStartFocusSelector();
        OnboardingHost.BrowseFolderRequested += async (_, _) => await TryOpenNativeFolderPickerAsync();
        SettingsBackupPreferenceStep.BrowseFolderRequested += async (_, _) => await TryOpenNativeFolderPickerAsync();
    }

    private WrapPanel BuildQuickStartFocusSelector()
    {
        var panel = new WrapPanel
        {
            Name = "PART_GodhaQuickStartPicker",
            Orientation = Orientation.Horizontal,
            ItemSpacing = 10,
            LineSpacing = 10,
        };

        (string Id, string Title, string Detail)[] options =
        [
            ("range", "Escores 10.9 Precision", "Live ISSF decimal scoring & dual-key jury"),
            ("centre", "Training Centre & Lab", "Facility slots, safety holds & ACWR"),
            ("vault", "Shotokan & Folium VC", "Godha Connect & CNSA 2.0 verified proofs"),
        ];

        foreach (var (id, title, detail) in options)
        {
            var titleBlock = new TextBlock
            {
                Text = title,
                FontSize = 13,
                FontWeight = FontWeight.SemiBold,
                TextWrapping = TextWrapping.Wrap,
            };
            var detailBlock = new TextBlock
            {
                Text = detail,
                FontSize = 11.5,
                Opacity = 0.78,
                TextWrapping = TextWrapping.Wrap,
            };

            var btn = new Button
            {
                Name = $"PART_QuickStart_{id}",
                MinHeight = 56,
                MinWidth = 200,
                Padding = new Thickness(14, 10),
                Content = new StackPanel { Spacing = 2, Children = { titleBlock, detailBlock } },
            };
            btn.Classes.Add("godha-tile-btn");
            AutomationProperties.SetName(btn, $"{title}. {detail}");
            var captured = id;
            btn.Click += (_, _) =>
            {
                if (DataContext is GodhaShellViewModel vm)
                    vm.SelectQuickStartFocusCommand.Execute(captured);
            };
            panel.Children.Add(btn);
        }

        return panel;
    }

    private async Task TryOpenNativeFolderPickerAsync()
    {
        if (DataContext is not GodhaShellViewModel vm)
            return;

        var topLevel = TopLevel.GetTopLevel(this);
        if (topLevel?.StorageProvider is not { CanPickFolder: true } provider)
            return;

        try
        {
            var folders = await provider.OpenFolderPickerAsync(new FolderPickerOpenOptions
            {
                Title = "Choose Godha Encrypted Backup Folder",
                AllowMultiple = false,
            });
            var picked = folders.FirstOrDefault()?.TryGetLocalPath();
            if (!string.IsNullOrWhiteSpace(picked))
            {
                vm.SelectedBackupProvider = InnvtBackupProvider.CustomFolder;
                vm.BackupCustomPath = picked;
            }
        }
        catch (Exception)
        {
            // Headless or restricted platform environment falls back cleanly to PickSuggestedCustomBackupFolderCommand
        }
    }

    private void OnShellKeyDown(object? sender, KeyEventArgs e)
    {
        if (DataContext is not GodhaShellViewModel vm)
            return;

        // Startup Recovery and First-Run Onboarding are persistent and NEVER dismissed or bypassed by workspace shortcuts
        if (vm.IsStartupRecoveryVisible || vm.IsFirstRunOnboardingVisible)
            return;

        if (e.Key == Key.Escape)
        {
            if (vm.IsSettingsFullTermsOpen)
            {
                vm.CloseSettingsFullTermsCommand.Execute(null);
                e.Handled = true;
                return;
            }

            if (vm.IsWhatsNewOverlayVisible)
            {
                vm.DismissWhatsNewCommand.Execute(null);
                e.Handled = true;
                return;
            }

            if (vm.IsAskAvaOpen || vm.IsQuickSearchOpen || vm.IsBackupSettingsOverlayVisible || vm.IsTermsSettingsOverlayVisible)
            {
                vm.CloseActiveOverlayCommand.Execute(null);
                e.Handled = true;
                return;
            }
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
