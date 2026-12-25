// Copyright (C) 2026 Feiyu / changsifeng
// SPDX-License-Identifier: GPL-3.0-only

using System.Linq;
using System.Text.Json;
using MiHomeHub.Services;
using Xunit;

namespace MiHomeHub.Tests;

/// <summary>安卓详情面板用 Core DeviceSpecParser + SpecLocalizer.Chinese，样本规格须解析出可控属性且英文名中文化。</summary>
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
    public void ParseRoot_EnglishPublicSpec_LocalizesToChinese()
    {
        // 公开规格站（miot-spec.org）兜底样本：description 全英文、无中文 comment。
        const string json = """
        {"type":"urn:miot-spec-v2:device:speaker:0000A015:xiaomi-oh2:1","description":"Speaker",
         "services":[
          {"iid":2,"type":"urn:miot-spec-v2:service:speaker:00007808:xiaomi-oh2:1","description":"Speaker",
           "properties":[
            {"iid":1,"type":"urn:miot-spec-v2:property:on:00000006:xiaomi-oh2:1","description":"Switch","format":"bool","access":["read","write","notify"]},
            {"iid":2,"type":"urn:miot-spec-v2:property:volume:00000012:xiaomi-oh2:1","description":"Volume","format":"uint8","access":["read","write"],"value-range":[0,100,1]},
            {"iid":3,"type":"urn:miot-spec-v2:property:mode:00000008:xiaomi-oh2:1","description":"Mode","format":"uint8","access":["read","write"],
             "value-list":[{"value":0,"description":"Auto"},{"value":1,"description":"Off"}]}],
           "actions":[{"iid":1,"type":"urn:miot-spec-v2:action:play:0000280D:xiaomi-oh2:1","description":"Play","in":[]}]}]}
        """;
        var spec = DeviceSpecParser.ParseRoot(JsonDocument.Parse(json).RootElement, SpecLocalizer.Chinese);
        Assert.True(spec.Valid);
        var dump = string.Join(", ", spec.Properties.Select(p => $"{p.Name}={p.Desc}")) +
                   " | " + string.Join(", ", spec.Actions.Select(a => $"{a.Name}={a.Desc}"));
        Assert.True(spec.Properties.Any(p => p.Name == "on" && p.Desc == "开关"), dump);
        Assert.Contains(spec.Properties, p => p.Name == "volume" && p.Desc == "音量");
        var mode = Assert.Single(spec.Properties, p => p.Name == "mode");
        Assert.Equal("模式", mode.Desc);
        Assert.Contains(mode.Options, o => o.Label == "自动");
        Assert.Contains(spec.Actions, a => a.Desc == "播放");
    }

    [Fact]
    public void ParseRoot_Empty_IsInvalid()
    {
        var spec = DeviceSpecParser.ParseRoot(JsonDocument.Parse("{}").RootElement);
        Assert.False(spec.Valid);
    }
}
