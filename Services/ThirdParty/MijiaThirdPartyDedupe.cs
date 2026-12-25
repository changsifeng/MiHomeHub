// Copyright (C) 2026 Feiyu
// SPDX-License-Identifier: GPL-3.0-only

using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;
using MiHomeHub.Models;

namespace MiHomeHub.Services.ThirdParty;

/// <summary>
/// 米家与第三方云的同一台设备去重：石头这类设备通过米家「其他平台」绑定进米家后，
/// 米家清单里有它（正常可控），石头云账号清单里也还有它（米家模式下不响应石头本地协议，一直离线），
/// 不去重就会在房间和第三方入口各出现一次。这里用米家设备的身份线索认出同一台，第三方那边不再重复显示。
/// </summary>
internal static class MijiaThirdPartyDedupe
    };

    /// <summary>米家清单里认出来的身份集合：设备身份线索 + 石头设备的「型号|名称」兜底索引。</summary>
    internal sealed class Identity
    {
        public static readonly Identity Empty = new(new HashSet<string>(StringComparer.OrdinalIgnoreCase),
            new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase));

        public Identity(HashSet<string> ids, Dictionary<string, int> roborockModelNames)
        {
            Ids = ids;
            RoborockModelNames = roborockModelNames;
        }

        public HashSet<string> Ids { get; }

        /// <summary>米家里石头设备的「型号|名称」→ 台数（兜底匹配时用来判断是否存在歧义）。</summary>
        public Dictionary<string, int> RoborockModelNames { get; }

        public bool IsEmpty => Ids.Count == 0 && RoborockModelNames.Count == 0;
    }
    /// <summary>身份线索提取已抽到 Core 的 IdentityHints，这里转发保持旧调用点不变。</summary>
    public static List<string> ExtractIdentityHints(JsonElement raw) => IdentityHints.ExtractIdentityHints(raw);

    /// <summary>身份表收录规则与 Core 共用一份。</summary>
    public static void AddIdentity(HashSet<string> ids, string? raw) => IdentityHints.AddIdentity(ids, raw);


    /// <summary>用米家云端设备清单建立身份集合；第三方投影成伪米家设备的条目跳过。</summary>
    public static Identity Build(IEnumerable<MijiaDevice> devices, Func<string, bool> skipDid)
    {
        var ids = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var modelNames = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        foreach (var device in devices)
        {
            if (device is null || string.IsNullOrEmpty(device.Did) || skipDid(device.Did)) continue;
            AddIdentity(ids, device.Did);
            foreach (var hint in device.IdentityHints) AddIdentity(ids, hint);
            if (device.Model.StartsWith("roborock.", StringComparison.OrdinalIgnoreCase))
            {
                var key = RoborockModelNameKey(device.Model, device.Name);
                if (key.Length > 0) modelNames[key] = modelNames.GetValueOrDefault(key) + 1;
            }
        }
        return new Identity(ids, modelNames);
    }

    /// <summary>在一批第三方设备里找出已被米家同一台设备覆盖的 did 集合。</summary>
    public static HashSet<string> FindShadowed(IEnumerable<ThirdPartyDevice> devices, Identity mijia)
    {
        var result = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        if (mijia.IsEmpty) return result;
        var roborocks = devices
            .Where(d => string.Equals(d.Brand, "roborock", StringComparison.OrdinalIgnoreCase))
            .ToList();
        var counts = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        foreach (var device in roborocks)
        {
            var key = RoborockModelNameKey(device.Model, device.Name);
            if (key.Length > 0) counts[key] = counts.GetValueOrDefault(key) + 1;
        }
        foreach (var device in roborocks)
        {
            var key = RoborockModelNameKey(device.Model, device.Name);
            var sameKeyCount = key.Length > 0 && counts.TryGetValue(key, out var c) ? c : 1;
            if (IsShadowed(device, mijia, sameKeyCount)) result.Add(device.Did);
        }
        return result;
    }

    /// <summary>
    /// 第三方设备是不是已被米家里的同一台设备覆盖（不该在第三方入口再出现一次）。
    /// <paramref name="sameKeyThirdPartyCount"/> 是第三方云里同型号同名的台数：比米家多就不猜，免得把另一台藏掉。
    /// </summary>
    public static bool IsShadowed(ThirdPartyDevice device, Identity mijia, int sameKeyThirdPartyCount = 1)
    {
        if (mijia.IsEmpty) return false;
        if (!string.Equals(device.Brand, "roborock", StringComparison.OrdinalIgnoreCase)) return false;

        var id = (device.Id ?? "").Trim();
        if (id.Length >= 6 && mijia.Ids.Contains(id)) return true;

        // 米家云云设备的 did 由小米自己生成、不一定带石头 duid 时：
        // 型号 + 名称都对上，并且这台在石头这边本来就连不上局域网（绑定进米家的设备不响应石头本地协议）才认作同一台
        if (!IsLocalUnreachable(device)) return false;
        var key = RoborockModelNameKey(device.Model, device.Name);
        return key.Length > 0
            && mijia.RoborockModelNames.TryGetValue(key, out var mijiaCount)
            && sameKeyThirdPartyCount <= mijiaCount;
    }

    /// <summary>石头这边局域网连不上：没有地址（设备不发 / 收不到广播）或连续握手失败。</summary>
    private static bool IsLocalUnreachable(ThirdPartyDevice device) =>
        string.IsNullOrEmpty(device.Ip)
        || device.Note.StartsWith("本地连接失败", StringComparison.Ordinal);

    /// <summary>石头型号 + 名称的归一索引：两边都去掉 roborock. 前缀、品牌前缀与空格后比对。</summary>
    public static string RoborockModelNameKey(string? model, string? name)
    {
        var m = (model ?? "").Trim().ToLowerInvariant();
        if (m.StartsWith("roborock.", StringComparison.Ordinal)) m = m["roborock.".Length..];
        if (m.Length == 0) return "";
        var n = NormalizeName(name);
        return n.Length == 0 ? "" : $"{m}|{n}";
    }

    private static string NormalizeName(string? name)
    {
        var n = (name ?? "").Trim().ToLowerInvariant();
        if (n.StartsWith("石头", StringComparison.Ordinal)) n = n[2..].Trim();
        else if (n.StartsWith("roborock", StringComparison.Ordinal)) n = n["roborock".Length..].Trim();
        return n.Replace(" ", "").Replace("\u3000", "");
    }
}