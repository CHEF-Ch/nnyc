# nnyc

nnyc 是一个远程桌面和游戏串流整合包，主要工作是安装整合、配对流程和少量前端定制。串流客户端使用 [Moonlight](https://moonlight-stream.org/)，Windows 被控端使用 [Sunshine](https://github.com/LizardByte/Sunshine)，跨网连接可接入 [EasyTier](https://easytier.cn/)。Android 手机和平板可以控制 Windows 电脑，Windows 控制端基于 Moonlight Qt。

## 快速开始

1. 在 Windows 运行 `nnyc-setup-win-x64.exe`。如果这台电脑要作为被控端，勾选「安装 Sunshine，允许控制本机」，按 Windows 提示确认管理员授权。
2. 在 Android 手机或平板安装 `nnyc-*-android.apk`。通过浏览器或文件管理器打开安装包时，Android 可能要求授权该应用安装 APK。
3. 在 Windows 打开「允许控制本机 → 开始扫码配对」。在 Android 点击「添加设备 → 扫码添加主机」，扫描后在 Windows 确认对应请求。配对后点击「打开桌面」即可进入串流。

安装包内含已签名的 [Sunshine 2026.914.233613](https://github.com/LizardByte/Sunshine/releases/tag/v2026.914.233613)、[Moonlight Qt 6.2.0](https://github.com/moonlight-stream/moonlight-qt/releases/tag/v6.2.0) 和运行所需的 .NET 组件。已有 Sunshine 的设置、账号和配对会保留。新部署会尝试初始化 Sunshine 管理账号，凭据保存在当前 Windows 用户的凭据管理器。已有账号首次配对时可能需要在电脑登录一次。

### 防火墙与跨网连接

- **同一专用子网**。安装时的「自动配置防火墙」会为 Sunshine 串流和设备工具补齐规则，已有 Sunshine 也可以使用此选项修复。也可以在主机页打开「防火墙 → 修复专用网络规则」。
- **公用网络或跨子网**。在主机页先选择控制端访问的本机地址，再打开「防火墙」，保存获准的手机或平板 IP，或学校允许的来源网段。支持 IPv4 和 IPv6，本机地址与名单须使用相同的 IP 版本。写入规则需要管理员授权。
- **更换网络**。规则按本机地址和已保存的来源名单匹配。控制端更换网络后，如果新地址落在名单之外，需要更新名单。两端还需要有可达的网络路径。组网后可以用固定的虚拟地址，防火墙只需批准一次该控制端的组网地址。

管理界面端口不在放行范围内。设备工具使用 TCP `48091`。校园网限制仍以学校的网络管理规定为准。

### EasyTier 备用连接

1. Windows 在整合安装器里勾选「安装 EasyTier」，或在「允许控制本机」页面点击 EasyTier。Android 在「设置 → 高级 → EasyTier」从随附的 ARM64 安装包安装，随后按 Android 提示授权 VPN。
2. 两端在 EasyTier 中加入同一个虚拟网络。Windows 在「允许控制本机 → 防火墙」点击「授权 EasyTier 串流」，确认管理员授权。nnyc 会根据检测到的 EasyTier 网卡和网段配置 Sunshine 规则。若有多个 EasyTier 地址，可先从主机地址列表选择目标。
3. Windows 以校园地址生成配对邀请。用 Android nnyc 扫码后，应用会在 Sunshine 配对确认并核对证书后保存备用地址。已配对设备可以从首页「添加设备」扫码刷新备用地址。校园网探测不可达时，nnyc 才使用备用地址。

若手机和平板已在组网中，换 Wi‑Fi 后仍使用其 EasyTier 地址。也可在原主机卡片中手动填写或移除备用地址。Windows 的「授权 EasyTier 串流」只管理显示名称以 `nnyc EasyTier` 开头的规则，可在 Windows 防火墙高级设置中按名称撤销。使用旧版 Android 时，可继续在「显示手动地址码」添加地址并使用数字 PIN。

随附组件使用 [EasyTier 2.6.4](https://github.com/EasyTier/EasyTier/releases/tag/v2.6.4)，对应源码及许可见 [上游源码](https://github.com/EasyTier/EasyTier/tree/v2.6.4) 和 [LGPL-3.0](https://github.com/EasyTier/EasyTier/blob/v2.6.4/LICENSE)。组网地址可达性取决于两端的 EasyTier 配置以及网络连通性。备用路径可用时，nnyc 继续使用 Sunshine 与 Moonlight 的原有串流协议。

### 开发目标：首次配对自动组网

以下为开发目标，尚未实现。

- Windows 与 Android 的 nnyc 直接管理 EasyTier，Android 用户只需安装一个应用。
- 同一份一次性配对邀请同时完成私有组网：nnyc 创建凭据、登记已批准的控制器并保存配置，用户只需扫码并确认系统弹窗。
- 优先走校园网直连；两端都不可达时，需要一台已授权的可达节点负责引导。连接方式按实际诊断报告直连或中继，无法建立路径时说明缺少的环节。
- 组网配置在重启后保留，并可移除控制器成员。

### 扫码、PIN 与设备管理

- 在 Windows 点击「开始扫码配对」生成两分钟有效的邀请。在 Android 扫描二维码或粘贴邀请，再在电脑的邀请窗口点「允许」。已添加但尚未配对的主机可直接从「使用配对邀请」打开相机。普通地址码用于添加地址。
- 使用数字 PIN 时，先在 Android 点主机并打开「使用数字 PIN」，再在 Windows 点「输入控制端 PIN」。窗口会等待请求，核对设备后输入 Android 显示的四位 PIN。
- Windows 可以从主机地址选择器选用有线、Wi‑Fi、IPv6 或 VPN 地址。已有配对的另一台设备可在原控制端断开后恢复串流。
- 如已有 Sunshine 服务的公开证书无法读取，可由管理员把公开 `cacert.pem` 导出到 `%LOCALAPPDATA%\nnyc\sunshine-public-cert.pem`。nnyc 会核对证书再调用本机管理接口。

## 串流与主机功能

- **手机和平板**。手机窄屏采用单列设备卡。短横屏的画质与隐私屏详情会优先在浮窗左侧展开，空间不足时在原浮窗中进入详情，点「返回」回到控制页。平板保留宽屏布局。
- **串流控制**。浮窗提供键盘、常用组合键、触控板、绝对指针、性能统计和重连。原生多点触控取决于主机支持。分辨率、帧率、码率和声音设置按主机保存，重连后生效。
- **隐私屏保**。开启后按主机记忆，后续连接自动启用。实体屏覆盖画面，串流继续显示桌面及鼠标。可按需开启「断开后锁屏」。
- **文件传输**。在配对主机的「设备工具」里上传或下载文件。Windows 默认共享安装目录下的 `shared` 文件夹，可在主机端更换。下载可逐级浏览共享目录下的文件夹并分页显示，根目录下载仍兼容旧版电脑端。使用期间请保持 Windows 的「允许控制本机」运行。
- **被控端静音**。Android 可以请求关闭主机扬声器。要让电脑静音时控制端仍有声音，Sunshine 需要可用的 [虚拟音频端点](https://docs.lizardbyte.dev/projects/sunshine/v2026.914.233613/md_docs_2configuration.html#virtual_sink)。

主机功能、行为边界和配置位置见 [Windows 主机功能说明](windows/HOST-FEATURES.md)。校园网验证记录见 [Phase 0 报告](PHASE-0.md)。

## 构建与测试

克隆仓库后初始化子模块。Android 使用 JDK 17、Gradle Wrapper 和 `app/build.gradle` 中声明的 Android SDK 与 NDK 版本。Windows 使用 .NET 8 SDK。

```powershell
git submodule update --init --recursive
.\gradlew.bat :app:assembleNonRootDebug
dotnet publish windows/NnycHost/NnycHost.csproj -c Release -r win-x64 --self-contained false -p:PublishSingleFile=true -p:DebugType=None -p:DebugSymbols=false
.\tests\run-regressions.ps1
```

Windows 的框架依赖构建需要 .NET 8 Desktop Runtime。打包集成安装器时，将参数替换为固定版本的官方 Sunshine x64 MSI 和 Moonlight Qt x64 ZIP 的路径。

```powershell
.\windows\Build-Installer.ps1 -SunshineMsi <MSI路径> -MoonlightPortable <ZIP路径> -OutputDirectory <输出目录>
```

本地 Windows 整合安装器可附加 `-EasyTierSetup <EasyTier 2.6.4 Windows x64 安装包路径>`。Android 预览构建可附加 `-PnnycEasyTierAssets=<目录>`，目录中提供固定版本的 `easytier.apk` 与上游的 `EasyTier-LICENSE.txt`。两端打包都会校验原版组件的 SHA-256。

制作随附中山大学校园网预设的公开 Windows 安装包时，传入 `-CampusFirewallPreset <名单文件路径>`，并在 `AndroidDev/starter-screensavers/` 放入两张初始屏保。名单为逗号或换行分隔的 IPv4 地址或网段。打包脚本会先检查名单和两张屏保是否已编入安装包，通过后才输出文件。预设需要在 Windows 主机页主动载入并经管理员授权保存。

Windows 内嵌组网的开发构建可传入 `-EasyTierCoreZip <EasyTier 2.6.4 Windows x64 官方核心 ZIP 路径>`。安装包校验归档后，可以用 `--prepare-easytier-core <绝对目录>` 提取并校验核心和诊断工具。这是自动组网的构建入口，首次扫码组网仍在开发。

Android EasyTier ARM64 原生库可在 Linux 或 WSL 使用固定版本上游源码构建。准备 Rust 1.95 的 `aarch64-linux-android` 目标、Linux NDK r29 和 `protoc`，再运行以下命令。输出包括两个 JNI 运行所需的 ARM64 库和 EasyTier 许可证。此构建用于内嵌组网验证。脚本会在源码副本内应用设备凭据模式补丁，保留 Android 配置中无主网络密码的独立凭据身份。

```bash
bash tools/build-easytier-android.sh /path/to/EasyTier-2.6.4 /path/to/android-ndk-r29 /path/to/output
```

构建 Android 调试 APK 时传入 `-PnnycEasyTierNativeDir=<输出目录>`，即可把 ARM64 原生库和许可证编入同一个 APK。此选项用于验证内嵌组网，配对时启动 Android VPN 的流程仍在开发。

回归脚本包含主 APK 构建、手机浮窗尺寸、输入、画质降档和 Windows 主机测试。依赖已缓存时可加 `-Offline`。本地参考截图 `fig/` 与 SDK、打包目录 `AndroidDev/` 已加入 `.gitignore`。构建 Windows 安装包时会把 `AndroidDev/starter-screensavers/` 中的图片编入初始图库。

## 上游与许可证

Android 客户端基于 [Moonlight Android](https://github.com/moonlight-stream/moonlight-android)，遵循 [GPL-3.0](LICENSE.txt)。原版 Android 客户端可从 [Google Play](https://play.google.com/store/apps/details?id=com.limelight)、[Amazon Appstore](https://www.amazon.com/gp/product/B00JK4MFN2)、[F-Droid](https://f-droid.org/packages/com.limelight) 或其 [GitHub Releases](https://github.com/moonlight-stream/moonlight-android/releases) 下载。上游讨论见 [Moonlight Discord](https://moonlight-stream.org/discord)，翻译见 [Weblate](https://hosted.weblate.org/projects/moonlight/moonlight-android/)。

感谢上游作者 [Cameron Gutman](https://github.com/cgutman)、[Diego Waxemberg](https://github.com/dwaxemberg)、[Aaron Neyer](https://github.com/Aaronneyer) 和 [Andrew Hennessy](https://github.com/yetanothername)。Moonlight 由凯斯西储大学的学生发起，最初是 MHacks 的项目。
