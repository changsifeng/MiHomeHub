// Copyright (C) 2026 Feiyu
// SPDX-License-Identifier: GPL-3.0-only

using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;

namespace MiHomeHub.Services;

/// <summary>
/// 第三方品牌设备的读写分流桥：桌面由 ThirdPartyHub 适配，安卓可不注入（null = 全部走米家云端，
/// 与无第三方设备时语义一致）。分流只认 did 前缀，siid/piid 是品牌本地约定。
/// </summary>
public interface IThirdPartyDeviceBridge
{
    /// <summary>这个 did 是不是第三方设备（不在米家账号里，云端读写必然被拒）。</summary>
    bool Handles(string? did);

    /// <summary>读一组第三方设备的键，写进与米家同一张状态表。</summary>
    Task FillStateMapAsync(
        Dictionary<(string Did, int Siid, int Piid), object?> map,
        IReadOnlyList<(string Did, int Siid, int Piid)> keys,
        CancellationToken ct);

    /// <summary>写一个第三方设备属性。</summary>
    Task WriteAsync(string did, int siid, int piid, object? value, CancellationToken ct);
}
