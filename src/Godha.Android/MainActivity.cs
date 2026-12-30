// SPDX-License-Identifier: MIT
// Copyright 2026 Godha / Innvt contributors.

using Android.App;
using Android.Content.PM;
using Avalonia.Android;

namespace Godha.Android;

[Activity(
    Label = "Godha",
    Theme = "@android:style/Theme.Material.NoActionBar",
    MainLauncher = true,
    Exported = true,
    LaunchMode = LaunchMode.SingleTop,
    ConfigurationChanges = ConfigChanges.Orientation | ConfigChanges.ScreenSize | ConfigChanges.UiMode)]
public sealed class MainActivity : AvaloniaMainActivity
{
}
