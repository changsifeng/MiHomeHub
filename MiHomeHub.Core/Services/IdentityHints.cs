// Copyright (C) 2026 Feiyu
// SPDX-License-Identifier: GPL-3.0-only

using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;

namespace MiHomeHub.Services;

/// <summary>
/// 米家设备身份线索提取（纯函数）：同一台设备若也挂在第三方云账号下，
/// 靠 did / sn 等线索认出是同一台，避免重复显示。去重判定本身在桌面
/// MijiaThirdPartyDedupe，这里只放协议层需要的提取部分。
/// </summary>
public static class IdentityHints
{
    private static readonly string[] TopLevelIdentityFields =
    {
        "sn", "serial", "serialNumber", "serial_number", "duid", "deviceId", "device_id"
    };


    /// <summary>从米家设备列表的原始项里提取身份线索：did（含去掉 x. 前缀的主体）与 extra / 顶层里的 sn 等。</summary>
    public static List<string> ExtractIdentityHints(JsonElement raw)
    {
        var ids = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        if (raw.ValueKind != JsonValueKind.Object) return ids.ToList();

        if (raw.TryGetProperty("did", out var did) && did.ValueKind == JsonValueKind.String)
            AddIdentity(ids, did.GetString());

        foreach (var name in TopLevelIdentityFields)
            if (raw.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.String)
                AddIdentity(ids, value.GetString());

        if (!raw.TryGetProperty("extra", out var extra)) return ids.ToList();
        if (extra.ValueKind == JsonValueKind.Object)
        {
            ScanExtraObject(extra, 0, ids);
        }
        else if (extra.ValueKind == JsonValueKind.String)
        {
            var text = extra.GetString() ?? "";
            if (!text.TrimStart().StartsWith("{", StringComparison.Ordinal)) return ids.ToList();
            try
            {
                using var doc = JsonDocument.Parse(text);
                if (doc.RootElement.ValueKind == JsonValueKind.Object) ScanExtraObject(doc.RootElement, 0, ids);
            }
            catch (JsonException)
            {
                // extra 也可能只是一段备注文本，解不开就跳过；did 本身仍在身份线索里
            }
        }
        return ids.ToList();
    }

    private static void ScanExtraObject(JsonElement obj, int depth, HashSet<string> ids)
    {
        if (depth > 2) return;
        foreach (var prop in obj.EnumerateObject())
        {
            if (prop.Value.ValueKind == JsonValueKind.String)
            {
                var text = prop.Value.GetString() ?? "";
                if (LooksLikeIdentityKey(prop.Name) || LooksLikeSerial(text)) AddIdentity(ids, text);
            }
            else if (prop.Value.ValueKind == JsonValueKind.Object)
            {
                ScanExtraObject(prop.Value, depth + 1, ids);
            }
        }
    }

    private static bool LooksLikeIdentityKey(string key)
    {
        var k = key.Trim().ToLowerInvariant();
        if (k is "sn" or "serial" or "serialnumber" or "serial_number" or "duid" or "did"
            or "deviceid" or "device_id" or "uuid" or "uniqid") return true;
        return k.EndsWith("sn", StringComparison.Ordinal) && !k.Contains("ssid", StringComparison.Ordinal);
    }

    /// <summary>extra 里没标键名的设备序列号：长串字母数字，排除带点的版本号与短数字。</summary>
    private static bool LooksLikeSerial(string text)
    {
        var value = text.Trim();
        if (value.Length < 12 || value.Length > 40) return false;
        var hasLetter = false;
        var hasDigit = false;
        foreach (var c in value)
        {
            if (c is >= 'a' and <= 'z' or >= 'A' and <= 'Z') hasLetter = true;
            else if (c is >= '0' and <= '9') hasDigit = true;
            else return false;
        }
        return hasLetter && hasDigit;
    }

    /// <summary>身份表统一收录原值，以及去掉 x. 前缀后的主体（米家云云设备的 did 带 x. 前缀）。</summary>
    public static void AddIdentity(HashSet<string> ids, string? raw)
    {
        var text = (raw ?? "").Trim().Trim('"');
        if (text.Length < 6) return;
        ids.Add(text);
        if (text.StartsWith("x.", StringComparison.OrdinalIgnoreCase) && text.Length > 8)
        {
            var body = text[2..];
            if (body.Length >= 6) ids.Add(body);
        }
    }
}
