// SPDX-License-Identifier: MIT
// Copyright 2026 Godha / Innvt contributors.

using Avalonia;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Markup.Xaml;
using Avalonia.Markup.Xaml.Styling;
using Avalonia.Styling;
using Avalonia.Themes.Fluent;
using Godha.UI.ViewModels;
using Godha.UI.Views;

namespace Godha.UI;

public sealed class GodhaApp : Application
{
    private bool _initialized;

    public GodhaApp()
    {
        Name = "Godha";
    }

    public override void Initialize()
    {
        Name = "Godha";
        if (_initialized)
            return;
        AvaloniaXamlLoader.Load(this);
        Name = "Godha";
        _initialized = true;
    }

    /// <summary>
    /// Attaches fresh, unowned ResourceInclude and StyleInclude instances for Innvt Framework's
    /// DesignTokens, GodhaBrandTokens (Kinetic Championship Volt &amp; Stadium Carbon), FluentTheme,
    /// InnvtSpatialShell, and Godha spatial card styles directly to a host Application.
    /// </summary>
    public static void ApplySharedTheme(Application app)
    {
        ArgumentNullException.ThrowIfNull(app);
        app.Name = "Godha";
        app.RequestedThemeVariant ??= ThemeVariant.Dark;

        var baseUri = new Uri("avares://Godha.UI/");
        if (app.Resources.MergedDictionaries.Count == 0)
        {
            app.Resources.MergedDictionaries.Add(new ResourceInclude(baseUri)
            {
                Source = new Uri("avares://Innvt.Framework.Design/Themes/DesignTokens.axaml"),
            });
            app.Resources.MergedDictionaries.Add(new ResourceInclude(baseUri)
            {
                Source = new Uri("avares://Innvt.Framework.Design/Themes/GodhaBrandTokens.axaml"),
            });
            app.Resources.MergedDictionaries.Add(new ResourceInclude(baseUri)
            {
                Source = new Uri("avares://Godha.UI/Tokens/GodhaTheme.axaml"),
            });
        }

        if (app.Styles.Count == 0)
        {
            app.Styles.Add(new FluentTheme(null));
            app.Styles.Add(new StyleInclude(baseUri)
            {
                Source = new Uri("avares://Innvt.Framework.Design/Themes/InnvtTheme.axaml"),
            });
            app.Styles.Add(new StyleInclude(baseUri)
            {
                Source = new Uri("avares://Innvt.Framework.Avalonia/Themes/InnvtSpatialShell.axaml"),
            });
            app.Styles.Add(new StyleInclude(baseUri)
            {
                Source = new Uri("avares://Innvt.Framework.Avalonia/Themes/DisclosureAndNotice.axaml"),
            });
            app.Styles.Add(new StyleInclude(baseUri)
            {
                Source = new Uri("avares://Godha.UI/Tokens/GodhaStyles.axaml"),
            });
        }
    }

    public override void OnFrameworkInitializationCompleted()
    {
        if (ApplicationLifetime is ISingleViewApplicationLifetime singleView)
        {
            var vm = GodhaShellViewModel.CreateForLiveApp();
            vm.ShowSimulatedTrafficLights = false;
            singleView.MainView = new MainShellView { DataContext = vm };
        }
        base.OnFrameworkInitializationCompleted();
    }
}
