// Copyright (C) 2026 Feiyu / changsifeng
// SPDX-License-Identifier: GPL-3.0-only

using System.Globalization;
using CommunityToolkit.Mvvm.ComponentModel;
using MiHomeHub.Models;

namespace MiHomeHub.Android.ViewModels;

/// <summary>
/// 通用面板一行：按规格 Kind 决定控件形态。
/// bool→Toggle、枚举→下拉、数值范围→滑杆、其余只读文本。写操作经回调下发，失败回滚并报错。
/// </summary>
public partial class SpecPropertyViewModel : ObservableObject
{
    public SpecPropertyDef Def { get; }
    private readonly Func<SpecPropertyViewModel, object, Task> _write;
    private bool _loading = true;
    private CancellationTokenSource? _sliderDebounce;

    [ObservableProperty] private bool _boolValue;
    [ObservableProperty] private double _sliderValue;
    [ObservableProperty] private string _valueText = "—";
    [ObservableProperty] private SpecOptionDef? _selectedOption;

    public SpecPropertyViewModel(SpecPropertyDef def, Func<SpecPropertyViewModel, object, Task> write)
    {
        Def = def;
        _write = write;
    }

    public string Title => string.IsNullOrWhiteSpace(Def.Desc) ? Def.Name : Def.Desc;
    public string ServiceTitle => Def.ServiceDesc;
    public bool IsToggle => Def.Kind == SpecControlKind.Toggle && Def.Writable;
    public bool IsSlider => Def.Kind == SpecControlKind.Slider && Def.Writable && !Def.IsColor;
    public bool IsChoice => Def.Kind == SpecControlKind.Choice && Def.Writable && Def.Options.Count > 0;
    public bool IsValue => !IsToggle && !IsSlider && !IsChoice;
    public double Min => Def.Min;
    public double Max => Def.Max;
    public double Step => Def.Step > 0 ? Def.Step : 1;
    public List<SpecOptionDef> Options => Def.Options;
    public string SliderText => $"{FormatNumber(SliderValue)}{UnitSuffix}";
    private string UnitSuffix => string.IsNullOrEmpty(Def.Unit) ? "" : $" {Def.Unit}";

    /// <summary>填入云端读到的原始值（bool/int/double/string/null）。</summary>
    public void SetRawValue(object? raw)
    {
        _loading = true;
        try
        {
            switch (raw)
            {
                case bool b:
                    BoolValue = b;
                    ValueText = b ? "开" : "关";
                    break;
                case int or long or double or float:
                    var num = Convert.ToDouble(raw, CultureInfo.InvariantCulture);
                    var shown = Def.Decode(num) * Def.ValueScale;
                    SliderValue = Math.Clamp(num, Def.Min, Def.HasRange ? Def.Max : num);
                    SelectedOption = Def.Options.FirstOrDefault(o => o.Value == (int)Math.Round(num));
                    ValueText = SelectedOption?.Label ?? $"{FormatNumber(shown)}{UnitSuffix}";
                    break;
                case string s:
                    ValueText = string.IsNullOrWhiteSpace(s) ? "—" : s;
                    break;
                default:
                    ValueText = "—";
                    break;
            }
        }
        finally { _loading = false; }
        OnPropertyChanged(nameof(SliderText));
    }

    partial void OnBoolValueChanged(bool value)
    {
        if (_loading || !IsToggle) return;
        _ = WriteAsync(value);
    }

    partial void OnSelectedOptionChanged(SpecOptionDef? value)
    {
        if (_loading || !IsChoice || value == null) return;
        _ = WriteAsync(value.Value);
    }

    partial void OnSliderValueChanged(double value)
    {
        OnPropertyChanged(nameof(SliderText));
        if (_loading || !IsSlider) return;
        // 滑杆拖动中不逐帧下发，停 500ms 再写
        _sliderDebounce?.Cancel();
        var cts = _sliderDebounce = new CancellationTokenSource();
        _ = Task.Run(async () =>
        {
            try
            {
                await Task.Delay(500, cts.Token);
                var snapped = Snap(value);
                await WriteAsync(Def.Format == "float" || Def.Format == "double"
                    ? (object)snapped
                    : (int)Math.Round(snapped));
            }
            catch (OperationCanceledException) { }
        });
    }

    private double Snap(double v)
    {
        if (Step <= 0) return v;
        var snapped = Def.Min + Math.Round((v - Def.Min) / Step) * Step;
        return Math.Clamp(snapped, Def.Min, Def.Max);
    }

    private async Task WriteAsync(object value)
    {
        try { await _write(this, value); }
        catch { /* 错误文案由上层状态栏呈现，值在下次刷新时校正 */ }
    }

    private static string FormatNumber(double v) =>
        Math.Abs(v - Math.Round(v)) < 0.001
            ? Math.Round(v).ToString(CultureInfo.InvariantCulture)
            : v.ToString("0.##", CultureInfo.InvariantCulture);
}

/// <summary>通用面板一个动作按钮（无入参动作）。</summary>
public partial class SpecActionViewModel : ObservableObject
{
    public SpecActionDef Def { get; }
    private readonly Func<SpecActionViewModel, Task> _run;
    [ObservableProperty] private bool _busy;

    public SpecActionViewModel(SpecActionDef def, Func<SpecActionViewModel, Task> run)
    {
        Def = def;
        _run = run;
    }

    public string Title => string.IsNullOrWhiteSpace(Def.Desc) ? Def.Name : Def.Desc;

    [CommunityToolkit.Mvvm.Input.RelayCommand]
    private async Task RunAsync()
    {
        if (Busy) return;
        Busy = true;
        try { await _run(this); }
        finally { Busy = false; }
    }
}
