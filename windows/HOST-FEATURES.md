# 被控端功能开发状态

## 声音

安卓设备可以单独保存「被控端声音」选项。重新连接时通过 Moonlight 已有的会话参数请求主机静音或两端播放。继续把声音送到控制端需要 Sunshine 可用的虚拟音频端点。当前主机暂未发现这样的端点。参考 [Sunshine 音视频配置](https://docs.lizardbyte.dev/projects/sunshine/v2026.914.233613/md_docs_2configuration.html#audiovideo)。

## 黑屏与隐私屏

Pad 串流浮窗的「会话 → 隐私屏保预览」可试开 20 秒。确认 Pad 能看到画面并且可以操作后，可保留 15 分钟。Pad 可主动关闭，退出该次串流时也会尝试关闭。如果控制链路断开，主机到时自行撤下；本机快捷键 Ctrl+Alt+P 可随时退出。

预览在 Windows 活动显示区域显示屏保，使用 [Windows 捕获排除 API](https://learn.microsoft.com/en-us/windows/win32/api/winuser/nf-winuser-setwindowdisplayaffinity)，并在 Windows API 报告失败时撤销。是否能继续串流取决于 Sunshine 的实际捕获后端。请用真实串流验证本地遮挡、Pad 画面、输入和退出恢复。系统级安全桌面及其他置顶软件可能影响遮挡。

完整物理熄屏仍需单独验证虚拟输出拓扑。配置生成逻辑只接受已验证的虚拟显示目标，并保留全员断开后的恢复选项。参考 [Sunshine 显示配置](https://docs.lizardbyte.dev/projects/sunshine/v2026.914.233613/md_docs_2configuration.html#dd_configuration_option)。

## 文件传输

1. 电脑打开「允许控制本机 → 设备工具授权」，在可达的主机地址上选一个专用共享目录。
2. Pad 打开同一台主机卡片的齿轮菜单，选择「设备工具」，扫描电脑的单次授权码。上传由 Android 文件选择器授予读取权限，下载先在应用缓存核验，再由系统选择保存位置。
3. 电脑关闭授权窗口或点「停止共享并撤销」，都会撤销访问。重新启用会生成一组新的授权信息。

设备工具通过独立 TLS 监听绑定电脑选定地址，默认 TCP 48091。授权码在五分钟内消费一次，扫码关联证书指纹，后续每次请求都校验设备授权。Windows 防火墙规则需按实际连接范围单独配置，程序不创建规则。接收单文件上限 256 MiB，不覆盖同名文件。共享仅包括所选目录的顶层普通文件，文件收发独立于视频串流。

## 参考实现

- [Foundation 文件映射会话](https://github.com/AlkaidLab/foundation-sunshine/blob/ffeb42062f2f0dd832298084ebc935f523e21da1/src/file_mapping/file_mapping_ws_session.cpp) 把单次授权和会话吊销与数据传输分开。[Moonlight V+ 剪贴板同步](https://github.com/qiin2333/moonlight-vplus/blob/5165d0e596145407071dcfd99842292d64fc548e/app/src/main/java/com/limelight/nvstream/input/ClipboardSyncManager.kt) 将大对象交给 HTTPS 通道。nnyc 的文件工具使用明确的选取操作，不自动同步剪贴板。
- [Rubylight 共享目录](https://github.com/RamazanKara/Rubylight/blob/7c9e47ad70fe793cf91abe1b48d5c01436b06531/rust/windows/io/src/shared_folder.rs) 与 [Nightjar 安卓文件界面](https://github.com/RamazanKara/nightjar/blob/8a2a6b08c82375bb28628b8b3a84b70ef9a8e0eb/app/src/main/java/com/limelight/files/FileTransferActivity.java) 提供了目录边界、独立文件页面和进度生命周期的参考。
