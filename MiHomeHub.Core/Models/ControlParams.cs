// Copyright (C) 2026 Feiyu
// SPDX-License-Identifier: GPL-3.0-only

using System.Collections.Generic;

namespace MiHomeHub.Models;

/// <summary>主位置之外还要一起读 / 一起写的一路位置属性（siid / piid 与量程）。</summary>
public sealed class CurtainPositionRef
{
    public int Siid { get; init; }
    public int Piid { get; init; }
    public double Min { get; init; }
    public double Max { get; init; } = 100;
}

/// <summary>
/// 灯控制的纯标量参数（规格解析结果）：桌面 LightControlSchema 还带选项列表等展示状态，
/// 协议层只读这些 siid/piid 与值域。字段与桌面 Schema 同名，转换是逐字段拷贝。
/// </summary>
public sealed record LightControlParams(
    int BrightSiid, int BrightPiid, bool HasBrightness,
    double BrightMin, double BrightMax, double BrightStep,
    int CtSiid, int CtPiid, bool HasColorTemp,
    double CtMin, double CtMax, double CtStep,
    int ModeSiid, int ModePiid);

/// <summary>空调控制的纯标量参数（模式 / 目标温度 / 风速的 siid/piid 与温度值域）。</summary>
public sealed record AcControlParams(
    int ModeSiid, int ModePiid,
    int TempSiid, int TempPiid, double TempMin, double TempMax, double TempStep,
    int FanSiid, int FanPiid);

/// <summary>窗帘整机控制的纯标量参数（电机 / 位置 / 设定位置 + 多路位置引用）。</summary>
public sealed record CurtainControlParams(
    int MotorSiid, int MotorPiid, int OpenValue, int CloseValue, int PauseValue, bool HasMotor,
    int PositionSiid, int PositionPiid, bool HasPosition,
    int TargetSiid, int TargetPiid, bool HasTarget, double TargetMin, double TargetMax,
    IReadOnlyList<CurtainPositionRef> PositionRefs,
    IReadOnlyList<CurtainPositionRef> ExtraTargets);

/// <summary>窗帘单个分控电机的纯标量参数。</summary>
public sealed record CurtainChannelParams(
    string Label,
    int MotorSiid, int MotorPiid, int OpenValue, int CloseValue, int PauseValue,
    int PositionSiid, int PositionPiid, bool HasPosition,
    int TargetSiid, int TargetPiid, bool HasTarget, double TargetMin, double TargetMax);
