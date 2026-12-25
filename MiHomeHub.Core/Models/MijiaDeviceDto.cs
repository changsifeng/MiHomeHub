// Copyright (C) 2026 Feiyu
// SPDX-License-Identifier: GPL-3.0-only

using System;
using System.Collections.Generic;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace MiHomeHub.Models;

/// <summary>小米部分字段（房间 id、时间戳等）在不同接口里 string / Number 混用，统一按文本取。</summary>
public sealed class LenientStringConverter : JsonConverter<string>
{
    public override string? Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options)
    {
        switch (reader.TokenType)
        {
            case JsonTokenType.String:
                return reader.GetString();
            case JsonTokenType.Number:
                return reader.TryGetInt64(out var l) ? l.ToString() : reader.GetDouble().ToString();
            case JsonTokenType.True:
                return "true";
            case JsonTokenType.False:
                return "false";
            default:
                return null;
        }
    }

    public override void Write(Utf8JsonWriter writer, string value, JsonSerializerOptions options) =>
        writer.WriteStringValue(value);
}

/// <summary>
/// 设备列表接口的协议原始数据（身份 / 列表层），与平台无关，桌面与安卓共用。
/// 桌面 <c>MijiaDevice</c> 组合持有它并转发属性；展示与控制状态留在桌面。
/// Json 特性与默认值和拆分前完全一致，devices.json 缓存格式不变。
/// </summary>
public class MijiaDeviceDto
{
    [JsonPropertyName("did")] public string Did { get; set; } = "";

    /// <summary>显示名：本机改名后与 <see cref="CloudName"/> 分叉，不要当成云端原名。</summary>
    [JsonPropertyName("name")] public string Name { get; set; } = "";

    /// <summary>
    /// 米家下发的原名：本机改名后 Name 会换成用户起的名字，这一份留着，
    /// 「恢复默认名」和断网时的回填都靠它。随 devices.json 缓存一起落盘。
    /// </summary>
    [JsonPropertyName("cloudName")] public string CloudName { get; set; } = "";

    /// <summary>型号</summary>
    [JsonPropertyName("model")] public string Model { get; set; } = "";

    /// <summary>
    /// 米家设备图标目录里的选中项 id（数字）。非 0 时对应 /v2/device/switch_subclass
    /// 目录里的一张图标，米家会把它当成这台设备的封面。
    /// </summary>
    [JsonPropertyName("subclass_id")]
    [JsonConverter(typeof(LenientStringConverter))]
    public string? SubclassId { get; set; }

    [JsonPropertyName("home_id")] public string HomeId { get; set; } = "";
    [JsonPropertyName("uid")] public long Uid { get; set; }

    /// <summary>
    /// 来自「共享设备」接口（device_list_page）时，记录它原本所属的家庭。
    /// 这个接口返回的是账号在全部家庭里能访问的设备，同一账号的第二个家也在里面，
    /// 合并进当前家庭前必须靠它（以及 did → 家庭映射）把别的家的设备挡掉，否则切家就串台。
    /// 只在内存里用，不落盘。
    /// </summary>
    [JsonIgnore] public string SourceHomeId { get; set; } = "";

    /// <summary>共享设备接口里 owner 的 uid：非 0 且不等于自己，说明是别人共享给我的设备。</summary>
    [JsonIgnore] public long SharedOwnerUid { get; set; }

    [JsonPropertyName("isOnline")] public bool IsOnline { get; set; }

    /// <summary>
    /// 米家的链路类型（pid）：0 = Wi-Fi、6 = 蓝牙直连、16 = 蓝牙 Mesh、17 = 设备组、21 = Zigbee。
    /// 蓝牙设备能不能连通由网关上报，云端在线位偶发滞后，排障时要靠它区分链路。
    /// </summary>
    [JsonPropertyName("pid")] public int Pid { get; set; }

    [JsonPropertyName("spec_type")] public string SpecType { get; set; } = "";

    /// <summary>
    /// 局域网 IP：设备列表原始响应里带 localip（Wi-Fi / 网线接入的设备才有）。
    /// 中枢网关的「自动化极客版」网页就在这个 IP 上，界面直接用它拼地址。
    /// </summary>
    [JsonPropertyName("localip")] public string LocalIp { get; set; } = "";

    /// <summary>
    /// 旧 miIO 局域网协议的设备 token（设备列表原始响应的 token 字段，32 位十六进制）。
    /// 少数老设备（米家智能插座增强版）的功率只能走旧协议向设备直读，读取时才用；
    /// 不落盘，也不写进日志。
    /// </summary>
    [JsonIgnore] public string MiiToken { get; set; } = "";

    /// <summary>
    /// 设备组（did 形如 group.xxx）的成员 did，来自云端 extra.member_list.member_ship 的键。
    /// 普通设备为空；落进 devices.json 缓存，重启后不用重新解析原始响应。
    /// </summary>
    [JsonPropertyName("groupMembers")] public List<string> GroupMembers { get; set; } = new();

    /// <summary>
    /// 米家这边的身份线索（did、去掉 x. 前缀的主体、extra 里的 sn 等，来自设备列表原始响应）：
    /// 同一台设备如果也挂在第三方云账号下（如石头账号绑定进米家），靠它认出是同一台，不重复显示。
    /// </summary>
    [JsonPropertyName("identityHints")] public List<string> IdentityHints { get; set; } = new();

    /// <summary>
    /// 由房间归属填充，接口本身不带；带 JsonPropertyName 是为了 devices.json 本地缓存能还原房间。
    /// </summary>
    [JsonPropertyName("roomName")] public string RoomName { get; set; } = "未分配房间";

    /// <summary>
    /// 设备自己的封面图地址，来自设备列表原始字段（自定义封面上传的 devPicInfo.logo，或云端按设备下发的 icon）。
    /// 米家展示顺序是「设备封面 > 型号产品图」，产品配置里没有该型号时（如 togo.light.t1）就靠这个拿图。
    /// </summary>
    [JsonPropertyName("customIconUrl")] public string? CustomIconUrl { get; set; }

    /// <summary>设备组（灯组等多设备虚拟设备，did 形如 group.xxx）。</summary>
    [JsonIgnore] public bool IsGroup => Did.StartsWith("group.", StringComparison.OrdinalIgnoreCase);
}

public class MijiaHome
{
    [JsonPropertyName("id")] public string Id { get; set; } = "";
    [JsonPropertyName("name")] public string Name { get; set; } = "";
    [JsonPropertyName("uid")] public long Uid { get; set; }

    [JsonPropertyName("roomlist")] public List<MijiaRoom> Rooms { get; set; } = new();
}

public class MijiaRoom
{
    [JsonPropertyName("id")]
    [JsonConverter(typeof(LenientStringConverter))]
    public string Id { get; set; } = "";

    [JsonPropertyName("name")] public string Name { get; set; } = "";
    [JsonPropertyName("dids")] public List<string> Dids { get; set; } = new();
}
