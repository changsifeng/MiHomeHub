// Copyright (C) 2026 Feiyu / changsifeng
// SPDX-License-Identifier: GPL-3.0-only

using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text.Json;
using MiHomeHub.Models;

namespace MiHomeHub.Services;

/// <summary>
/// 规格文案本地化回调：Core 解析器只认这组委托。安卓注入 <see cref="Chinese"/>（Core 内 SpecZh 词表），
/// 桌面再叠加 MiotStdLib 官方规格库。
/// </summary>
public sealed class SpecLocalizer
{
    public static readonly SpecLocalizer None = new();

    /// <summary>中文化：SpecZh 词表（短名/整句/逐词/枚举值），翻不出的保留原文。</summary>
    public static readonly SpecLocalizer Chinese = new()
    {
        Localize = SpecZh.Localize,
        TranslateName = SpecZh.TranslateName,
        LocalizeValue = SpecZh.LocalizeValue
    };

    public bool RawEnglish { get; init; }
    public Func<string?, string?> Localize { get; init; } = static s => string.IsNullOrWhiteSpace(s) ? null : s.Trim();
    public Func<string?, string?> TranslateName { get; init; } = static _ => null;
    public Func<string, string> LocalizeValue { get; init; } = static s => s;
    public Func<string?, string?> StdService { get; init; } = static _ => null;
    public Func<string?, string?> StdProperty { get; init; } = static _ => null;
    public Func<string?, string?> StdEvent { get; init; } = static _ => null;
    public Func<string?, string?> StdAction { get; init; } = static _ => null;
    public Func<string?, string, string?, string?> StdValue { get; init; } = static (_, _, _) => null;
}

/// <summary>
/// MIoT 规格纯解析（自桌面 DeviceSpecService 抽出，桌面与安卓共用）：
/// getspec / miot-spec.org 的 services[] → DeviceSpec。拉取、缓存、型号怪癖修正不在这里。
/// </summary>
public static class DeviceSpecParser
{
    /// <summary>
    /// 内部配置服务（设备信息、场景键位、屏幕保护/整机设置、遥控器配对）不是日常控制项，
    /// 面板展示它们会刷出几十行字符串配置，直接整段跳过。
    /// </summary>
    private static readonly HashSet<string> InternalServices = new(StringComparer.Ordinal)
    {
        "device-information", "scene", "misc", "switch-ext", "default"
    };

    public static DeviceSpec ParseRoot(JsonElement root, SpecLocalizer? localizer = null)
    {
        var spec = new DeviceSpec();
        if (root.ValueKind != JsonValueKind.Object) return spec;
        if (!root.TryGetProperty("services", out var services) || services.ValueKind != JsonValueKind.Array)
            return spec;
        return Parse(services, localizer);
    }

