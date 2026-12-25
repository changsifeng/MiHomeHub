# MiHomeHub.Core

与平台无关的协议/模型层，桌面版与安卓版共用。

## 边界规矩

1. 不引用 Avalonia 或任何 UI 框架；
2. 不用 P/Invoke，不碰 Windows/macOS/Android 专属 API；
3. 存储、路径、密钥、遥测只留接口，实现由各平台壳注入（桌面 DPAPI/mac 密钥，安卓 Android Keystore）。

命名空间暂时保持 `MiHomeHub.Models` / `MiHomeHub.Services` 不变，
保证文件搬移是 move-only、桌面调用方零改动；等抽离稳定后再统一改名。

## 当前内容

PR1（骨架 + 纯文件搬移）：

- `Services/MijiaCrypto.cs` — 米家云端请求加密/签名（RC4、SHA1/SHA256）
- `Services/MijiaApiException.cs` — 米家云端业务错误
- `Models/DeviceSpec.cs` — MIoT 设备规格模型
- `Models/AuthData.cs` — 登录凭证模型（仅模型，存储实现不在 Core）

PR2（DTO 拆分 + 纯净文件搬移）：

- `Models/MijiaDeviceDto.cs` — 设备协议原始数据 DTO + `LenientStringConverter` + `MijiaHome`/`MijiaRoom`；桌面 `MijiaDevice` 组合持有并转发，展示状态留桌面
- `Models/MijiaScene.cs` — 场景 / 自动化协议模型
- `Services/Scenes/DeviceReplaceMapping.cs`、`Services/Scenes/SceneEnableSync.cs` — 场景设备替换映射与启用同步
- `Models/AirerSchema.cs`、`Models/CameraViewpoint.cs`、`Models/RoomIndex.cs`、`Models/AiChatModels.cs`、`Models/AccountRecord.cs` — 零依赖纯模型

PR3a（Auth 接口化 + 摄像头云回看进 Core）：

- `Services/IAuthCredentialStore.cs` — 凭证存储接口（只认 AuthData 存取）；桌面实现 `DesktopAuthCredentialStore`（auth.json 本机加密/迁移）留桌面，安卓 PR4 用 Keystore 实现
- `Services/MijiaAuth.cs` — 扫码登录/续期协议；存储与日志经构造注入，静态入口由壳 Configure 一次
- `Services/CameraMedia/CameraCloudClient.cs`、`CloudClip.cs` — 云回看事件/录像/缩略图；参数收 `MijiaDeviceDto`，缓存路径由调用方拼

PR3b（MijiaClient 进 Core）：

- `Services/MijiaClient.cs` — 米家云端 API 客户端；构造收 `AuthData`，设备列表返回 `MijiaDeviceDto`
- `Services/IThirdPartyDeviceBridge.cs` — 第三方读写分流桥（桌面适配 ThirdPartyHub，安卓可传 null 全走云端）
- `Services/SceneVersion.cs` — 场景版本 DTO + `ISceneVersionStore`（桌面落盘实现留桌面，安卓可传 null）
- `Services/LegacyMiioPower.cs` — 旧 miIO 局域网协议读功率
- `Services/IdentityHints.cs` — 设备身份线索提取纯函数
- `Models/ControlParams.cs` — 灯/空调/窗帘纯标量控制参数 + `CurtainPositionRef`；桌面 Schema 重载在桌面扩展方法里转发

## 后续计划

- PR4：安卓壳（Avalonia 12）最小登录闭环（先验证手机登录方式）

## 验收

桌面行为不变为验收线：每步抽离 PR 须 CI verify（构建 + 测试）全绿后才合并。

<!-- CI 触发确认 -->
