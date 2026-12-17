# Win2HomePod 虚拟播放设备

Windows 11 x64 的单路 WaveRT 播放设备。硬件 ID 为 `ROOT\Win2HomePod`，服务名为 `Win2HomePod`。它与 VB-CABLE、Voicemeeter 和具体播放器无关。

**发布状态**　驱动可以生成 SYS、INF 和未签名的 CAT。尚未完成微软签名、内核加载、实体机播放和卸载测试。目录名中的 `unsigned` 表示开发产物，请勿作为用户安装包发布。不要在日常使用的电脑上降低驱动签名要求。

## 工作方式

```text
应用共享模式输出
    ↓
Windows 音频引擎 → Win2HomePod 虚拟扬声器
    ↓ WASAPI 回环
Win2HomePod 桌面程序 → Nyx Refrain → HomePod
```

- 驱动在 PortCls 上注册一个 WaveRT 播放筛选器和一个扬声器拓扑。它接受 44.1 或 48 kHz 的双声道 16 位 PCM。播放时钟按完整的立体声帧前进，保留不足一帧的余量。
- 音量和静音由 Windows 的软件混音器处理。驱动不创建虚拟麦克风，不生成测试音，不保存音频，不处理网络通信。
- 桌面端通过端点自定义属性或底层设备接口名称识别设备。用户可以重命名 Windows 中的扬声器。若同时安装了 VB-CABLE，优先选中本驱动。
- 自动模式在收到 AirPlay 第一份有效发送统计后才切换默认播放设备。指定设备模式只监听该端点。该设备没有本地物理输出，断开后要将播放应用路由回普通设备。
- WDK 部分由微软 [SimpleAudioSample](https://github.com/microsoft/Windows-driver-samples/tree/d65f6bb4041fa74f969e78ce2cfc230a71e824b4/audio/simpleaudiosample) 精简修改而来，见 [MS-PL](PortCls/LICENSE)。网络端不需要管理员权限。

## 编译与检查

准备 Windows 11 x64、Visual Studio 2022 的桌面 C++ 工具、MSVC v143 和 Windows 11 SDK。在仓库根目录运行以下 PowerShell 命令。

```powershell
.\Driver\build-driver.ps1
.\build.ps1 -Test -Package
```

驱动脚本会下载并核对 NuGet 上的 Microsoft.Windows.WDK.x64 和 Microsoft.Windows.SDK.CPP 10.0.26100.6584。压缩包放在忽略提交的 `packages` 目录。需要代理时可用 `-Proxy` 指定。编译器以 x64 内核模式生成驱动，链接 KMDF 1.33 和 PortCls。构建不注册设备，不写系统音频设置。

| 产物 | 用途 |
| --- | --- |
| `bin\driver-unsigned\Win2HomePod.sys` | 内核模块 |
| `bin\driver-unsigned\Win2HomePod.inf` | 设备、服务、播放接口和识别属性 |
| `bin\driver-unsigned\Win2HomePod.cat` | 文件目录，生成时未签名 |
| `obj\driver\Win2HomePod.pdb` | 与该次构建匹配的调试符号 |
| `bin\Win2HomePodDevice.exe` | 设备管理工具，在完整发行包中与已签名的驱动文件放在一起 |

构建会执行时钟的编译期断言、InfVerif 的 Windows 驱动及硬件提交检查、ApiValidator、Inf2Cat，以及未签名包拒绝测试。桌面测试使用内存中的设备列表模拟新驱动、两种驱动共存、端点改名和无驱动的情况。以上检查不能代替 Windows 硬件实验室工具包测试。

## 发布和安装

正常分发到 Windows 11 需要符合[微软内核模式驱动签名策略](https://learn.microsoft.com/windows-hardware/drivers/install/kernel-mode-code-signing-policy--windows-vista-and-later-)。发布者需要通过 Windows 硬件开发者计划办理签名。生产发行应规划 Windows HLK 验证并参考[微软的驱动签名选项](https://learn.microsoft.com/windows-hardware/drivers/dashboard/driver-signing-offerings)。请不要把证书、密钥或账号凭据加入仓库。

取得与当前源码版本对应的微软签名驱动包后，将返回的 SYS、INF、CAT 三个文件放在同一目录，保持文件名和内容不变。在仓库根目录执行以下命令。

```powershell
.\build.ps1 -Test -Package -SignedDriver .\packages\signed
```

脚本核对 INF 文件，调用 SignTool 按内核策略检查目录签名及 INF 和 SYS 的成员关系，复制到暂存目录后再次校验，并在生成压缩包前调用 SetupAPI 做只读签名检查。通过后生成 `bin\Win2HomePod-win-x64-device.zip`。普通 `-Package` 只生成不含驱动的便携包。

在测试机退出桌面程序，双击完整包中的 `Device\Win2HomePodDevice.exe`，按照提示确认。工具先验证 INF 的媒体设备类别和签名。批准安装后，先将包加入驱动存储，再注册根设备并绑定驱动。如果绑定失败，尝试回滚这次创建的设备节点。再次运行可以移除匹配该硬件 ID 的设备节点，驱动包会保留在 Windows 驱动存储中。工具不会移除其他音频软件。

只读参数 `--check` 在 INF 签名验证通过时返回 0，验证未通过时返回 2。`--status` 在找到设备节点时返回 0，未找到时返回 3。这两个参数不触发安装或提权。设备节点存在并不代表驱动加载正常。

## 签名后的实机验收清单

- 使用独立测试机，记录原默认播放、通讯和录音设备。确保没有 VB-CABLE，保持 Windows 的正常签名和内存完整性设置。
- 检查设备管理器中的驱动状态、Windows 声音设置中的单个播放端点，以及没有新增录音端点。检查重启和睡眠恢复。
- 通过共享模式分别播放 44.1 和 48 kHz 的低电平立体声音频，检查 WASAPI 采集、左右声道、静音和音量。确认信号不会被写入磁盘。
- 在真实 HomePod 上测试连接、取消、断网、重新连接、退出、用户中途主动切换输出和默认播放设备恢复，确认通讯角色不受影响。
- 测试卸载、重装、禁用、设备重命名和与 VB-CABLE 并存，检查其他驱动和设备状态。完成目标系统的驱动验证及 HLK 测试后再发布。
