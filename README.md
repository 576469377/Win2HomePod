# Win2HomePod

在 Windows 上通过局域网把电脑声音送到 HomePod。无需安装额外声卡就可以同步播放。配合可用的虚拟播放设备，连接后能把跟随系统默认输出的应用一起切到音箱，断开时恢复之前的播放设备。

![Win2HomePod 中文界面，使用模拟的虚拟播放设备](docs/preview.png)

*预览图使用模拟设备，实际选项以 Windows 已加载的播放设备为准。*

**当前为 0.2.0 开发预览版，目标平台为 Windows 11 x64。** 仓库新增独立的 [Win2HomePod 虚拟声卡](https://github.com/576469377/Win2HomePod/tree/main/Driver)。驱动已编译并通过 WDK 静态检查，尚未取得微软签名，普通便携包不会安装该驱动。WASAPI 采集和模拟接收端的 AirPlay 2 加密静音传输已在本地测试。驱动加载、默认设备的实机切换和真实 HomePod 播放仍待验证。

## 第一次连接

1. 让电脑和 HomePod 接入同一个能互相访问的局域网。在 Apple「家庭」中确认音箱允许这台电脑访问。当前传输引擎使用临时配对，暂不支持输入密码或 PIN。
2. 启动 `Win2HomePod.exe`。从列表选音箱并核对名称和地址，或输入 IPv4 地址。也可以写成 `192.168.1.20:7000`。
3. 在「电脑声音」选择播放方式。第一次建议降低音源音量，先在没有通话的情况下测试。
4. 点击「连接并切换输出」或「连接音箱」。程序等到引擎报告已发送数据包后才开始采集，通常要等几秒。搜索和启动不会自动投放。
5. 最小化后可以在通知区域双击图标恢复窗口。按 Esc、点击「断开连接」、从托盘断开或关闭窗口都可以停止。已经缓冲到音箱的声音可能还会短暂播放。

## 播放方式

| 电脑声音 | 连接后的行为 | 需要注意 |
| --- | --- | --- |
| 切换系统输出 · Win2HomePod | 临时切换到独立虚拟播放设备，断开后恢复原输出 | 需要已加载的 Win2HomePod 驱动，无需 VB-CABLE |
| 仅此设备 · Win2HomePod | 只发送路由到虚拟声卡的音频，保留 Windows 默认输出 | 在 Windows 音量合成器里给游戏或浏览器单独选输出 |
| 切换系统输出 · VB-CABLE | 将 Windows 默认播放设备临时切到 CABLE Input，从该设备采集声音并发送到音箱 | 只对跟随系统默认输出的应用生效。请先确认通话和录音软件没有在用 CABLE Output |
| 同步播放 · 系统默认输出 | 采集连接时的默认播放设备，保留本地声音 | 后续切换设备需重新连接 |
| 指定播放设备 | 同步该设备上的声音，如 Voicemeeter Input | 适合已有调音台的用户 |
| 仅 QQ 音乐 · 测试 | 采集 QQ 音乐进程及其子进程，保留本地声音 | 先打开播放器。此选项用于单应用排查 |

客户端优先识别独立声卡。已安装 [VB-CABLE](https://vb-audio.com/Cable/) 的用户也可继续使用原来的 `CABLE Input (VB-Audio Virtual Cable)`。两个设备都没有时，默认使用同步播放。Windows 的声音设置中选择电脑播放设备，在本程序中选择目标音箱。

只有带签名驱动的完整包才有 `Device` 目录。使用这种包时，先退出主程序，运行 `Device\Win2HomePodDevice.exe`，确认安装并检查 Windows 默认输出，然后启动主程序。再次运行设备管理工具可以移除设备。虚拟设备本身不会在本地放音，未连接时请把 Windows 默认输出保留在耳机或扬声器上。

切换模式只请求更改普通播放和多媒体播放角色，不设置默认通讯设备。程序会尝试在断开时恢复原设备，保留你在连接期间手动选择的新设备。该功能使用 Windows 的非公开 IPolicyConfig 接口，部分系统可能不可用。强制结束程序、断电或原设备被拔出后，如声音未恢复，请在 Windows 声音设置中重新选择原输出。

**播放器已固定到 Voicemeeter 时**，把播放器改为共享模式的「默认输出设备」，让声音跟随系统切换。若想保留原有路由，直接选对应的 Voicemeeter 播放设备做同步播放。独占模式、ASIO、受保护内容和一些固定使用特定设备的应用可能无法采集。

## 音量、延迟与隐私

- 连接时引擎会向音箱请求 25% 的初始音量。窗口中的滑块独立调节发送信号，初始 45%，不会改本地音量。当前版本不会还原音箱连接前的音量。最初一秒渐入，限制信号峰值，检测到持续过强的输入后停止发送。这些处理不能保证实际声压。
- 使用 WASAPI 共享回环，Windows 将音频转换为 44.1 kHz、16 位、双声道 PCM 交给发送引擎。上游使用 96 或 192 kHz 时也会转换。程序不会重设系统采样率。
- 默认均衡模式。网络不稳时可选稳定，视频可以试低延迟。网络、发送缓冲和音箱都会引入延迟，不建议用于竞技游戏听声定位或实时监听。
- 只采集所选播放源，程序没有麦克风采集或录音保存功能。系统输出可能包含通知、通话及任何混入该设备的音频。请核对目标设备，只在可信网络上使用。Nyx Refrain 可能在本机缓存发现过的设备。
- 搜索不到音箱时，检查网络隔离、VPN、mDNS 和防火墙的专用网络权限。可用手动地址跳过发现。显示「已连接」表示引擎开始发送数据包，无法确认音箱实际声压。
- 本项目为独立社区软件，与 Apple 无隶属关系。

## 从源码构建

准备 Visual Studio 2022 的「使用 C++ 的桌面开发」、MSVC v143、Windows 11 SDK、Roslyn C# 编译器、.NET Framework 4.8 和 7-Zip。使用 Windows PowerShell 5.1 在仓库根目录运行。

```powershell
.\build.ps1 -Test -Package
```

脚本下载固定版本的 [Nyx Refrain 0.9.5](https://github.com/pStrikeZ/Nyx-Refrain/releases/tag/v0.9.5)，验证 SHA-256 后用 7-Zip 解出命令行引擎和许可文件，不运行安装器。已有安装包时用 `-Archive` 指定路径，7-Zip 未加入 PATH 时用 `-SevenZip` 指定 7z.exe。输出为 `bin\Win2HomePod.exe` 和 `bin\Win2HomePod-win-x64.zip`。分发时请保留完整目录。

测试需要可用的默认播放设备和桌面会话。`-Test` 会执行局域网发现、本机静音采集、模拟默认设备切换、连接异常与 UI 测试，不向发现的音箱发送音频，不实际切换默认设备。可用 `-Preview` 指定界面截图的 PNG 输出路径。

- [Audio](https://github.com/576469377/Win2HomePod/tree/main/Audio) 包含 WASAPI 回环、音量处理和默认设备切换。
- [Sender.cs](https://github.com/576469377/Win2HomePod/blob/main/Sender.cs) 管理发现、配对进程、音频管道和状态。
- [App.cs](https://github.com/576469377/Win2HomePod/blob/main/App.cs) 与 [Main.xaml](https://github.com/576469377/Win2HomePod/blob/main/Main.xaml) 实现桌面窗口和托盘。
- [Tests.cs](https://github.com/576469377/Win2HomePod/blob/main/Tests.cs) 是无需额外测试框架的本地测试入口。

## 许可

应用与构建工具使用 [MIT 许可证](LICENSE)。基于微软示例的 `Driver/PortCls` 代码使用 [MS-PL](https://github.com/576469377/Win2HomePod/blob/main/Driver/PortCls/LICENSE)。传输引擎和驱动信息见 [第三方说明](THIRD_PARTY.md)。
