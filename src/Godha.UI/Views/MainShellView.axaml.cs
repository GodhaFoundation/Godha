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
    private bool _brandMarkMounted;

    public MainShellView() : this(isReducedMotion: false)
    {
    }

    public MainShellView(bool isReducedMotion)
    {
        InitializeComponent();

        // Wave 37/38: set IsReducedMotion at construction time before first Show()/layout.
        if (isReducedMotion)
        {
            OnboardingHost.IsReducedMotion = true;
            WhatsNewOverlay.IsReducedMotion = true;
            SettingsTermsCard.IsReducedMotion = true;
            SettingsBackupDestinationView.IsReducedMotion = true;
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
    public InnvtBackupDestinationSettingsView SettingsBackupDestinationHost => SettingsBackupDestinationView;
    public Grid BackupSettingsOverlayHost => BackupSettingsOverlay;
    public Grid TermsSettingsOverlayHost => TermsSettingsOverlay;
    public InnvtExpandableAgreementCard SettingsTermsCardControl => SettingsTermsCard;

    private void ConfigureDraggableSettingsOverlays()
    {
        // Wave 38.1: reuse public Framework InnvtOverlayDragHelper directly (zero duplicate drag code).
        var backupDragStrip = InnvtOverlayDragHelper.CreateWindowDragStrip();
        backupDragStrip.ZIndex = 1;
        BackupSettingsOverlay.Children.Insert(1, backupDragStrip);
        InnvtOverlayDragHelper.AttachBackdropWindowDrag(BackupSettingsBackdrop);
        InnvtOverlayDragHelper.AttachBackdropWindowDrag(BackupSettingsScroller);

        var termsDragStrip = InnvtOverlayDragHelper.CreateWindowDragStrip();
        termsDragStrip.ZIndex = 1;
        TermsSettingsOverlay.Children.Insert(1, termsDragStrip);
        InnvtOverlayDragHelper.AttachBackdropWindowDrag(TermsSettingsBackdrop);
        InnvtOverlayDragHelper.AttachBackdropWindowDrag(TermsSettingsScroller);

        SettingsBackupDestinationView.DestinationChangeRequested += async (_, args) =>
            await HandleLiveBackupDestinationSwitchAsync(args);
        SettingsBackupDestinationView.PropertyChanged += (_, args) =>
        {
            if (args.Property == InnvtBackupDestinationSettingsView.StatusResultProperty
                && SettingsBackupDestinationView.StatusResult is { } result
                && DataContext is GodhaShellViewModel vm)
            {
                vm.ApplyBackupMigrationResult(result);
            }
        };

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

    private async Task HandleLiveBackupDestinationSwitchAsync(InnvtBackupDestinationChangeRequestedArgs args)
    {
        if (DataContext is not GodhaShellViewModel vm)
            return;

        InnvtBackupMigrationRequest request;
        try
        {
            request = vm.BuildBackupMigrationRequest(args);
        }
        catch (Exception ex) when (ex is InvalidOperationException or ArgumentException)
        {
            var err = new InnvtBackupMigrationResult
            {
                Status = InnvtBackupMigrationStatus.DestinationUnavailable,
                Message = ex.Message,
            };
            SettingsBackupDestinationView.StatusResult = err;
            vm.ApplyBackupMigrationResult(err);
            return;
        }

        var result = await SettingsBackupDestinationView
            .RunMigrationAsync(vm.BackupMigrationCoordinator, request)
            .ConfigureAwait(true);
        vm.ApplyBackupMigrationResult(result);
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
        OnboardingHost.BrowseFolderRequested += async (_, _) => await TryOpenNativeFolderPickerAsync(forSettingsOverlay: false);
        SettingsBackupDestinationView.BrowseFolderRequested += async (_, _) => await TryOpenNativeFolderPickerAsync(forSettingsOverlay: true);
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

    private async Task TryOpenNativeFolderPickerAsync(bool forSettingsOverlay)
    {
        if (DataContext is not GodhaShellViewModel vm)
            return;

        var topLevel = TopLevel.GetTopLevel(this);
        if (topLevel?.StorageProvider is not { CanPickFolder: true } provider)
        {
            vm.PickSuggestedCustomBackupFolderCommand.Execute(null);
            if (forSettingsOverlay)
            {
                vm.PendingBackupProvider = InnvtBackupProvider.CustomFolder;
                vm.PendingBackupCustomPath = vm.BackupCustomPath;
            }
            return;
        }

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
                if (forSettingsOverlay)
                {
                    vm.PendingBackupProvider = InnvtBackupProvider.CustomFolder;
                    vm.PendingBackupCustomPath = picked;
                }
                else
                {
                    vm.SelectedBackupProvider = InnvtBackupProvider.CustomFolder;
                    vm.BackupCustomPath = picked;
                }
            }
        }
        catch (Exception)
        {
            // Headless or restricted platform environment falls back cleanly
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
