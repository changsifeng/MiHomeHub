// Copyright (C) 2026 Feiyu / changsifeng
// SPDX-License-Identifier: GPL-3.0-only

using Android.App;
using Android.Content.PM;
using Avalonia.Android;

namespace MiHomeHub.Android;

[Activity(Label = "MiHomeHub", Theme = "@style/MyTheme.NoActionBar",
    Icon = "@drawable/icon", MainLauncher = true,
    ConfigurationChanges = ConfigChanges.Orientation | ConfigChanges.ScreenSize | ConfigChanges.UiMode)]
public class MainActivity : AvaloniaMainActivity
{
}
