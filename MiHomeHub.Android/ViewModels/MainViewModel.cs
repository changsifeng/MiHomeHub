// Copyright (C) 2026 Feiyu / changsifeng
// SPDX-License-Identifier: GPL-3.0-only

using System.Collections.ObjectModel;
using System.Text.Json;
using Avalonia.Media.Imaging;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using MiHomeHub.Models;
using MiHomeHub.Services;
using QRCoder;

namespace MiHomeHub.Android.ViewModels;

/// <summary>
/// PR5 MVP：扫码登录 → 卡片设备列表（房间分组+快捷开关）→ 通用 MIoT 详情面板 / 场景执行。
/// 协议全走 Core（MijiaAuth/MijiaClient/DeviceSpecParser），安卓只做 UI 与状态。
/// </summary>
public partial class MainViewModel : ObservableObject
{
    private readonly MijiaAuth _auth = MijiaAuth.LoadOrEmpty();
    private MijiaClient? _client;
    private CancellationTokenSource? _loginCts;
    private readonly Dictionary<string, DeviceSpec?> _specCache = new();

    [ObservableProperty] private bool _isLoggedIn;
    [ObservableProperty] private bool _isBusy;
    [ObservableProperty] private string _statusText = "";
    [ObservableProperty] private Bitmap? _qrImage;
    [ObservableProperty] private int _selectedTab;
    [ObservableProperty] private DeviceCardViewModel? _selectedDevice;
    [ObservableProperty] private string _detailStatus = "";
    [ObservableProperty] private bool _detailBusy;

    public ObservableCollection<RoomGroupViewModel> RoomGroups { get; } = new();
    public ObservableCollection<SpecPropertyViewModel> DetailProperties { get; } = new();
    public ObservableCollection<SpecActionViewModel> DetailActions { get; } = new();
    public ObservableCollection<MijiaScene> Scenes { get; } = new();

    public bool ShowDetail => SelectedDevice != null;
    public bool ShowDevicesTab => IsLoggedIn && !ShowDetail && SelectedTab == 0;
    public bool ShowScenesTab => IsLoggedIn && !ShowDetail && SelectedTab == 1;
    public bool ShowMeTab => IsLoggedIn && !ShowDetail && SelectedTab == 2;
    public bool IsDevicesTabSelected => SelectedTab == 0;
    public bool IsScenesTabSelected => SelectedTab == 1;
    public bool IsMeTabSelected => SelectedTab == 2;
    public string VersionText => "0.3.1";
    public string AccountText => IsLoggedIn ? $"已登录 · 账号 {_auth.Auth.UserId}" : "未登录";
    public string DetailTitle => SelectedDevice?.Name ?? "";
    public string DetailSubtitle => SelectedDevice == null
        ? ""
        : $"{SelectedDevice.RoomName} · {SelectedDevice.Model} · {SelectedDevice.OnlineText}";

    partial void OnSelectedTabChanged(int value) => RaiseTabProps();
    partial void OnIsLoggedInChanged(bool value) { RaiseTabProps(); OnPropertyChanged(nameof(AccountText)); }
    partial void OnSelectedDeviceChanged(DeviceCardViewModel? value)
    {
        RaiseTabProps();
        OnPropertyChanged(nameof(DetailTitle));
        OnPropertyChanged(nameof(DetailSubtitle));
    }

    private void RaiseTabProps()
    {
        OnPropertyChanged(nameof(ShowDetail));
        OnPropertyChanged(nameof(ShowDevicesTab));
        OnPropertyChanged(nameof(ShowScenesTab));
        OnPropertyChanged(nameof(ShowMeTab));
        OnPropertyChanged(nameof(IsDevicesTabSelected));
        OnPropertyChanged(nameof(IsScenesTabSelected));
        OnPropertyChanged(nameof(IsMeTabSelected));
    }

    public MainViewModel()
    {
        MijiaAuth.SetLive(_auth);
        _ = RestoreSessionAsync();
    }

    private MijiaClient Client => _client ??= new MijiaClient(_auth.Auth);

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
    private void SelectTab(string tab)
    {
        SelectedTab = int.TryParse(tab, out var i) ? i : 0;
        if (SelectedTab == 1 && Scenes.Count == 0) _ = LoadScenesAsync();
    }

    [RelayCommand]
    private async Task RefreshDevicesAsync() => await LoadDevicesAsync();

