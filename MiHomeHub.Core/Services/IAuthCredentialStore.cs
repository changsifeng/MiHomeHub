// Copyright (C) 2026 Feiyu
// SPDX-License-Identifier: GPL-3.0-only

using MiHomeHub.Models;

namespace MiHomeHub.Services;

/// <summary>
/// 登录凭证的持久化抽象：Core 只认 <see cref="AuthData"/> 的存取，
/// 文件格式、加密方式与迁移逻辑是各平台壳的细节（桌面 auth.json + DPAPI/AES-GCM，
/// 安卓 Keystore）。实现必须守住既有安全语义，见各方法注释。
/// </summary>
public interface IAuthCredentialStore
{
    /// <summary>
    /// 读已存凭证；无凭证、解不开（换机器/换账户）、旧格式一律返回 null，
    /// 调用方按未登录处理，不抛异常。
    /// </summary>
    AuthData? Load();

    /// <summary>
    /// 加密落盘；保护不可用时放弃落盘，绝不退回明文保存账号权限。
    /// 写盘失败不抛（本次内存登录不受影响），只记日志。
    /// </summary>
    void Save(AuthData auth);

    /// <summary>删掉已存凭证；不存在或删不掉都不抛（删不掉只记日志）。</summary>
    void Delete();
}
