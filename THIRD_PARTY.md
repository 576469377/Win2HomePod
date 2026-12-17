# 第三方说明

## Nyx Refrain

[Nyx Refrain](https://github.com/pStrikeZ/Nyx-Refrain) 由 pStrikeZ 和贡献者开发，使用 MIT 许可证。Win2HomePod 通过子进程和标准输入调用其命令行引擎，处理局域网发现、AirPlay 2 配对与音频传输。仓库不存放该引擎的二进制文件。

- [Windows x64 上游发行版 0.9.5](https://github.com/pStrikeZ/Nyx-Refrain/releases/tag/v0.9.5)
- 安装包 SHA-256 为 `87a33a533d3f1aa6eb14a1acd58473c57ebe6e5056e37d1b7884c61ea2edaa19`
- nyxr.exe SHA-256 为 `e5d95a4df9fb90853614350e07be2cc958a843e62d494106cba8bd92287ef468`

便携包内的 `engine` 文件夹包含原版 nyxr.exe，以及随上游发布的 LICENSE、NOTICE 和 LICENSE-fluentui-emoji。请在再分发时保留这些文件。Win2HomePod 的窗口插图和图标由本项目绘制。

## Windows 音频

音频回环使用 [Microsoft WASAPI](https://learn.microsoft.com/windows/win32/coreaudio/loopback-recording)。可选的系统输出切换功能使用未公开的 IPolicyConfig 接口，参考了[接口定义](https://docs.lizardbyte.dev/projects/sunshine/v2026.906.222525/PolicyConfig_8h.html)。

## Win2HomePod 虚拟声卡

`Driver/PortCls` 基于 Microsoft [SimpleAudioSample](https://github.com/microsoft/Windows-driver-samples/tree/d65f6bb4041fa74f969e78ce2cfc230a71e824b4/audio/simpleaudiosample)，保留 Microsoft 的版权声明，使用 [Microsoft Public License](https://github.com/576469377/Win2HomePod/blob/main/Driver/PortCls/LICENSE)。本项目修改了播放拓扑、支持的音频格式、时钟和流生命周期，删除采集端点、测试音及保存音频的路径。包含该驱动的发行包需保留 `Device/LICENSE`。

构建使用微软提供的 Windows SDK 和 Windows Driver Kit，工具本身不随软件分发。

[VB-CABLE](https://vb-audio.com/Cable/) 是 VB-Audio 的独立软件。客户端可以兼容已安装的 VB-CABLE，不分发该软件，独立虚拟声卡的构建和运行也不依赖它。
