// Copyright (C) 2026 Feiyu
// SPDX-License-Identifier: GPL-3.0-only

using System.Linq;
using System.Threading.Tasks;
using MiHomeHub.Models;

namespace MiHomeHub.Services;

/// <summary>
/// 桌面 Schema 签名的兼容层：MijiaClient 进 Core 后只收纯标量 params，
/// 这里把带展示状态的 Light/Ac/Curtain Schema 与设备派生字段转成 params 转发，
/// 桌面调用方签名零改动。安卓侧按规格解析出 params 直接调 Core。
/// </summary>
public static class MijiaClientSchemaExtensions
{
    private static LightControlParams? ToParams(LightControlSchema? s) => s is null ? null : new(
        s.BrightSiid, s.BrightPiid, s.HasBrightness, s.BrightMin, s.BrightMax, s.BrightStep,
        s.CtSiid, s.CtPiid, s.HasColorTemp, s.CtMin, s.CtMax, s.CtStep, s.ModeSiid, s.ModePiid);

    private static AcControlParams ToParams(AcControlSchema s) => new(
        s.ModeSiid, s.ModePiid, s.TempSiid, s.TempPiid, s.TempMin, s.TempMax, s.TempStep,
        s.FanSiid, s.FanPiid);

    private static CurtainControlParams? ToParams(CurtainControlSchema? s) => s is null ? null : new(
        s.MotorSiid, s.MotorPiid, s.OpenValue, s.CloseValue, s.PauseValue, s.HasMotor,
        s.PositionSiid, s.PositionPiid, s.HasPosition,
        s.TargetSiid, s.TargetPiid, s.HasTarget, s.TargetMin, s.TargetMax,
        s.PositionRefs.ToList(), s.ExtraTargets.ToList());

    private static CurtainChannelParams ToParams(CurtainChannel c) => new(
        c.Label, c.MotorSiid, c.MotorPiid, c.OpenValue, c.CloseValue, c.PauseValue,
        c.PositionSiid, c.PositionPiid, c.HasPosition,
        c.TargetSiid, c.TargetPiid, c.HasTarget, c.TargetMin, c.TargetMax);

    public static Task<MijiaClient.LightState?> GetLightStateAsync(
        this MijiaClient client, string did, LightControlSchema? schema = null) =>
        client.GetLightStateAsync(did, ToParams(schema));

    public static Task<MijiaClient.AcState?> GetAcStateAsync(
        this MijiaClient client, string did, AcControlSchema schema) =>
        client.GetAcStateAsync(did, ToParams(schema));

    public static Task SetLightBrightnessAsync(
        this MijiaClient client, string did, int brightness, LightControlSchema? schema = null) =>
        client.SetLightBrightnessAsync(did, brightness, ToParams(schema));

    public static Task SetLightColorTempAsync(
        this MijiaClient client, string did, int kelvin, LightControlSchema? schema = null,
        double? rangeMin = null, double? rangeMax = null) =>
        client.SetLightColorTempAsync(did, kelvin, ToParams(schema), rangeMin, rangeMax);

    public static Task SetAcTargetTempAsync(
        this MijiaClient client, string did, int siid, int piid, double temp, AcControlSchema schema) =>
        client.SetAcTargetTempAsync(did, siid, piid, temp, ToParams(schema));

    public static Task SetCurtainMotorAsync(
        this MijiaClient client, string did, int motor, CurtainControlSchema? schema = null) =>
        client.SetCurtainMotorAsync(did, motor, ToParams(schema));

    public static Task SetCurtainAsync(
        this MijiaClient client, string did, bool open, CurtainControlSchema? schema = null) =>
        client.SetCurtainAsync(did, open, ToParams(schema));

    public static Task SetCurtainMotorAsync(
        this MijiaClient client, string did, int motor, CurtainChannel channel) =>
        client.SetCurtainMotorAsync(did, motor, ToParams(channel));

    public static Task<int?> GetCurtainPositionAsync(
        this MijiaClient client, string did, CurtainChannel channel) =>
        client.GetCurtainPositionAsync(did, ToParams(channel));

    public static Task SetCurtainPositionAsync(
        this MijiaClient client, string did, int position, CurtainChannel channel) =>
        client.SetCurtainPositionAsync(did, position, ToParams(channel));

    public static Task<int?> GetCurtainPositionAsync(
        this MijiaClient client, string did, CurtainControlSchema? schema = null) =>
        client.GetCurtainPositionAsync(did, ToParams(schema));

    public static Task SetCurtainPositionAsync(
        this MijiaClient client, string did, int position, CurtainControlSchema? schema = null) =>
        client.SetCurtainPositionAsync(did, position, ToParams(schema));

    /// <summary>bool 开关下发：优先用规格解析出的 siid/piid，未解析时回落 siid=2/piid=1。</summary>
    public static Task SetPowerAsync(this MijiaClient client, MijiaDevice device, bool on) =>
        client.SetPropAsync(device.TargetDid, device.PowerSiid, device.PowerPiid, on);

    /// <summary>多路开关的一路下发；虚拟子设备同样打父 did + 通道 siid。</summary>
    public static async Task SetChannelAsync(this MijiaClient client, SwitchChannelState channel, bool on)
    {
        if (channel.Device is not { } device) return;
        await client.SetPropAsync(device.TargetDid, channel.Siid, channel.Piid, on);
    }

    /// <summary>按设备规格下发小爱文本指令：静默标志写法由规格声明决定，Core 负责重试循环。</summary>
    public static Task SendTextDirectiveAsync(
        this MijiaClient client, MijiaDevice device, string text, bool silent) =>
        client.SendTextDirectiveAsync(device.TargetDid, device.TextDirectiveSiid,
            device.TextDirectiveAiid, text, device.TextDirectiveSilentFlags(silent));
}