    public static DeviceSpec Parse(JsonElement services, SpecLocalizer? localizer = null)
    {
        var spec = new DeviceSpec();
        if (services.ValueKind != JsonValueKind.Array) return spec;
        var loc = localizer ?? SpecLocalizer.None;

        foreach (var svc in services.EnumerateArray())
        {
            if (svc.ValueKind != JsonValueKind.Object) continue;
            if (!svc.TryGetProperty("type", out var typeEl)) continue;

            var parts = (typeEl.GetString() ?? "").Split(':');
            if (parts.Length < 5 || parts[0] != "urn" || parts[2] != "service") continue;
            var serviceName = parts[3];
            spec.Services.Add(serviceName);
            if (InternalServices.Contains(serviceName)) continue;

            var siid = svc.TryGetProperty("iid", out var siidEl) ? siidEl.GetInt32() : 0;
            if (siid <= 0) continue;
            // 中文 comment 优先（如「灯带」「布窗」「运动状态切换」）；只带英文 description 的设备
            // （chuangmi 摄像机这类贴牌机）先查短名表，再按词表翻译，翻不出来才保留英文
            var svcComment = loc.RawEnglish ? null : ReadText(svc, "comment");
            var svcDescText = ReadText(svc, "description");
            var serviceDesc = loc.Localize(svcComment)
                ?? loc.StdService(typeEl.GetString())
                ?? loc.TranslateName(serviceName)
                ?? loc.Localize(svcDescText) ?? svcDescText ?? serviceName;
            // 规格原文的服务名单独留一份：净水器一机多芯，属性描述全是「滤芯剩余寿命」，
            // 只有「复合滤芯 PPC / RO400G反渗透滤芯」这种服务名能分清谁是谁。
            var serviceLabel = !string.IsNullOrWhiteSpace(svcComment) ? svcComment.Trim()
                : (svcDescText ?? "").Trim();

            if (svc.TryGetProperty("properties", out var props) && props.ValueKind == JsonValueKind.Array)
            {
                foreach (var p in props.EnumerateArray())
                {
                    var prop = ParseProperty(p, siid, serviceName, serviceDesc, serviceLabel, typeEl.GetString(), loc);
                    if (prop != null) spec.Properties.Add(prop);
                }
            }

            if (svc.TryGetProperty("actions", out var acts) && acts.ValueKind == JsonValueKind.Array)
            {
                foreach (var a in acts.EnumerateArray())
                {
                    var action = ParseAction(a, siid, serviceName, serviceDesc, loc);
                    if (action != null) spec.Actions.Add(action);
                }
            }

            if (svc.TryGetProperty("events", out var events) && events.ValueKind == JsonValueKind.Array)
            {
                foreach (var e in events.EnumerateArray())
                {
                    var evt = ParseEvent(e, siid, serviceName, serviceDesc, loc);
                    if (evt != null) spec.Events.Add(evt);
                }
            }
        }
        return spec;
    }

    private static SpecEventDef? ParseEvent(JsonElement e, int siid, string serviceName, string serviceDesc, SpecLocalizer loc)
    {
        if (e.ValueKind != JsonValueKind.Object) return null;
        if (!e.TryGetProperty("type", out var t)) return null;
        var parts = (t.GetString() ?? "").Split(':');
        if (parts.Length < 5 || parts[2] != "event") return null;

        var eiid = e.TryGetProperty("iid", out var eiidEl) ? eiidEl.GetInt32() : 0;
        if (eiid <= 0) return null;

        var args = new List<int>();
        if (e.TryGetProperty("arguments", out var argsEl) && argsEl.ValueKind == JsonValueKind.Array)
        {
            foreach (var a in argsEl.EnumerateArray())
            {
                // 规格站给的是 piid 数字数组；个别设备给对象，取 iid
                if (a.ValueKind == JsonValueKind.Number && a.TryGetInt32(out var p) && p > 0) args.Add(p);
                else if (a.ValueKind == JsonValueKind.Object && a.TryGetProperty("iid", out var ai) && ai.GetInt32() > 0)
                    args.Add(ai.GetInt32());
            }
        }

        // 事件名不做 CleanLabel：中文 comment 里常有「（除钥匙）」这类关键区分信息
        var eventComment = loc.RawEnglish ? null : ReadText(e, "comment");
        var desc = loc.Localize(eventComment)
            ?? loc.StdEvent(t.GetString())
            ?? loc.Localize(ReadText(e, "description")) ?? parts[3];
        return new SpecEventDef
        {
            Siid = siid,
            Eiid = eiid,
            Name = parts[3],
            ServiceName = serviceName,
            Desc = desc,
            ServiceDesc = serviceDesc,
            ArgPiids = args
        };
    }

