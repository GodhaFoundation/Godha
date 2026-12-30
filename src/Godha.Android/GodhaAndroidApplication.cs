// SPDX-License-Identifier: MIT
// Copyright 2026 Godha / Innvt contributors.

using Android.App;
using Android.Runtime;
using Avalonia;
using Avalonia.Android;
using Godha.UI;

namespace Godha.Android;

[Application]
public sealed class GodhaAndroidApplication : AvaloniaAndroidApplication<GodhaApp>
{
    public GodhaAndroidApplication(nint javaReference, JniHandleOwnership transfer)
        : base(javaReference, transfer)
    {
    }

    protected override AppBuilder CustomizeAppBuilder(AppBuilder builder) =>
        base.CustomizeAppBuilder(builder).WithInterFont();
}
