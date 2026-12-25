// Copyright (C) 2026 Feiyu / changsifeng
// SPDX-License-Identifier: GPL-3.0-only

using Avalonia;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Markup.Xaml;
using MiHomeHub.Android.ViewModels;
using MiHomeHub.Android.Views;

namespace MiHomeHub.Android;

public partial class App : Avalonia.Application
{
    // 状态放 App 级单例：安卓一个进程可建多个 Activity，View 每次新建只绑同一 VM。
    private readonly MainViewModel _viewModel = new();

    public override void Initialize() => AvaloniaXamlLoader.Load(this);

    public override void OnFrameworkInitializationCompleted()
    {
        if (ApplicationLifetime is IActivityApplicationLifetime activity)
        {
            activity.MainViewFactory = () => new MainView { DataContext = _viewModel };
        }

        base.OnFrameworkInitializationCompleted();
    }
}