    private static SpecPropertyDef? ParseProperty(JsonElement p, int siid, string serviceName,
        string serviceDesc, string serviceLabel, string? serviceType, SpecLocalizer loc)
    {
        if (p.ValueKind != JsonValueKind.Object) return null;
        if (!p.TryGetProperty("type", out var t)) return null;
        var parts = (t.GetString() ?? "").Split(':');
        if (parts.Length < 5 || parts[2] != "property") return null;
        var name = parts[3];

        var piid = p.TryGetProperty("iid", out var piidEl) ? piidEl.GetInt32() : 0;
        if (piid <= 0) return null;

        var access = p.TryGetProperty("access", out var acc) && acc.ValueKind == JsonValueKind.Array
            ? acc.EnumerateArray().Select(x => x.GetString()).ToList()
            : new List<string?>();
        var readable = access.Count == 0 || access.Contains("read");
        var writable = access.Contains("write");

        var min = 0d;
        var max = 0d;
        var step = 1d;
        var hasRange = false;
        if (p.TryGetProperty("value-range", out var vr) && ReadRange(vr) is { } range)
        {
            min = range.min;
            max = range.max;
            step = range.step;
            hasRange = true;
        }

        // 中文 comment 优先；纯英文描述走短名表 / 词表翻译。CounterScale 仍用英文原文判单位，
        // 否则「耗电量（单位:1Wh）」被翻成中文后括号里的倍率说明被 CleanLabel 削掉，换算就失真。
        var comment = loc.RawEnglish ? null : ReadText(p, "comment");
        var descText = ReadText(p, "description");
        // 中文 comment（机型自己的叫法）优先；没有就查官方标准库；再退短名表/词表/英文原文
        var rawDesc = loc.Localize(comment)
            ?? loc.StdProperty(t.GetString())
            ?? loc.TranslateName(name)
            ?? loc.Localize(descText) ?? descText ?? name;
        // 属性描述也可能带括号技术说明和末尾数字，统一清理
        var desc = CleanLabel(rawDesc);
        var rawUnit = ReadText(p, "unit");
        var format = ReadText(p, "format") ?? "";
        var unitScale = CounterScale(rawUnit, comment ?? descText, name,
            hasRange ? max : 0, hasRange ? step : 0);
        var isCounter = name is "power-consumption" or "energy-consumption" or "power-consume"
            or "electricity-consumption";
        var valueScale = isCounter
            ? unitScale
            : UnitValueScale(name, rawUnit) * PowerUnitScale(name, rawUnit, comment ?? descText,
                hasRange ? step : 0, format);

        // 插座/浴霸等非环境服务里的 temperature 是机身温度，高级设置里别写成「温度」，
        // 免得和房间温湿度混在一起
        var displayDesc = name == "temperature" &&
                          serviceName is "switch" or "on-off-count" or "ptc-bath-heater"
            ? "设备温度"
            : desc;

        var def = new SpecPropertyDef
        {
            Siid = siid,
            Piid = piid,
            Name = name,
            Desc = displayDesc,
            RawDesc = rawDesc,
            ServiceName = serviceName,
            ServiceDesc = serviceDesc,
            ServiceLabel = serviceLabel,
            Format = ReadText(p, "format") ?? "",
            Readable = readable,
            Writable = writable,
            Unit = NormalizeUnit(rawUnit, name),
            UnitScale = unitScale,
            ValueScale = valueScale,
            Min = min,
            Max = max,
            Step = step,
            HasRange = hasRange,
            // RGB 颜色：规格写 unit=rgb，或 color 这类属性给了 24 位值域。界面走色块 + 调色盘
            IsColor = (rawUnit ?? "").Trim().Equals("rgb", StringComparison.OrdinalIgnoreCase)
                || (name is "color" or "light-color" or "rgb-color" && hasRange && max >= 0xFFFFFF)
        };

        if (p.TryGetProperty("value-list", out var vl) && vl.ValueKind == JsonValueKind.Array)
        {
            foreach (var item in vl.EnumerateArray())
            {
                if (!item.TryGetProperty("value", out var v) || v.ValueKind != JsonValueKind.Number) continue;
                var value = v.TryGetInt32(out var iv) ? iv : (int)v.GetDouble();
                var rawLabel = (loc.RawEnglish ? null : ReadText(item, "comment"))
                    ?? ReadText(item, "description") ?? "";
                var itemDesc = ReadText(item, "description");
                // 官方枚举表按英文标签查；查不到再走手写 Values 词表
                var officialLabel = loc.StdValue(serviceType, name, itemDesc ?? rawLabel)
                    ?? loc.StdValue(serviceType, name, rawLabel);
                // 英文标签（Auto / Not Recording / 1920_1080_20）先中文化
                var localizedLabel = officialLabel ?? loc.LocalizeValue(rawLabel);
                // 清理标签：去掉括号内的技术说明和末尾的数字 ID
                var label = CleanLabel(localizedLabel);
                // 规格里没写 comment/description 时只剩值本身，而 CleanLabel 会把纯数字标签整段削空，
                // 空标签在下拉 / 分段按钮里就是一枚没有字的胶囊，回落到原始数值
                if (string.IsNullOrWhiteSpace(label)) label = value.ToString();
                def.Options.Add(new SpecOptionDef
                {
                    Value = value,
                    Label = label,
                    RawLabel = rawLabel
                });
            }
        }

        // 路由器这类把离散档位写成 value-range 的项：信道 1–14、带宽 20/40 全是滑杆，
        // 既看不出档位也不好拨准。按值域生成下拉 / 分段选项，选中即下发原值。
        if (def.Options.Count == 0 && hasRange)
            def.Options.AddRange(RangeOptions(name, min, max, step));

        return def;
    }

