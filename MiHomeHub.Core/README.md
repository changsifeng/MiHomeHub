# MiHomeHub.Core

与平台无关的协议/模型层，桌面版与安卓版共用。

## 边界规矩

1. 不引用 Avalonia 或任何 UI 框架；
2. 不用 P/Invoke，不碰 Windows/macOS/Android 专属 API；
3. 存储、路径、密钥、遥测只留接口，实现由各平台壳注入（桌面 DPAPI/mac 密钥，安卓 Android Keystore）。

命名空间暂时保持 `MiHomeHub.Models` / `MiHomeHub.Services` 不变，
保证文件搬移是 move-only、桌面调用方零改动；等抽离稳定后再统一改名。

## 当前内容（PR1：骨架 + 纯文件搬移）

- `Services/MijiaCrypto.cs` — 米家云端请求加密/签名（RC4、SHA1/SHA256）
- `Services/MijiaApiException.cs` — 米家云端业务错误
- `Models/DeviceSpec.cs` — MIoT 设备规格模型
- `Models/AuthData.cs` — 登录凭证模型（仅模型，存储实现不在 Core）

## 后续计划

- PR2：从 `MijiaDevice` 拆纯 DTO 进 Core，展示状态留桌面
- PR3：存储/遥测/第三方接口化，`MijiaAuth` / `MijiaClient` / `CameraCloudClient` 进 Core
- PR4：安卓壳（Avalonia 12）最小登录闭环

## 验收

桌面行为不变为验收线：每步抽离 PR 须 CI verify（构建 + 测试）全绿后才合并。

<!-- CI 触发确认 -->
