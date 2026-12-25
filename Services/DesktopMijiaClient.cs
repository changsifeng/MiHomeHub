// Copyright (C) 2026 Feiyu
// SPDX-License-Identifier: GPL-3.0-only

using System.Collections.Generic;
using System.Text.Json.Nodes;
using System.Threading;
using System.Threading.Tasks;
using MiHomeHub.Models;
using MiHomeHub.Services.ThirdParty;

namespace MiHomeHub.Services;

/// <summary>桌面侧把 ThirdPartyHub 单例适配成 Core 的分流桥接口，行为与直连单例一致。</summary>
internal sealed class ThirdPartyHubBridge : IThirdPartyDeviceBridge
{
    public static readonly ThirdPartyHubBridge Instance = new();

    public bool Handles(string? did) => ThirdPartyHub.Instance.Handles(did);

    public Task FillStateMapAsync(
        Dictionary<(string Did, int Siid, int Piid), object?> map,
        IReadOnlyList<(string Did, int Siid, int Piid)> keys,
        CancellationToken ct) =>
        ThirdPartyHub.Instance.FillStateMapAsync(map, keys, ct);

    public Task WriteAsync(string did, int siid, int piid, object? value, CancellationToken ct) =>
        ThirdPartyHub.Instance.WriteAsync(did, siid, piid, value, ct);
}

/// <summary>桌面侧场景版本轨适配：转发到落盘的静态 SceneVersionStore。</summary>
internal sealed class DesktopSceneVersionStore : ISceneVersionStore
{
    public static readonly DesktopSceneVersionStore Instance = new();

    public void Capture(MijiaScene scene, JsonObject before, JsonObject? after, string source) =>
        SceneVersionStore.Capture(scene, before, after, source);

    public SceneVersion? Previous(string homeId, string sceneId) =>
        SceneVersionStore.Previous(homeId, sceneId);

    public void MarkRestored(string homeId, string sceneId) =>
        SceneVersionStore.MarkRestored(homeId, sceneId);
}

/// <summary>
/// 桌面构造 MijiaClient 的统一入口：注入第三方分流桥与场景版本轨，
/// 保持抽 Core 前的全部行为（第三方读写分流、场景保存记版本）。
/// </summary>
internal static class DesktopMijiaClient
{
    public static MijiaClient Create(MijiaAuth auth) =>
        new(auth.Auth, ThirdPartyHubBridge.Instance, DesktopSceneVersionStore.Instance);
}