    /// <summary>
    /// 值域型离散档位 → 选项：WiFi 信道逐信道上屏（「信道 1」），信道带宽按 20/40 这类档位。
    /// 只认这两个明确的路由器属性，避免把亮度/色温这类连续量也切成选项。
    /// </summary>
    private static List<SpecOptionDef> RangeOptions(string name, double min, double max, double step)
    {
        var list = new List<SpecOptionDef>();
        if (name == "wifi-channel" && step == 1 && min >= 1 && max <= 64 && max >= min)
        {
            for (var v = (int)Math.Round(min); v <= (int)Math.Round(max); v++)
            {
                list.Add(new SpecOptionDef
                {
                    Value = v,
                    Label = $"信道 {v}",
                    RawLabel = v.ToString(CultureInfo.InvariantCulture)
                });
            }
            return list;
        }

        if (name == "wifi-bandwidth" && step > 0 && max >= min)
        {
            var count = (int)Math.Round((max - min) / step) + 1;
            if (count is < 2 or > 4) return list;
            for (var i = 0; i < count; i++)
            {
                var v = (int)Math.Round(min + i * step);
                list.Add(new SpecOptionDef
                {
                    Value = v,
                    Label = $"{v} MHz",
                    RawLabel = v.ToString(CultureInfo.InvariantCulture)
                });
            }
        }

        return list;
    }

    private static SpecActionDef? ParseAction(JsonElement a, int siid, string serviceName, string serviceDesc, SpecLocalizer loc)
    {
        if (a.ValueKind != JsonValueKind.Object) return null;
        if (!a.TryGetProperty("type", out var t)) return null;
        var parts = (t.GetString() ?? "").Split(':');
        if (parts.Length < 5 || parts[2] != "action") return null;
        var aiid = a.TryGetProperty("iid", out var aiidEl) ? aiidEl.GetInt32() : 0;
        if (aiid <= 0) return null;

        var inputs = new List<int>();
        if (a.TryGetProperty("in", out var inEl) && inEl.ValueKind == JsonValueKind.Array)
        {
            foreach (var arg in inEl.EnumerateArray())
            {
                // 规格站给的是 piid 数字；个别设备给对象，取 iid
                if (arg.ValueKind == JsonValueKind.Number && arg.TryGetInt32(out var piid) && piid > 0)
                    inputs.Add(piid);
                else if (arg.ValueKind == JsonValueKind.Object &&
                         arg.TryGetProperty("iid", out var ai) && ai.GetInt32() > 0)
                    inputs.Add(ai.GetInt32());
            }
        }

        return new SpecActionDef
        {
            Siid = siid,
            Aiid = aiid,
            Name = parts[3],
            ServiceName = serviceName,
            Desc = loc.Localize(loc.RawEnglish ? null : ReadText(a, "comment"))
                ?? loc.StdAction(t.GetString())
                ?? loc.TranslateName(parts[3])
                ?? loc.Localize(ReadText(a, "description")) ?? ReadText(a, "description") ?? parts[3],
            ServiceDesc = serviceDesc,
            InputCount = inputs.Count,
            Inputs = inputs
        };
    }

