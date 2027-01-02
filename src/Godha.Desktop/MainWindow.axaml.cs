// SPDX-License-Identifier: MIT
// Copyright 2026 Godha / Innvt contributors.

using System.ComponentModel;
using Avalonia.Controls;
using Innvt.Framework.Avalonia.Presentation;
using Godha.UI.ViewModels;

namespace Godha.Desktop;

public partial class MainWindow : Window
{
    private GodhaShellViewModel? _viewModel;

    public MainWindow()
    {
        InitializeComponent();
        InnvtWindowChrome.ApplyDesktopWindowDefaults(
            this,
            defaultWidth: 1280d,
            defaultHeight: 800d,
            minWidth: InnvtWindowChrome.DefaultTilingSafeMinWidth,
            minHeight: InnvtWindowChrome.DefaultTilingSafeMinHeight,
            allowTransparency: true);
    }

    public MainWindow(GodhaShellViewModel viewModel) : this()
    {
        _viewModel = viewModel;
        DataContext = viewModel;
        viewModel.ShowSimulatedTrafficLights = false;
        viewModel.PropertyChanged += OnViewModelPropertyChanged;
        viewModel.QuitRequested += OnViewModelQuitRequested;
    }

    private void OnViewModelQuitRequested(object? sender, EventArgs e)
    {
        Close();
    }

    private void OnViewModelPropertyChanged(object? sender, PropertyChangedEventArgs args)
    {
        if (_viewModel is not null && args.PropertyName == nameof(GodhaShellViewModel.IsSolidGlass))
            InnvtWindowChrome.ApplyForMaterial(this, isSolid: _viewModel.IsSolidGlass);
    }

    protected override void OnClosed(EventArgs e)
    {
        if (_viewModel is not null)
        {
            _viewModel.PropertyChanged -= OnViewModelPropertyChanged;
            _viewModel.QuitRequested -= OnViewModelQuitRequested;
            _viewModel.Dispose();
            _viewModel = null;
        }
        base.OnClosed(e);
    }
}
