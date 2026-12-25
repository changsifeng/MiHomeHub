// Copyright (C) 2026 Feiyu
// SPDX-License-Identifier: GPL-3.0-only

using System;
using System.IO;
using System.Text.Json;
using MiHomeHub.Models;

namespace MiHomeHub.Services;

/// <summary>
/// 桌面凭证存储：auth.json 整块本机加密（Windows DPAPI / macOS AES-GCM，见
/// <see cref="SecretStore"/>）。文件格式、旧钥匙串标记处理与明文一次性迁移
/// 都是桌面平台细节，不进 Core；语义与抽离前 MijiaAuth 内的实现逐条一致。
/// </summary>
public sealed class DesktopAuthCredentialStore : IAuthCredentialStore
{
    private static readonly string AuthPath = Path.Combine(AppPaths.DataDir, "auth.json");

    public AuthData? Load()
    {
        try
        {
            if (!File.Exists(AuthPath)) return null;

            var text = File.ReadAllText(AuthPath);

            // 旧版（macOS ≤1.0.x）把整份 auth.json 存进登录钥匙串，文件里只剩 "keychain:1"。
            // 新版彻底不碰钥匙串：读一次就弹一次「想使用登录钥匙串，请输入钥匙串密码」，
            // 用户看到只会当成可疑软件。这里直接按未登录处理，把这个只剩标记的文件删掉，
            // 让用户重新扫码一次；钥匙串里那条旧条目留着也无害，新版永远不去读它。
            if (SecretStore.IsLegacyKeychain(text))
            {
                RuntimeDiagnostics.Note("[auth] 检测到旧版钥匙串凭证，按未登录处理（不再访问钥匙串）");
                try { File.Delete(AuthPath); } catch { }
                return null;
            }

            var legacyPlaintext = false;
            AuthData auth;

            if (SecretStore.IsProtected(text))
            {
                // 本机加密文件 / DPAPI：解密失败（换机器 / 换账户）按未登录处理
                var json = SecretStore.Unprotect(text);
                if (json is null) return null;
                auth = JsonSerializer.Deserialize<AuthData>(json) ?? new AuthData();
            }
            else
            {
                auth = JsonSerializer.Deserialize<AuthData>(text) ?? new AuthData();
                legacyPlaintext = true;
            }

            // 旧版本明文 auth.json：读入后立即改写为本机加密（DPAPI / AES-GCM），完成一次性迁移。
            // 临时登录（不落盘）时不迁移，与抽离前经 MijiaAuth.Save 的检查一致。
            if (legacyPlaintext && MijiaAuth.PersistToDisk
                && (!string.IsNullOrEmpty(auth.ServiceToken) || !string.IsNullOrEmpty(auth.PassToken)))
                Save(auth);

            return auth;
        }
        catch (Exception ex)
        {
            // 读不回来就按未登录处理，但不能一声不响：登录态莫名消失时，
            // 要能看出是文件损坏、DPAPI 换账户，还是磁盘 IO 失败
            RuntimeDiagnostics.Note($"[auth] 登录态读取失败，按未登录处理: {ex.GetType().Name}: {ex.Message}");
            return null;
        }
    }

    public void Save(AuthData auth)
    {
        var dir = Path.GetDirectoryName(AuthPath)!;
        Directory.CreateDirectory(dir);
        var json = JsonSerializer.Serialize(auth, new JsonSerializerOptions { WriteIndented = true });

        // 本机加密落盘（仅当前系统用户 / 当前这台机器可解）。
        // 加密不可用时宁可这次不落盘（本进程内仍是登录状态），也不把账号权限写成明文。
        var protectedText = SecretStore.Protect(json);
        if (protectedText is null)
        {
            RuntimeDiagnostics.Note("[auth] 加密存储不可用，本次不落盘（避免明文保存凭证）");
            return;
        }

        try
        {
            Directory.CreateDirectory(AppPaths.DataDir);
            File.WriteAllText(AuthPath, protectedText);
            RuntimeDiagnostics.Note($"[auth] 凭证已写入 auth.json（{protectedText.Length} 字符）");
        }
        catch (Exception ex)
        {
            // 写盘失败不影响本次内存里的登录，但要留下原因，免得之后像“莫名未登录”
            RuntimeDiagnostics.Note($"[auth] 凭证写入 auth.json 失败，本次不落盘: {ex.GetType().Name}: {ex.Message}");
            return;
        }
        if (OperatingSystem.IsMacOS())
        {
            // 凭证文件只给当前用户读写：同目录下别的账户、访达里其它用户都读不到。
            try { File.SetUnixFileMode(AuthPath, UnixFileMode.UserRead | UnixFileMode.UserWrite); } catch { }
        }
    }

    /// <summary>删掉本机凭证文件；文件不在或删不掉都不影响运行（删不掉只记日志）。</summary>
    public void Delete()
    {
        try
        {
            if (File.Exists(AuthPath)) File.Delete(AuthPath);
        }
        catch (Exception ex)
        {
            RuntimeDiagnostics.Note($"[auth] 删除本机凭证失败: {ex.GetType().Name}: {ex.Message}");
        }
    }
}