    private static (double min, double max, double step)? ReadRange(JsonElement vr)
    {
        if (vr.ValueKind == JsonValueKind.Array)
        {
            var arr = vr.EnumerateArray().ToList();
            if (arr.Count < 2) return null;
            var min = AsDouble(arr[0]);
            var max = AsDouble(arr[1]);
            var step = arr.Count >= 3 ? AsDouble(arr[2]) : 1;
            return (min, max, step <= 0 ? 1 : step);
        }
        if (vr.ValueKind == JsonValueKind.Object &&
            vr.TryGetProperty("min", out var mn) && vr.TryGetProperty("max", out var mx))
        {
            var step = vr.TryGetProperty("step", out var st) ? AsDouble(st) : 1;
            return (AsDouble(mn), AsDouble(mx), step <= 0 ? 1 : step);
        }
        return null;
    }

    private static double AsDouble(JsonElement e) =>
        e.ValueKind == JsonValueKind.Number ? e.GetDouble() : 0;

    private static string? ReadText(JsonElement obj, string name)
    {
        if (!obj.TryGetProperty(name, out var el) || el.ValueKind != JsonValueKind.String) return null;
        var s = el.GetString();
        return string.IsNullOrWhiteSpace(s) ? null : s;
    }

    /// <summary>
    /// 规格里的单位是英文键（percentage / kelvin / celsius），换成界面符号。
    /// 第三方机型常把「没有单位」写成 none / null / n/a / 「-」，这些一律当没写，
    /// 否则电压就成了「650none」这种读不通的字；交回 <see cref="GuessUnit"/> 按属性名补。
    /// </summary>
    private static string NormalizeUnit(string? unit, string name)
    {
        var text = unit?.Trim() ?? "";
        if (text.Length == 0 || IsPlaceholderUnit(text)) return GuessUnit(name);

        var lower = text.ToLowerInvariant();
        // 耗电量统一按「度」展示，倍率由 ValueScale 折算（0.01 度 / 1Wh 计数器都能读对）
        if (name is "power-consumption" or "energy-consumption" or "power-consume" or "electricity-consumption")
        {
            if (lower.Contains("wh") || lower.Contains("千瓦时") || lower.Contains("度")) return "度";
        }

        return lower switch
        {
            "percentage" => "%",
            "kelvin" => "K",
            "celsius" => "℃",
            // arcdegrees 是摄像机画面翻转的角度（0 / 180），和 degrees 一样直接写度符号
            "degrees" or "degree" or "arcdegree" or "arcdegrees" or "deg" => "°",
            "seconds" => "秒",
            "minutes" => "分钟",
            "hours" => "小时",
            "days" => "天",
            "watt" or "watts" => "W",
            "kilowatt" or "kilowatts" or "kw" or "千瓦" =>
                name is "electric-power" or "power" or "surge-power" ? "W" : "kW",
            "volt" or "volts" or "mv" or "毫伏" => "V",
            "ampere" or "amperes" or "ma" or "毫安" => "A",
            "lux" => "lx",
            "勒克斯" => "lx",
            "ppm" => "ppm",
            "microgram-per-cubic-meter" => "µg/m³",
            "mg/m3" or "mg/m³" => "mg/m³",
            "db" => "dB",
            "rgb" => "",
            _ => text
        };
    }

    /// <summary>非耗电量属性里，原始值到展示值的倍率（mA→A、mV→V、kW→W）。</summary>
    private static double UnitValueScale(string name, string? unit)
    {
        var u = (unit ?? "").Trim().ToLowerInvariant();
        if (name is "electric-current" or "current" && (u == "ma" || u.Contains("毫安"))) return 0.001;
        if (name is "voltage" or "electric-voltage" && (u == "mv" || u.Contains("毫伏"))) return 0.001;
        if (name is "electric-power" or "power" or "surge-power" or "active-power"
            && IsKilowattUnit(u)) return 1000;
        // 路由器网速按固件原值（KB/s）存，展示时过 1 兆再由格式化层折成 MB/s
        return 1;
    }

    /// <summary>功率单位是不是千瓦（kw / kilowatt / 千瓦）；kWh、千瓦时是电量单位，不能算进来。</summary>
    private static bool IsKilowattUnit(string u) =>
        (u == "kw" || u is "kilowatt" or "kilowatts" || u.Contains("千瓦"))
        && !u.Contains("kwh") && !u.Contains("千瓦时");

