// Copyright (C) 2026 Feiyu / changsifeng
// SPDX-License-Identifier: GPL-3.0-only

using System.Collections.ObjectModel;
using Avalonia.Media.Imaging;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using MiHomeHub.Models;
using MiHomeHub.Services;
using QRCoder;

namespace MiHomeHub.Android.ViewModels;

/// <summary>
/// PR4 最小闭环：扫码登录 → 设备列表只读显示。
/// 登录协议与桌面同一条链路（Core 的 MijiaAuth），安卓只负责显示二维码与状态。
/// </summary>
public partial class MainViewModel : ObservableObject
{
    private readonly MijiaAuth _auth = MijiaAuth.LoadOrEmpty();
    private CancellationTokenSource? _loginCts;

    [ObservableProperty] private bool _isLoggedIn;
    [ObservableProperty] private bool _isBusy;
    [ObservableProperty] private string _statusText = "";
    [ObservableProperty] private Bitmap? _qrImage;
    public ObservableCollection<MijiaDeviceDto> Devices { get; } = new();

    public MainViewModel()
    {
        MijiaAuth.SetLive(_auth);
        _ = RestoreSessionAsync();
    }

    /// <summary>冷启动静默恢复：凭证有效直接进列表，过期靠 passToken 续期，续不上才要扫码。</summary>
    private async Task RestoreSessionAsync()
    {
        try
        {
            if (_auth.HasValidAuth() || (_auth.CanQuickLogin() && await _auth.RefreshServiceTokenAsync()))
            {
                IsLoggedIn = true;
                await LoadDevicesAsync();
            }
            else
            {
                StatusText = "请扫码登录";
            }
        }
        catch (Exception ex)
        {
            StatusText = $"恢复登录失败：{ex.Message}";
        }
    }

    [RelayCommand]
    private async Task QrLoginAsync()
    {
        _loginCts?.Cancel();
        _loginCts = new CancellationTokenSource();
        var ct = _loginCts.Token;
        IsBusy = true;
        StatusText = "正在获取二维码…";
        try
        {
            var data = await _auth.GetQrLoginDataAsync(ct);
            if (data == null)
            {
                StatusText = ct.IsCancellationRequested ? "已取消" : "获取二维码失败，请重试";
                return;
            }

            using var qr = new QRCodeGenerator();
            using var qrData = qr.CreateQrCode(data.Value.loginUrl, QRCodeGenerator.ECCLevel.M);
            using var png = new PngByteQRCode(qrData);
            // pixelsPerModule 取 10，与桌面一致，避免生成上万像素位图。
            var old = QrImage;
            QrImage = new Bitmap(new MemoryStream(png.GetGraphic(10)));
            old?.Dispose();
            StatusText = "请用另一台设备的米家 App 扫描二维码";

            var ok = await _auth.WaitForScanAsync(data.Value.lp, ct);
            if (!ok && _auth.HasValidAuth()) ok = true;
            if (!ok)
            {
                StatusText = $"扫码超时或失败，请重试（{_auth.LastScanError ?? "无响应"}）";
                QrImage = null;
                return;
            }

            IsLoggedIn = true;
            QrImage = null;
            await LoadDevicesAsync();
        }
        catch (OperationCanceledException)
        {
            StatusText = "已取消";
        }
        catch (Exception ex)
        {
            StatusText = $"登录出错：{ex.Message}";
        }
        finally
        {
            IsBusy = false;
        }
    }

    [RelayCommand]
    private void CancelLogin() => _loginCts?.Cancel();

    [RelayCommand]
    private async Task RefreshDevicesAsync() => await LoadDevicesAsync();

    [RelayCommand]
    private void Logout()
    {
        _auth.Logout();
        Devices.Clear();
        IsLoggedIn = false;
        StatusText = "已退出，请扫码登录";
    }

    private async Task LoadDevicesAsync()
    {
        IsBusy = true;
        StatusText = "正在加载设备…";
        try
        {
            using var client = new MijiaClient(_auth.Auth);
            var devices = await client.GetAllDevicesAsync();
            Devices.Clear();
            foreach (var d in devices) Devices.Add(d);
            StatusText = $"已登录 · {devices.Count} 台设备";
        }
        catch (Exception ex)
        {
            StatusText = $"加载设备失败：{ex.Message}";
        }
        finally
        {
            IsBusy = false;
        }
    }
}
