// Copyright (C) 2026 Feiyu / changsifeng
// SPDX-License-Identifier: GPL-3.0-only

using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using MiHomeHub.Models;

namespace MiHomeHub.Android.ViewModels;

/// <summary>设备卡片：列表展示 + 快捷开关（规格预取到 on 属性后才出现）。</summary>
public partial class DeviceCardViewModel : ObservableObject
{
    public MijiaDeviceDto Device { get; }
    private readonly Func<DeviceCardViewModel, Task> _open;
    private readonly Func<DeviceCardViewModel, bool, Task> _toggle;

    [ObservableProperty] private bool _hasQuickSwitch;
    [ObservableProperty] private bool _isOn;
    [ObservableProperty] private bool _switchBusy;

    /// <summary>快捷开关对应的 on 属性坐标，规格预取后填。</summary>
    public (int Siid, int Piid)? OnProp { get; set; }

    public DeviceCardViewModel(MijiaDeviceDto device,
        Func<DeviceCardViewModel, Task> open,
        Func<DeviceCardViewModel, bool, Task> toggle)
    {
        Device = device;
        _open = open;
        _toggle = toggle;
    }

    public string Name => string.IsNullOrWhiteSpace(Device.Name) ? Device.Model : Device.Name;
    public string Model => Device.Model;
    public string RoomName => string.IsNullOrWhiteSpace(Device.RoomName) ? "未分配房间" : Device.RoomName;
    public bool IsOnline => Device.IsOnline;
    public string OnlineText => Device.IsOnline ? "在线" : "离线";

    /// <summary>按型号关键词给个字形图标，正式图标资源后续再换。</summary>
    public string Glyph
    {
        get
        {
            var m = Device.Model.ToLowerInvariant();
            if (m.Contains("light") || m.Contains("lamp") || m.Contains("bulb")) return "💡";
            if (m.Contains("camera") || m.Contains("cateye") || m.Contains("doorbell")) return "📷";
            if (m.Contains("lock")) return "🔒";
            if (m.Contains("sensor_ht") || m.Contains("temperature")) return "🌡";
            if (m.Contains("washer")) return "🧺";
            if (m.Contains("dishwasher")) return "🍽";
            if (m.Contains("aircondition") || m.Contains("acpartner")) return "❄";
            if (m.Contains("switch") || m.Contains("remote") || m.Contains("plug") || m.Contains("outlet")) return "🔌";
            if (m.Contains("magnet") || m.Contains("door")) return "🚪";
            if (m.Contains("speaker")) return "🔊";
            if (m.Contains("curtain")) return "🪟";
            if (m.Contains("fan")) return "🌀";
            if (m.Contains("purifier") || m.Contains("humidifier")) return "💨";
            if (m.Contains("repeater") || m.Contains("router")) return "📶";
            return "🏠";
        }
    }

    [RelayCommand]
    private Task OpenAsync() => _open(this);

    [RelayCommand]
    private async Task ToggleAsync()
    {
        if (SwitchBusy) return;
        SwitchBusy = true;
        try { await _toggle(this, !IsOn); }
        finally { SwitchBusy = false; }
    }
}

/// <summary>房间分组：一组卡片 + 房间标题。</summary>
public sealed class RoomGroupViewModel
{
    public required string RoomName { get; init; }
    public required List<DeviceCardViewModel> Devices { get; init; }
    public string CountText => $"{Devices.Count} 台";
}
