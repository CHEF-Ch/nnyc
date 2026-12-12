# 被控端功能开发状态

## 防火墙

安装时启用「自动配置防火墙」，安装器会补齐同一专用子网的 Sunshine 和设备工具规则。已有 Sunshine 的机器可以用此选项修复规则。Windows 主机页的「防火墙」也可随时修复，无需卸载。校园公用网络或跨子网时，可在主机页先选择 Pad 访问的本机地址，再保存获准的控制端 IP 或网段。名单按本机地址保存，使用 Windows 管理员权限写入。校网禁止的连接仍受校网限制。

使用随附中山大学校园网预设的 Windows 安装包时，先在「允许控制本机」中选择客户端访问的 IPv4 地址，再打开「防火墙 → 载入中山大学校园网预设」。预设会并入编辑框中的现有地址。确认后选择「保存允许的控制端地址」，通过管理员授权写入 Sunshine 串流和设备工具的规则。预设覆盖名单列出的来源。

## 声音

安卓设备可以单独保存「被控端声音」选项。重新连接时通过 Moonlight 已有的会话参数请求主机静音或两端播放。继续把声音送到控制端需要 Sunshine 可用的虚拟音频端点。当前主机暂未发现这样的端点。参考 [Sunshine 音视频配置](https://docs.lizardbyte.dev/projects/sunshine/v2026.914.233613/md_docs_2configuration.html#audiovideo)。

## 黑屏与隐私屏

启动「允许控制本机」时会启用设备工具，主机页按钮显示监听状态。设备工具窗可用「隐藏窗口」保持后台运行，运行状态会显示实际监听的地址和端口。点窗口右上角的关闭按钮或「暂停设备工具」会停止监听，暂停后的状态提示可点「启用设备工具」重新开启监听。

电脑运行 nnyc 的「允许控制本机」后，Pad 可从「串流浮窗 → 会话 → 隐私屏保」直接开启或关闭。开关按主机记忆，下次建立串流后自动启用。屏保随当前串流保持开启。该菜单的「断开后锁屏」按主机保存，默认关闭。开启后，隐私屏生效时退出串流会请求锁定 Windows，意外断连会在约 60 秒后锁定。Windows 确认进入锁屏后才撤下屏保。关闭该选项时，断开串流会恢复显示。串流中手动关闭隐私屏会保持 Windows 解锁。

Windows 的 Win+L 可锁定电脑。串流重连后的解锁由 Windows 登录界面处理。

Pad 的设备菜单提供「屏保图库」，可添加 PNG 或 JPEG 图片，单张上限 16 MiB。图片保存在 Windows 安装目录旁的 `screensavers` 文件夹。「更换屏保」会显示缩略图，点图即可选择，带边框的是当前屏保。有图时默认使用图库第一张，空图库使用纯色遮挡。若从串流菜单打开图库添加文件，当前串流会结束。

在本机的 `AndroidDev/starter-screensavers` 放入 PNG 或 JPEG，运行 Windows 打包脚本时会把这些图片编入初始图库。该目录被 Git 忽略。已有同名文件只显示一张，现有屏保选择继续保留。

屏保覆盖 Windows 当前显示区域，并通过 Windows API 从支持该功能的捕获中排除。系统级安全桌面及其他置顶程序可能影响覆盖效果。[Windows 捕获排除 API](https://learn.microsoft.com/en-us/windows/win32/api/winuser/nf-winuser-setwindowdisplayaffinity)

屏保开启时隐藏本机的 Windows 系统指针。串流画面用屏保下方的穿透图层显示当前指针，屏保撤下时恢复系统指针。主机异常退出时，随屏保启动的恢复进程会尝试恢复指针。

完整物理熄屏仍需单独验证虚拟输出拓扑。配置生成逻辑只接受已验证的虚拟显示目标，并保留全员断开后的恢复选项。参考 [Sunshine 显示配置](https://docs.lizardbyte.dev/projects/sunshine/v2026.914.233613/md_docs_2configuration.html#dd_configuration_option)。

## 主机配对与跨网连接

「开始扫码配对」默认保留普通邀请。勾选「同时授权跨网连接」后可使用组合邀请。选定 IPv4 地址并验证主机证书后，控制端优先直连。普通地址不可达时由 EasyTier 引导连接。旧控制端可使用「组网管理」生成原版邀请。PIN、手动地址码和独立 EasyTier 在「高级选项」中。

「检查配对」只读本机 Sunshine 配对状态，按证书指纹统计重复与停用记录。设备工具拒绝证书重复或已停用的客户端。配对记录和组网成员需要分别管理。

## 文件传输

1. 电脑保持「允许控制本机」运行。设备工具自动启动。共享目录不可用时仍可处理隐私屏与组网请求。首次浏览或上传时才创建目录，默认共享 nnyc 程序旁的 `shared` 目录。可在电脑的「Pad 设备工具」中更换本次运行的共享目录或暂停。
2. 在 Android 打开已配对主机的「设备工具」。共享文件页支持路径栏、后退、返回上一级和刷新。点击「共享文件」或路径栏中的根目录，可重新读取电脑当前共享目录。文件行上的「下载」会先校验文件，再打开系统的保存对话框。上传通过工具栏进入文件选择器，文件会发送到共享根目录。当前传输状态和重试显示在页底，完成的操作在「传输记录」里按主机保存。
3. 串流中可直接从悬浮菜单操作隐私屏。在 Sunshine 禁用或移除配对后，该设备后续无法连接工具。

设备工具跟随主机窗口选择的地址，切换后保留共享目录和暂停状态。隐私屏生效期间会阻止重绑。内嵌 EasyTier 另通过本机回环地址访问同一服务。设备工具使用 TCP 48091 和双向 TLS。Windows 从本机 Sunshine 配对名单验证 Android 已有的客户端证书。Android 在第一次连接时记住对应主机的工具证书，后续检查证书是否相同。工具证书保存在当前 Windows 用户的个人证书存储区。更换 Windows 用户或重装系统导致工具证书变化时，可通过移除并重新添加主机清除 Android 的记录。Windows 防火墙规则按实际连接范围配置。共享根目录可在电脑端选择，例如 Desktop。已配对的设备可浏览所选根目录及普通子目录，单文件上限为 256 MiB。隐藏和系统项目、目录联接及符号链接不显示。旧版两端仍可互传根目录文件。

## 参考实现

- [Foundation 文件映射会话](https://github.com/AlkaidLab/foundation-sunshine/blob/ffeb42062f2f0dd832298084ebc935f523e21da1/src/file_mapping/file_mapping_ws_session.cpp) 把单次授权和会话吊销与数据传输分开。[Moonlight V+ 剪贴板同步](https://github.com/qiin2333/moonlight-vplus/blob/5165d0e596145407071dcfd99842292d64fc548e/app/src/main/java/com/limelight/nvstream/input/ClipboardSyncManager.kt) 将大对象交给 HTTPS 通道。nnyc 的文件工具使用明确的选取操作，不自动同步剪贴板。
- [Rubylight 共享目录](https://github.com/RamazanKara/Rubylight/blob/7c9e47ad70fe793cf91abe1b48d5c01436b06531/rust/windows/io/src/shared_folder.rs) 与 [Nightjar 安卓文件界面](https://github.com/RamazanKara/nightjar/blob/8a2a6b08c82375bb28628b8b3a84b70ef9a8e0eb/app/src/main/java/com/limelight/files/FileTransferActivity.java) 提供了目录边界、独立文件页面和进度生命周期的参考。
