# MiHomeHub.Android

安卓壳：Avalonia 12 + net10.0-android，引用 `MiHomeHub.Core` 协议层（与桌面 Avalonia 11 共用）。
PR4 最小闭环：扫码登录（另一台设备米家 App 扫）→ 设备列表只读显示；凭证经 Android Keystore AES-GCM 加密落盘。

## 本地构建

需要 .NET 10 SDK + Android workload + JDK 21：

```powershell
dotnet workload install android
dotnet publish MiHomeHub.Android/MiHomeHub.Android.csproj -c Debug -f net10.0-android -r android-arm64 -p:AndroidPackageFormats=apk -p:EmbedAssembliesIntoApk=true
```

产物在 `MiHomeHub.Android/bin/Debug/net10.0-android/` 下 `*-Signed.apk`，`adb install` 装机。
CI 的 `android` job 同样出 debug APK artifact。

注意：CI 每次生成新的 debug 签名，覆盖安装会失败，需先卸载旧包（登录态随之清除）。
包名 `io.github.changsifeng.mihomehub` 与应用名为占位，正式发布前定死。

GPL-3.0-only，与仓库一致。
