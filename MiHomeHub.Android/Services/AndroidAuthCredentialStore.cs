// Copyright (C) 2026 Feiyu / changsifeng
// SPDX-License-Identifier: GPL-3.0-only

using System.Text;
using System.Text.Json;
using Android.Content;
using Android.Security.Keystore;
using Java.Security;
using Javax.Crypto;
using Javax.Crypto.Spec;
using MiHomeHub.Models;
using MiHomeHub.Services;

namespace MiHomeHub.Android.Services;

/// <summary>
/// 安卓凭证存储：Keystore AES-GCM 加密后落 NoBackupFilesDir。
/// 接口语义与桌面一致：解不开返回 null 不抛、保护不可用绝不落明文、Delete 不抛。
/// 密钥不可导出，密文备份到新机也解不开，所以不进 Auto Backup。
/// </summary>
public sealed class AndroidAuthCredentialStore : IAuthCredentialStore
{
    private const string KeyAlias = "mihomehub.auth.v1";
    private const string FileName = "auth.bin";
    private readonly Context _context;

    public AndroidAuthCredentialStore(Context context) => _context = context;

    private string FilePath => Path.Combine(_context.NoBackupFilesDir!.AbsolutePath, FileName);

    public AuthData? Load()
    {
        try
        {
            if (!File.Exists(FilePath)) return null;
            var blob = File.ReadAllBytes(FilePath);
            if (blob.Length < 2 || blob[0] != 1) return null;
            var ivLen = blob[1];
            if (blob.Length < 2 + ivLen) return null;
            var iv = blob.AsSpan(2, ivLen).ToArray();
            var cipherText = blob.AsSpan(2 + ivLen).ToArray();

            var cipher = Cipher.GetInstance("AES/GCM/NoPadding")!;
            cipher.Init(CipherMode.DecryptMode, GetOrCreateKey(), new GCMParameterSpec(128, iv));
            var plain = cipher.DoFinal(cipherText);
            if (plain == null) return null;
            return JsonSerializer.Deserialize<AuthData>(Encoding.UTF8.GetString(plain));
        }
        catch
        {
            // 换机/篡改/密钥失效都解不开：按未登录处理，不抛、不退明文。
            return null;
        }
    }

    public void Save(AuthData auth)
    {
        try
        {
            var plain = Encoding.UTF8.GetBytes(JsonSerializer.Serialize(auth));
            var cipher = Cipher.GetInstance("AES/GCM/NoPadding")!;
            // IV 由 Keystore 随机生成（randomized encryption），不要自供 IV。
            cipher.Init(CipherMode.EncryptMode, GetOrCreateKey());
            var iv = cipher.GetIV()!;
            var cipherText = cipher.DoFinal(plain)!;

            var blob = new byte[2 + iv.Length + cipherText.Length];
            blob[0] = 1;
            blob[1] = (byte)iv.Length;
            iv.CopyTo(blob, 2);
            cipherText.CopyTo(blob, 2 + iv.Length);

            // 临时文件 + rename 原子替换，防进程被杀写一半。
            var tmp = FilePath + ".tmp";
            File.WriteAllBytes(tmp, blob);
            File.Move(tmp, FilePath, overwrite: true);
        }
        catch
        {
            // 保护不可用放弃落盘，绝不退明文；本次内存登录不受影响。
        }
    }

    public void Delete()
    {
        try { File.Delete(FilePath); } catch { }
        try
        {
            var ks = KeyStore.GetInstance("AndroidKeyStore")!;
            ks.Load(null);
            ks.DeleteEntry(KeyAlias);
        }
        catch { }
    }

    private static IKey GetOrCreateKey()
    {
        var ks = KeyStore.GetInstance("AndroidKeyStore")!;
        ks.Load(null);
        if (ks.ContainsAlias(KeyAlias))
            return ks.GetKey(KeyAlias, null)!;

        var generator = KeyGenerator.GetInstance(KeyProperties.KeyAlgorithmAes, "AndroidKeyStore")!;
        var spec = new KeyGenParameterSpec.Builder(KeyAlias, KeyStorePurpose.Encrypt | KeyStorePurpose.Decrypt)
            .SetBlockModes(KeyProperties.BlockModeGcm)
            .SetEncryptionPaddings(KeyProperties.EncryptionPaddingNone)
            .SetKeySize(256)
            .Build();
        generator.Init(spec);
        return generator.GenerateKey()!;
    }
}
