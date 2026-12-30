// SPDX-License-Identifier: MIT
// Copyright 2026 Godha / Innvt contributors.

using Avalonia;
using Avalonia.iOS;
using Foundation;
using Godha.UI;

namespace Godha.iOS;

[Register("AppDelegate")]
public sealed class AppDelegate : AvaloniaAppDelegate<GodhaApp>
{
    protected override AppBuilder CustomizeAppBuilder(AppBuilder builder)
    {
        SQLitePCL.raw.InstallAndFreezeProvider(new SQLitePCL.SQLite3Provider_internal());
        return base.CustomizeAppBuilder(builder).WithInterFont();
    }
}