    /// <summary>规格里表示「这个属性没有单位」的占位写法。</summary>
    private static bool IsPlaceholderUnit(string text) =>
        text.Equals("none", StringComparison.OrdinalIgnoreCase) ||
        text.Equals("null", StringComparison.OrdinalIgnoreCase) ||
        text.Equals("na", StringComparison.OrdinalIgnoreCase) ||
        text.Equals("n/a", StringComparison.OrdinalIgnoreCase) ||
        text.Equals("unknown", StringComparison.OrdinalIgnoreCase) ||
        text.Equals("default", StringComparison.OrdinalIgnoreCase) ||
        text is "-" or "—" or "无" or "无单位";

    /// <summary>规格常不给 unit，按属性名补一个展示单位。</summary>
    private static string GuessUnit(string name) => name switch
    {
        "temperature" or "target-temperature" => "℃",
        "relative-humidity" or "humidity" or "battery-level" or "battery" or "charge-progress" => "%",
        "pm2.5" or "pm2.5-density" or "pm10" or "pm10-density" or "pm1" or "pm1-density" => "µg/m³",
        "illuminance" or "illumination" or "light-level" or "light-intensity" => "lx",
        "co2" or "co2-density" => "ppm",
        "hcho" or "hcho-density" => "mg/m³",
        "noise" or "noise-decibel" => "dB",
        "voltage" or "electric-voltage" => "V",
        "electric-current" or "current" => "A",
        "electric-power" or "power" or "surge-power" => "W",
        "power-consumption" or "energy-consumption" => "度",
        // 规格里 unit 是封闭枚举，没有速率单位，路由器固件按 KB/s 上报，这里补上
        "download-speed" or "upload-speed" => "KB/s",
        // 访客 WiFi 限速与实时网速同一口径，也按 KB/s 展示
        "max-upload-speed" or "max-download-speed" => "KB/s",
        "color-temperature" => "K",
        "brightness" => "%",
        "tds-in" or "tds-out" => "ppm",
        "filter-used-flow" or "filter-left-flow" => "L",
        "cumu-flow-out" or "cumu-flow-in" or "flow-out" or "flow-in" => "mL",
        _ => ""
    };

    /// <summary>
    /// 耗电量计数器的单位倍率。MIoT 规格把倍率写进属性描述里（「耗电量（单位:0,01Kwh）」「电量（单位：1Wh）」），
    /// 属性值只是整数计数器：不换算就会把 0.01 度读成 1 度（放 100 倍），把 1Wh 读成 1 度（放 1000 倍）。
    /// 老款墙壁插座的规格常常 unit=none、注释只写「耗电量」，倍率完全没写；这时按值域判断：
    /// 上限过百万是三位小数（0.001 度/格），上限几万是标准 0.01 度/格。
    /// 描述在 <see cref="CleanLabel"/> 前取，括号里的单位说明会被清理掉，所以只看原始描述。
    /// </summary>
    public static double CounterScale(string? unit, string? rawDesc, string name,
        double max = 0, double step = 0)
    {
        if (name is not ("power-consumption" or "energy-consumption" or "power-consume"
            or "electricity-consumption"))
            return 1;

        var text = $"{unit} {rawDesc}".ToLowerInvariant()
            .Replace('，', ',').Replace('：', ':').Replace(" ", "");

        var isKwh = text.Contains("kwh") || text.Contains("kw·h") || text.Contains("千瓦时") || text.Contains("度");
        if (isKwh)
        {
            if (text.Contains("0,001") || text.Contains("0.001")) return 0.001;
            if (text.Contains("0,01") || text.Contains("0.01")) return 0.01;
            return 1;
        }
        // 只写 Wh 没写 kWh 的是瓦时计数器
        if (text.Contains("wh") || text.Contains("瓦时")) return 0.001;

        // 规格一个字都没写：按值域兜底。上限到千万级基本是 0.001 度/格的三位定点数；
        // 65535 这类是米家标准的 0.01 度/格。
        if (max >= 1_000_000) return 0.001;
        if (max >= 10_000) return 0.01;
        if (step > 0 && step < 1 && max >= 1) return step;
        return 1;
    }

