// Copyright (C) 2026 Feiyu
// SPDX-License-Identifier: GPL-3.0-only

using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Net.Http;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using MiHomeHub.Models;
using MiHomeHub.Services.ThirdParty;

namespace MiHomeHub.Services;

/// <summary>
/// 设备 MIoT 规格解析：优先用云端下发的设备实例规格（带真实 iid），失败再退回公开规格站。
/// 按 spec_type 缓存（同型号共用一份），解析结果驱动通用属性面板与开关通道。
/// </summary>
public static class DeviceSpecService
{
    private static readonly HttpClient Http = new() { Timeout = TimeSpan.FromSeconds(15) };

    /// <summary>规格缓存上限：超出时淘汰最久未使用的条目，避免 DeviceSpec 对象只增不减。</summary>
    private static readonly int MaxSpecCache = 256;

    private static readonly ConcurrentDictionary<string, Lazy<Task<DeviceSpec?>>> Cache = new();

    /// <summary>LRU 访问顺序，用于淘汰最久未使用的规格。</summary>
    private static readonly LinkedList<string> SpecLru = new();
    private static readonly object SpecLruLock = new();

    private static void TouchSpecLru(string key)
    {
        lock (SpecLruLock)
        {
            SpecLru.Remove(key);
            SpecLru.AddLast(key);
            while (SpecLru.Count > MaxSpecCache)
            {
                var old = SpecLru.First!.Value;
                SpecLru.RemoveFirst();
                Cache.TryRemove(old, out _);
            }
        }
    }

    /// <summary>拉取并解析某台设备的规格；同 spec_type 的设备共用一次请求。</summary>
    public static Task<DeviceSpec?> GetAsync(MijiaClient client, MijiaDevice device)
    {
        // 涂鸦这类设备的规格是本地按功能点表合成的：did 不在米家账号里，云端与公开规格站都查不到
        if (ThirdPartyHub.Instance.SpecFor(device.Did) is { Valid: true } thirdParty)
            return Task.FromResult<DeviceSpec?>(thirdParty);

        var key = string.IsNullOrEmpty(device.SpecType) ? device.Did : device.SpecType;
        var task = Cache.GetOrAdd(key, _ => new Lazy<Task<DeviceSpec?>>(() => FetchAsync(client, device, key))).Value;
        // 每次访问都更新 LRU：热门规格留在缓存里，冷门规格优先淘汰
        TouchSpecLru(key);
        return task;
    }

    /// <summary>
    /// 按公开规格类型直接取一份规格（没有绑定具体设备）：拍照识别出型号后反查规格用。
    /// 同样进缓存，和真实设备共用 LRU；只是多一个 "miot|" 前缀，避免和按设备的缓存键撞上。
    /// </summary>
    public static Task<DeviceSpec?> GetByPublicTypeAsync(string specType)
    {
        var type = (specType ?? "").Trim();
        if (type.Length == 0) return Task.FromResult<DeviceSpec?>(null);
        var key = "miot|" + type;
        var task = Cache.GetOrAdd(key, _ => new Lazy<Task<DeviceSpec?>>(() => FetchPublicTypeAsync(type))).Value;
        TouchSpecLru(key);
        return task;
    }

    private static async Task<DeviceSpec?> FetchPublicTypeAsync(string type)
    {
        try
        {
            var url = "https://miot-spec.org/miot-spec-v2/instance?type=" + Uri.EscapeDataString(type);
            var json = await Http.GetStringAsync(url).ConfigureAwait(false);
            using var doc = JsonDocument.Parse(json);
            var spec = ParseRoot(doc.RootElement);
            if (spec.Valid) return spec;
        }
        catch
        {
            // 404 / 网络失败按查不到处理
        }
        Cache.TryRemove("miot|" + type, out _);
        return null;
    }

    /// <summary>清空全部规格缓存；退出登录时调用，避免跨会话残留 DeviceSpec 对象。</summary>
    public static void Clear()
    {
        Cache.Clear();
        lock (SpecLruLock) SpecLru.Clear();
    }

