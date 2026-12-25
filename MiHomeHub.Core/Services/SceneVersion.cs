// Copyright (C) 2026 Feiyu
// SPDX-License-Identifier: GPL-3.0-only

using System;
using System.Text.Json.Nodes;
using System.Text.Json.Serialization;
using MiHomeHub.Models;

namespace MiHomeHub.Services;

/// <summary>一条场景 / 自动化在某次改动后的完整快照：整条原始报文，外加当时的名称与启停态。</summary>
public sealed class SceneVersion
{
    /// <summary>记下这一版的时刻（unix 毫秒）。</summary>
    public long SavedAt { get; set; }

    public string Name { get; set; } = "";

    public bool Enable { get; set; }

    /// <summary>这一版是怎么来的：保存前 / 保存后 / 换设备。</summary>
    public string Source { get; set; } = "";

    /// <summary>整条原始报文（与编辑接口原样回传用的是同一份结构）。</summary>
    public string Raw { get; set; } = "";

    [JsonIgnore]
    public DateTime LocalTime => DateTimeOffset.FromUnixTimeMilliseconds(SavedAt).LocalDateTime;
}

/// <summary>
/// 场景本地版本轨的存储抽象：桌面落盘 scene-versions.json，安卓 MVP 可不注入（null）。
/// </summary>
public interface ISceneVersionStore
{
    /// <summary>记一次改动：before 是改之前报文、after 是保存成功后内容。</summary>
    void Capture(MijiaScene scene, JsonObject before, JsonObject? after, string source);

    /// <summary>退回时要写回的那一版；没有返回 null。</summary>
    SceneVersion? Previous(string homeId, string sceneId);

    /// <summary>写回成功后把游标挪到退回的那一版。</summary>
    void MarkRestored(string homeId, string sceneId);
}