    [RelayCommand]
    private void Logout()
    {
        _auth.Logout();
        _client?.Dispose();
        _client = null;
        _specCache.Clear();
        RoomGroups.Clear();
        Scenes.Clear();
        SelectedDevice = null;
        SelectedTab = 0;
        IsLoggedIn = false;
        StatusText = "已退出，请扫码登录";
    }

    private async Task LoadDevicesAsync()
    {
        IsBusy = true;
        StatusText = "正在加载设备…";
        try
        {
            var devices = await Client.GetAllDevicesAsync();
            var cards = devices.Select(d => new DeviceCardViewModel(d, OpenDeviceAsync, ToggleCardAsync)).ToList();
            RoomGroups.Clear();
            foreach (var group in cards.GroupBy(c => c.RoomName)
                         .OrderBy(g => g.Key == "未分配房间" ? 1 : 0)
                         .ThenBy(g => g.Key, StringComparer.Ordinal))
            {
                RoomGroups.Add(new RoomGroupViewModel
                {
                    RoomName = group.Key,
                    Devices = group.OrderByDescending(c => c.IsOnline).ThenBy(c => c.Name, StringComparer.Ordinal).ToList()
                });
            }
            StatusText = $"已登录 · {devices.Count} 台设备";
            _ = PrefetchQuickSwitchesAsync(cards);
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

    /// <summary>
    /// 后台预取规格找 on 属性，给卡片加快捷开关。限并发 4，失败静默（详情页仍可控）。
    /// </summary>
    private async Task PrefetchQuickSwitchesAsync(List<DeviceCardViewModel> cards)
    {
        using var gate = new SemaphoreSlim(4);
        await Task.WhenAll(cards.Where(c => c.IsOnline).Select(async card =>
        {
            await gate.WaitAsync();
            try
            {
                var (spec, _) = await GetSpecAsync(card.Device);
                var on = spec?.Properties.FirstOrDefault(p => p.IsOn && p.Writable && p.IsBool);
                if (on == null) return;
                card.OnProp = (on.Siid, on.Piid);
                var values = await Client.GetPropsAsync(card.Device.Did, (on.Siid, on.Piid));
                if (values.TryGetValue(on.Siid * 1000 + on.Piid, out var v) && v is bool b)
                    card.IsOn = b;
                card.HasQuickSwitch = true;
            }
            catch
            {
                // 预取失败不打扰列表，详情页打开时会再试
            }
            finally { gate.Release(); }
        }));
    }

    private static readonly HttpClient SpecHttp = new() { Timeout = TimeSpan.FromSeconds(15) };

    /// <summary>
    /// 拉规格：先设备级 getspec，拿不到/解析为空再走公开规格站（桌面 DeviceSpecService 同款兜底，
    /// 音箱等设备 getspec 常返回空）。失败不缓存、错误带回详情页显示，不吞。
    /// </summary>
    private async Task<(DeviceSpec? Spec, string? Error)> GetSpecAsync(MijiaDeviceDto device)
    {
        var key = string.IsNullOrEmpty(device.SpecType) ? device.Did : device.SpecType;
        if (_specCache.TryGetValue(key, out var cached) && cached != null) return (cached, null);
        var errors = new List<string>();
        try
        {
            var root = await Client.GetSpecAsync(device.Did);
            var parsed = DeviceSpecParser.ParseRoot(root, SpecLocalizer.Chinese);
            if (parsed.Valid) { _specCache[key] = parsed; return (parsed, null); }
            errors.Add("设备级规格为空");
        }
        catch (Exception ex) { errors.Add($"设备级规格失败：{ex.Message}"); }

        foreach (var type in PublicSpecTypes(device))
        {
            try
            {
                var url = "https://miot-spec.org/miot-spec-v2/instance?type=" + Uri.EscapeDataString(type);
                var json = await SpecHttp.GetStringAsync(url);
                using var doc = JsonDocument.Parse(json);
                var parsed = DeviceSpecParser.ParseRoot(doc.RootElement, SpecLocalizer.Chinese);
                if (parsed.Valid) { _specCache[key] = parsed; return (parsed, null); }
                errors.Add($"公开规格为空（{type}）");
            }
            catch (Exception ex) { errors.Add($"公开规格失败：{ex.Message}"); }
        }
        if (string.IsNullOrWhiteSpace(device.SpecType)) errors.Add("设备未上报 spec_type");
        return (null, string.Join("；", errors));
    }

    private static IEnumerable<string> PublicSpecTypes(MijiaDeviceDto device)
    {
        var specType = device.SpecType?.Trim() ?? "";
        if (specType.Length == 0) yield break;
        yield return specType;
        var parts = specType.Split(':');
        if (parts.Length >= 8) yield return string.Join(':', parts.Take(parts.Length - 1));
    }

    private async Task ToggleCardAsync(DeviceCardViewModel card, bool target)
    {
        if (card.OnProp is not { } prop) return;
        var before = card.IsOn;
        card.IsOn = target;
        try
        {
            await Client.SetPropAsync(card.Device.Did, prop.Siid, prop.Piid, target);
        }
        catch (Exception ex)
        {
            card.IsOn = before;
            StatusText = $"{card.Name} 开关失败：{ex.Message}";
        }
    }

    private async Task OpenDeviceAsync(DeviceCardViewModel card)
    {
        SelectedDevice = card;
        DetailProperties.Clear();
        DetailActions.Clear();
        DetailBusy = true;
        DetailStatus = "正在加载规格…";
        try
        {
            var (spec, specError) = await GetSpecAsync(card.Device);
            if (spec == null)
            {
                DetailStatus = $"没有可用的 MIoT 规格：{specError}";
                return;
            }

            var props = spec.Properties.Where(p => !p.HideFromPanel).ToList();
            var vms = props.Select(p => new SpecPropertyViewModel(p, WritePropertyAsync)).ToList();
            foreach (var vm in vms) DetailProperties.Add(vm);
            foreach (var action in spec.Actions.Where(a => a.InputCount == 0))
                DetailActions.Add(new SpecActionViewModel(action, RunActionAsync));

            DetailStatus = "正在读取状态…";
            var readable = props.Where(p => p.Readable).Select(p => (p.Siid, p.Piid)).ToArray();
            if (readable.Length > 0)
            {
                var values = await Client.GetPropsAsync(card.Device.Did, readable);
                foreach (var vm in vms)
                {
                    if (values.TryGetValue(vm.Def.Siid * 1000 + vm.Def.Piid, out var v))
                        vm.SetRawValue(v);
                }
            }
            DetailStatus = card.IsOnline ? "" : "设备离线，指令可能无法送达";
        }
        catch (Exception ex)
        {
            DetailStatus = $"加载失败：{ex.Message}";
        }
        finally
        {
            DetailBusy = false;
        }
    }

    [RelayCommand]
    private void BackToList() => SelectedDevice = null;

    [RelayCommand]
    private async Task RefreshDetailAsync()
    {
        if (SelectedDevice != null) await OpenDeviceAsync(SelectedDevice);
    }

    private async Task WritePropertyAsync(SpecPropertyViewModel vm, object value)
    {
        if (SelectedDevice == null) return;
        try
        {
            await Client.SetPropAsync(SelectedDevice.Device.Did, vm.Def.Siid, vm.Def.Piid, value);
            DetailStatus = "";
            if (vm.Def.IsOn && value is bool b) SelectedDevice.IsOn = b;
        }
        catch (Exception ex)
        {
            DetailStatus = $"{vm.Title} 下发失败：{ex.Message}";
            throw;
        }
    }

    private async Task RunActionAsync(SpecActionViewModel vm)
    {
        if (SelectedDevice == null) return;
        try
        {
            await Client.RunActionAsync(SelectedDevice.Device.Did, vm.Def.Siid, vm.Def.Aiid);
            DetailStatus = $"已执行「{vm.Title}」";
        }
        catch (Exception ex)
        {
            DetailStatus = $"执行失败：{ex.Message}";
        }
    }

    private async Task LoadScenesAsync()
    {
        IsBusy = true;
        try
        {
            var scenes = await Client.GetScenesAsync();
            Scenes.Clear();
            foreach (var s in scenes) Scenes.Add(s);
            StatusText = scenes.Count == 0 ? "没有手动场景" : $"已登录 · {scenes.Count} 个场景";
        }
        catch (Exception ex)
        {
            StatusText = $"加载场景失败：{ex.Message}";
        }
        finally
        {
            IsBusy = false;
        }
    }

    [RelayCommand]
    private async Task RefreshScenesAsync() => await LoadScenesAsync();

    [RelayCommand]
    private async Task RunSceneAsync(MijiaScene? scene)
    {
        if (scene == null) return;
        try
        {
            await Client.RunSceneAsync(scene);
            StatusText = $"已执行场景「{scene.Name}」";
        }
        catch (Exception ex)
        {
            StatusText = $"场景执行失败：{ex.Message}";
        }
    }
}