    private static async Task<DeviceSpec?> FetchAsync(MijiaClient client, MijiaDevice device, string key)
    {
        try
        {
            // 官方中文表先就绪：首次启动会读盘/拉一次，之后同进程直接命中；
            // 最多等 3 秒，网络慢就先按现有数据解析，后台拉完下次打开再命中
            try { await MiotStdLib.EnsureLoadedAsync().WaitAsync(TimeSpan.FromSeconds(3)); }
            catch { /* 标准库没就绪就按现有规格解析，后台拉完下次打开再命中 */ }
            var root = await client.GetSpecAsync(device.Did);
            var spec = ParseRoot(root);
            if (spec.Valid)
            {
                ApplyModelQuirks(spec, device);
                return spec;
            }
        }
        catch
        {
            // 设备级规格可能因离线/权限失败，继续走公开规格
        }

        // 公开规格站：先按上报的 spec_type，再试去掉尾部 ID 的写法；
        // 一些第三方设备（文光汇这类计量插座）列表里根本没有 spec_type，
        // 这时再用 model 反推公开规格地址，否则插座永远只有开关、没有电量/电压读数。
        foreach (var type in PublicSpecTypes(device))
        {
            try
            {
                var url = "https://miot-spec.org/miot-spec-v2/instance?type=" +
                          Uri.EscapeDataString(type);
                var json = await Http.GetStringAsync(url);
                using var doc = JsonDocument.Parse(json);
                var spec = ParseRoot(doc.RootElement);
                if (spec.Valid)
                {
                    ApplyModelQuirks(spec, device);
                    return spec;
                }
            }
            catch
            {
                // 单个地址 404/网络失败继续试下一个候选
            }
        }

        // 型号兜底：像 NOVO 前后双排这类第三方型号，设备级规格拿不到、列表里又可能缺 spec_type，
        // 公开站只认带尾部 ID 的完整 urn（novo-e65:1:0000D031），只能拿型号去公开索引里反查。
        // 索引只在前面几条路全失败时才拉，且按天缓存，不影响常规设备的启动速度。
        if (!string.IsNullOrWhiteSpace(device.Model))
        {
            try
            {
                var type = await FindPublicTypeByModelAsync(device.Model);
                if (!string.IsNullOrEmpty(type))
                {
                    var url = "https://miot-spec.org/miot-spec-v2/instance?type=" +
                              Uri.EscapeDataString(type);
                    var json = await Http.GetStringAsync(url);
                    using var doc = JsonDocument.Parse(json);
                    var spec = ParseRoot(doc.RootElement);
                    if (spec.Valid)
                    {
                        ApplyModelQuirks(spec, device);
                        return spec;
                    }
                }
            }
            catch
            {
                // 索引或公开站不可用：维持旧行为，整台设备按通用面板展示
            }
        }

        Cache.TryRemove(key, out _);
        return null;
    }

    // ===== 公开规格索引（型号 → 完整实例 urn） =====

    private static readonly SemaphoreSlim PublicIndexLock = new(1, 1);
    private static Dictionary<string, string>? _publicTypeByModel;
    private static DateTime _publicIndexFetchedAt;

    private static async Task<string?> FindPublicTypeByModelAsync(string model)
    {
        var map = await LoadPublicIndexAsync().ConfigureAwait(false);
        return map.TryGetValue(model.Trim(), out var type) ? type : null;
    }

    /// <summary>
    /// 拉公开规格站的 released 实例表（约 2 MB，型号 → 完整 urn），缓存到 spec-lib 一天。
    /// 同一型号有多个版本时保留最后一条（接口按发布时间升序）。
    /// </summary>
    private static async Task<Dictionary<string, string>> LoadPublicIndexAsync()
    {
        await PublicIndexLock.WaitAsync().ConfigureAwait(false);
        try
        {
            if (_publicTypeByModel is not null &&
                DateTime.UtcNow - _publicIndexFetchedAt < TimeSpan.FromHours(24))
                return _publicTypeByModel;

            var path = Path.Combine(AppPaths.Dir, "spec-lib", "public-instances.json");
            try
            {
                if (File.Exists(path) &&
                    DateTime.UtcNow - File.GetLastWriteTimeUtc(path) < TimeSpan.FromHours(24))
                {
                    var cached = ParsePublicIndex(File.ReadAllText(path));
                    if (cached.Count > 0)
                    {
                        _publicTypeByModel = cached;
                        _publicIndexFetchedAt = DateTime.UtcNow;
                        return cached;
                    }
                }
            }
            catch
            {
                // 缓存读坏了就走网络，不阻塞设备加载
            }

            var json = await Http.GetStringAsync("https://miot-spec.org/miot-spec-v2/instances?status=released")
                .ConfigureAwait(false);
            var map = ParsePublicIndex(json);
            if (map.Count > 0)
            {
                try
                {
                    Directory.CreateDirectory(Path.GetDirectoryName(path)!);
                    File.WriteAllText(path, json);
                }
                catch
                {
                    // 写不进盘不影响本次使用
                }
            }
            _publicTypeByModel = map;
            _publicIndexFetchedAt = DateTime.UtcNow;
            return map;
        }
        finally
        {
            PublicIndexLock.Release();
        }
    }

