// Copyright (C) 2026 Feiyu / changsifeng
// SPDX-License-Identifier: GPL-3.0-only

using System.Text.Json;
using MiHomeHub.Services;
using Xunit;

namespace MiHomeHub.Tests;

/// <summary>安卓详情面板直接用 Core DeviceSpecParser（无桌面本地化注入），样本规格须解析出可控属性。</summary>
public class DeviceSpecParserCoreTests
{
    [Fact]
    public void ParseRoot_SpeakerLikeSpec_ExtractsWritableProps()
    {
        const string json = """
        {"type":"urn:miot-spec-v2:device:speaker:0000A015:xiaomi-oh2:1","description":"Speaker",
         "services":[
          {"iid":2,"type":"urn:miot-spec-v2:service:speaker:00007808:xiaomi-oh2:1","description":"Speaker",
           "properties":[
            {"iid":1,"type":"urn:miot-spec-v2:property:on:00000006:xiaomi-oh2:1","description":"开关","format":"bool","access":["read","write","notify"]},
            {"iid":2,"type":"urn:miot-spec-v2:property:volume:00000012:xiaomi-oh2:1","description":"音量","format":"uint8","access":["read","write"],"value-range":[0,100,1]}],
           "actions":[{"iid":1,"type":"urn:miot-spec-v2:action:play:0000280D:xiaomi-oh2:1","description":"播放","in":[]}]}]}
        """;
        var spec = DeviceSpecParser.ParseRoot(JsonDocument.Parse(json).RootElement);
        Assert.True(spec.Valid);
        Assert.Contains(spec.Properties, p => p.IsOn && p.Writable && p.IsBool);
        Assert.Contains(spec.Properties, p => p.Name == "volume" && p.Writable);
        Assert.Contains(spec.Actions, a => a.InputCount == 0);
    }

    [Fact]
    public void ParseRoot_Empty_IsInvalid()
    {
        var spec = DeviceSpecParser.ParseRoot(JsonDocument.Parse("{}").RootElement);
        Assert.False(spec.Valid);
    }
}
