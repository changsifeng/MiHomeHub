// Copyright (C) 2026 Feiyu
// SPDX-License-Identifier: GPL-3.0-only

using System.Collections.Generic;
using System.Text.Json;
using MiHomeHub.Models;
using Xunit;

namespace MiHomeHub.Tests;

/// <summary>
/// devices.json 是长期落盘格式：DTO 拆分后旧缓存必须原样读回、再写出，
/// 且不落盘的 MiiToken 绝不能出现在序列化结果里。
/// </summary>
public class DeviceCacheRoundTripTests
{
    private static readonly JsonSerializerOptions Json = new()
    {
        DefaultIgnoreCondition = System.Text.Json.Serialization.JsonIgnoreCondition.Never
    };

    // 旧版本 devices.json 裸数组形状（字段名与落盘格式一致）
    private const string LegacyCache = """
        [
          {
            "did": "123456789",
            "name": "客厅灯",
            "cloudName": "Yeelight 吸顶灯",
            "model": "yeelink.light.ceiling1",
            "subclass_id": 42,
            "home_id": "10001",
            "uid": 20002,
            "isOnline": true,
            "pid": 0,
            "spec_type": "urn:miot-spec-v2:device:light:0000A001:yeelink-ceiling1:1",
            "localip": "192.168.31.50",
            "groupMembers": [],
            "identityHints": ["123456789"],
            "roomName": "客厅",
            "customIconUrl": "https://example.invalid/icon.png"
          },
          {
            "did": "group.987",
            "name": "灯组",
            "model": "group.light",
            "isOnline": false,
            "groupMembers": ["111", "222"]
          }
        ]
        """;

    [Fact]
    public void LegacyCache_RoundTrips_KeyFields()
    {
        var devices = JsonSerializer.Deserialize<List<MijiaDevice>>(LegacyCache, Json);
        Assert.NotNull(devices);
        Assert.Equal(2, devices!.Count);

        var lamp = devices[0];
        Assert.Equal("123456789", lamp.Did);
        Assert.Equal("客厅灯", lamp.Name);
        Assert.Equal("Yeelight 吸顶灯", lamp.CloudName);
        Assert.Equal("yeelink.light.ceiling1", lamp.Model);
        Assert.Equal("42", lamp.SubclassId); // 数字 subclass_id 经 LenientStringConverter 按文本取
        Assert.Equal("10001", lamp.HomeId);
        Assert.Equal(20002, lamp.Uid);
        Assert.True(lamp.IsOnline);
        Assert.Equal("192.168.31.50", lamp.LocalIp);
        Assert.Equal("客厅", lamp.RoomName);
        Assert.Equal("https://example.invalid/icon.png", lamp.CustomIconUrl);
        // 转发属性与 DTO 是同一份数据
        Assert.Equal(lamp.Did, lamp.Info.Did);
        Assert.Same(lamp.GroupMembers, lamp.Info.GroupMembers);

        var group = devices[1];
        Assert.Equal(new[] { "111", "222" }, group.GroupMembers);
        Assert.Equal("未分配房间", group.RoomName); // 缺省值与拆分前一致
        Assert.Empty(group.IdentityHints);

        var written = JsonSerializer.Serialize(devices, Json);
        var reread = JsonSerializer.Deserialize<List<MijiaDevice>>(written, Json);
        Assert.NotNull(reread);
        Assert.Equal("123456789", reread![0].Did);
        Assert.Equal("客厅", reread[0].RoomName);
        Assert.Equal(new[] { "111", "222" }, reread[1].GroupMembers);
    }

    [Fact]
    public void MiiToken_NeverSerialized()
    {
        var device = new MijiaDevice { Did = "1", Name = "插座", MiiToken = "0123456789abcdef0123456789abcdef" };
        var written = JsonSerializer.Serialize(new List<MijiaDevice> { device }, Json);
        Assert.DoesNotContain("0123456789abcdef", written);
        Assert.DoesNotContain("MiiToken", written);
        Assert.DoesNotContain("SourceHomeId", written);
        Assert.DoesNotContain("SharedOwnerUid", written);
        Assert.DoesNotContain("Info", written);
    }
}