    private static Dictionary<string, string> ParsePublicIndex(string json)
    {
        var map = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        try
        {
            using var doc = JsonDocument.Parse(json);
            if (!doc.RootElement.TryGetProperty("instances", out var arr) ||
                arr.ValueKind != JsonValueKind.Array)
                return map;
            foreach (var el in arr.EnumerateArray())
            {
                if (el.ValueKind != JsonValueKind.Object) continue;
                var model = el.TryGetProperty("model", out var m) ? m.GetString() : null;
                var type = el.TryGetProperty("type", out var t) ? t.GetString() : null;
                if (string.IsNullOrWhiteSpace(model) || string.IsNullOrWhiteSpace(type)) continue;
                map[model.Trim()] = type;
            }
        }
        catch
        {
            // 返回格式变了就当没有索引
        }
        return map;
    }

    /// <summary>
    /// 公开规格站可尝试的地址：设备上报的 spec_type、去掉尾部 0000XXXX ID 的写法，
    /// 以及 spec_type 缺失时按 model 反推的插座类规格（厂家-型号、厂家-中段-型号，版本 1/2）。
    /// </summary>
    private static List<string> PublicSpecTypes(MijiaDevice device)
    {
        var list = new List<string>();
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        void Add(string? type)
        {
            if (!string.IsNullOrWhiteSpace(type) && seen.Add(type)) list.Add(type);
        }

        var specType = device.SpecType?.Trim() ?? "";
        Add(specType);
        var parts = specType.Split(':');
        if (parts.Length >= 8) Add(string.Join(':', parts.Take(parts.Length - 1)));

        // 第三方插座常把 spec_type 大类写成 switch，甚至干脆没有 spec_type；
        // 只要图标按型号认成了 socket，就照插座去公开规格站找一份带功率 / 电压的规格
        var isSocket = device.IconKey == "socket";
        if (isSocket)
        {
            var model = (device.Model ?? "").Trim().ToLowerInvariant();
            var segs = model.Split('.');
            if (segs.Length >= 2)
            {
                var names = new List<string> { $"{segs[0]}-{segs[^1]}" };
                if (segs.Length >= 3) names.Add($"{segs[0]}-{string.Join('-', segs.Skip(1))}");
                foreach (var name in names)
                {
                    for (var version = 1; version <= 2; version++)
                        Add($"urn:miot-spec-v2:device:outlet:0000A002:{name}:{version}");
                }
            }
        }

        return list;
    }

    /// <summary>
    /// 个别第三方型号的规格单位与固件上报口径对不上，解析完按型号校准：
    /// 文光汇 v8icwf 的耗电量是 0.01Wh 计数器（1/100000 度），v9wh 是 0.01 度；
    /// 文光汇 v9wh、鑫居 v9xjw 这类同方案（giot 规格）的插座还把功率（高 20 位、0.01W）
    /// 与电压（低 12 位、0.1V）打包在 powert-set 服务的 5.1 data 里，规格只写一句「功率，电压」，
    /// 这里补两条只读读数，否则详情里永远只有开关和耗电量。
    /// </summary>
    internal static void ApplyModelQuirks(DeviceSpec spec, MijiaDevice device)
    {
        var m = (device.Model ?? "").Trim().ToLowerInvariant();
        if (m == "sixwgh.plug.v8icwf")
        {
            SetCounterScale(spec, 0.00001);
        }
        else if (m is "sixwgh.plug.v9wh" or "xjzn.plug.v9xjw")
        {
            SetCounterScale(spec, 0.01);
            if (FindPackedPowerVoltage(spec) is { } data)
            {
                AddPackedProp(spec, data, "electric-power", "功率", "W", 0.01, 31, 12);
                AddPackedProp(spec, data, "voltage", "电压", "V", 0.1, 11, 0);
            }
        }
        else if (LegacyMiioPower.Supports(m))
        {
            // 米家智能插座增强版（chuangmi.plug.v3）：规格里没有功率属性，实时功率只走旧 miIO
            // 局域网协议（get_power）。补一条虚拟功率属性（siid 0，不发云端），轮询时由
            // LegacyMiioPower 读到瓦数后按 (did, 0, 0) 填进读数表，卡片与详情读数卡照常显示。
            AddLegacySocketPowerProp(spec);
        }

        if (device.IsRouter) ApplyRouterQuirks(spec);
    }