    /// <summary>
    /// 瞬时功率的隐含倍率。只有注释明确写了「0.01W / 0.1W」，或整数格式配了小于 1 的 step
    /// 才按定点数折算；不能拿值域上限猜——米家智能插座2 蓝牙网关版的值域写成 0~6553500、
    /// 实际按整数瓦上报，按上限折 0.01 会把 540W 显示成 5.4W。
    /// </summary>
    private static double PowerUnitScale(string name, string? unit, string? rawDesc,
        double step, string format)
    {
        if (name is not ("electric-power" or "power" or "surge-power" or "active-power")) return 1;
        // 千瓦的 1000 倍已在 UnitValueScale 里折算，这里不再叠 step
        if (IsKilowattUnit((unit ?? "").Trim().ToLowerInvariant())) return 1;

        var text = $"{unit} {rawDesc}".ToLowerInvariant()
            .Replace('，', ',').Replace('：', ':').Replace(" ", "");
        if (text.Contains("0,01w") || text.Contains("0.01w") || text.Contains("0,01瓦")
            || text.Contains("0.01瓦")) return 0.01;
        if (text.Contains("0,1w") || text.Contains("0.1w") || text.Contains("0,1瓦")
            || text.Contains("0.1瓦")) return 0.1;
        if (IsIntegerFormat(format) && step > 0 && step < 1) return step;
        return 1;
    }

    /// <summary>规格里的整数格式：raw 本身就是定点计数器，sub-1 的 step 才是「每格几单位」。</summary>
    private static bool IsIntegerFormat(string format) =>
        format.StartsWith("uint", StringComparison.OrdinalIgnoreCase)
        || format.StartsWith("int", StringComparison.OrdinalIgnoreCase);

    /// <summary>
    /// 清理值列表标签和属性描述：去掉括号内的技术说明、冒号后的详细解释、
    /// 末尾的数字 ID，以及包含"字节/bit"等技术性内容的描述，只保留用户友好的名称部分。
    /// </summary>
    private static string CleanLabel(string label)
    {
        if (string.IsNullOrEmpty(label)) return label;

        // 官方属性中文常是一整句（「画面翻转角度,用于摄像机倒装时…」），
        // 先按逗号/句号/分号截到第一个短语义，再走后面的括号与关键词清理
        var sentenceIndex = label.IndexOfAny(new[] { ',', '，', '。', '；', ';' });
        if (sentenceIndex > 0)
            label = label[..sentenceIndex];

        // 去掉第一个左括号及其后面的内容（包括全角和半角括号）
        var parenIndex = label.IndexOfAny(new[] { '(', '（' });
        if (parenIndex >= 0)
            label = label[..parenIndex];

        // 去掉冒号及其后面的内容（包括全角和半角冒号）- 用于"节律功能：字节0开关..."这种情况
        var colonIndex = label.IndexOfAny(new[] { ':', '：' });
        if (colonIndex >= 0)
            label = label[..colonIndex];

        // 如果包含技术性关键词（字节、bit、参数、配置等），只保留关键词前面的部分
        var techKeywords = new[] { "字节", "bit", "byte", "参数", "配置", "功能" };
        foreach (var keyword in techKeywords)
        {
            var techIndex = label.IndexOf(keyword, StringComparison.Ordinal);
            if (techIndex > 0)  // 只处理关键词不在开头的情况
            {
                label = label[..techIndex];
                break;
            }
        }

        // 去掉末尾单独的数字 ID（「某某 123」），但保留语义里的数字：
        // PM2.5、Lever0、848*1024 这些不能被削成 PM2.、Lever、848*
        label = label.TrimEnd();
        var lastSpace = label.LastIndexOf(' ');
        if (lastSpace > 0 && lastSpace < label.Length - 1 &&
            label[(lastSpace + 1)..].All(char.IsDigit))
            label = label[..lastSpace].TrimEnd();

        // 限制长度，超出部分用省略号
        const int maxLength = 12;
        if (label.Length > maxLength)
            label = label[..maxLength] + "…";

        return label.Trim();
    }
}
