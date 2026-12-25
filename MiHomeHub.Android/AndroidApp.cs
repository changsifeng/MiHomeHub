// Copyright (C) 2026 Feiyu / changsifeng
// SPDX-License-Identifier: GPL-3.0-only

using Android.App;
using Android.Runtime;
using Avalonia;
using Avalonia.Android;
using MiHomeHub.Android.Services;
using MiHomeHub.Services;

namespace MiHomeHub.Android;

[Application]
public class AndroidApp : AvaloniaAndroidApplication<App>
{
    public AndroidApp(IntPtr handle, JniHandleOwnership ownership) : base(handle, ownership)
    {
    }

    public override void OnCreate()
    {
        base.OnCreate();
        // 与桌面 Program.cs 同一注入点：凭证存储换成 Keystore 实现，协议层零改动。
        MijiaAuth.Configure(new AndroidAuthCredentialStore(this),
            msg => global::Android.Util.Log.Info("MiHomeHub", msg));
    }

}