    /// <summary>给只能走旧 miIO 协议报功率的插座补一条虚拟功率读数（只读，单位 W，原值即瓦）。</summary>
    private static void AddLegacySocketPowerProp(DeviceSpec spec)
    {
        if (spec.Properties.Any(p => p.Name == "electric-power")) return;
        spec.Properties.Add(new SpecPropertyDef
        {
            Siid = 0,
            Piid = 0,
            Name = "electric-power",
            Desc = "功率",
            RawDesc = "功率",
            ServiceName = "power-consumption",
            ServiceDesc = "功率",
            ServiceLabel = "",
            Format = "float",
            Readable = true,
            Writable = false,
            Unit = "W",
            UnitScale = 1,
            ValueScale = 1
        });
    }

    /// <summary>
    /// 路由器规格的通病：加密强度 / 发射信号强度 / 接入方式只声明一档空名字的枚举（value=0），
    /// 通用面板会画成一枚写「0」的胶囊，点也没得选。这类读不出人话的项直接收起来；
    /// 能读出中文（如指示灯模式「自动」）的仍保留。
    /// </summary>
    private static void ApplyRouterQuirks(DeviceSpec spec)
    {
        foreach (var p in spec.Properties)
        {
            if (p.Name is "encrypted-strength" or "signal-strength" or "access-mode"
                && p.Options.Count > 0 && !p.HasReadableOptions)
            {
                p.HideFromPanel = true;
            }
        }
    }

    /// <summary>
    /// 打包了功率与电压的那条 data：按服务名找，别死认 siid——同方案的第三方型号
    /// 服务顺序会挪；找不到时再退回 5.1（这两个已知型号都是 5.1）。
    /// </summary>
    private static SpecPropertyDef? FindPackedPowerVoltage(DeviceSpec spec) =>
        spec.Properties.FirstOrDefault(p =>
            p.Readable && p.ServiceName == "powert-set" && p.Name == "data")
        ?? spec.FindProp(5, 1);

    private static void SetCounterScale(DeviceSpec spec, double scale)
    {
        foreach (var p in spec.Properties)
        {
            if (p.Name is "power-consumption" or "energy-consumption" or "power-consume" or "electricity-consumption")
            {
                p.UnitScale = scale;
                p.ValueScale = scale;
            }
        }
    }

    private static void AddPackedProp(DeviceSpec spec, SpecPropertyDef source,
        string name, string desc, string unit, double scale, int highBit, int lowBit)
    {
        if (spec.Properties.Any(p => p.Name == name)) return;
        spec.Properties.Add(new SpecPropertyDef
        {
            Siid = source.Siid,
            Piid = source.Piid,
            Name = name,
            Desc = desc,
            RawDesc = desc,
            ServiceName = source.ServiceName,
            ServiceDesc = source.ServiceDesc,
            ServiceLabel = source.ServiceLabel,
            Format = "uint32",
            Readable = true,
            Writable = false,
            Unit = unit,
            UnitScale = 1,
            ValueScale = scale,
            BitHigh = highBit,
            BitLow = lowBit
        });
    }

    /// <summary>兼容 getspec（{services:[…]}）和 miot-spec.org（{services:[…]}）两种外壳。</summary>
    private static readonly SpecLocalizer DesktopLocalizer = new()
    {
        RawEnglish = SpecZh.RawEnglish,
        Localize = SpecZh.Localize,
        TranslateName = SpecZh.TranslateName,
        LocalizeValue = SpecZh.LocalizeValue,
        StdService = MiotStdLib.Service,
        StdProperty = MiotStdLib.Property,
        StdEvent = MiotStdLib.Event,
        StdAction = MiotStdLib.Action,
        StdValue = MiotStdLib.Value
    };

    /// <summary>兼容 getspec（{services:[…]}）和 miot-spec.org（{services:[…]}）两种外壳。解析本体在 Core。</summary>
    public static DeviceSpec ParseRoot(JsonElement root) =>
        DeviceSpecParser.ParseRoot(root, DesktopLocalizer);

    public static DeviceSpec Parse(JsonElement services) =>
        DeviceSpecParser.Parse(services, DesktopLocalizer);

    public static double CounterScale(string? unit, string? rawDesc, string name,
        double max = 0, double step = 0) =>
        DeviceSpecParser.CounterScale(unit, rawDesc, name, max, step);
}
