# Wick

**在 Windows 11 任务栏查看鼠标、键盘、麦克风和蓝牙耳机的电量。** Wick 只占一个位置，优先显示快没电的设备。悬停查看全部，滚动切换设备，点击查看电量历史。

[**下载 Wick v0.4.27 · Windows x64**](https://github.com/m4iii/Wick/releases/download/v0.4.27/Wick-0.4.27-win-x64.zip)　·　[SHA-256 校验文件](https://github.com/m4iii/Wick/releases/download/v0.4.27/Wick-0.4.27-win-x64.zip.sha256)　·　[更新说明](https://github.com/m4iii/Wick/releases/tag/v0.4.27)　·　[使用指南](docs/guide.md)　·　[反馈问题](https://github.com/m4iii/Wick/issues)

| 悬停查看全部设备 | 点击查看电量历史 |
| :---: | :---: |
| <img src="docs/hover.png" width="330" alt="四台设备的电量列表，已断开的耳机显示横线"> | <img src="docs/overview.png" width="330" alt="ATK 鼠标的电压、24 小时电量历史与设备列表"> |

## 快速开始

1. 准备 Windows 11 x64 和 [.NET 10 桌面运行时](https://dotnet.microsoft.com/zh-cn/download/dotnet/10.0)。在微软下载页选择 **.NET Desktop Runtime → Windows → x64**。
2. 下载 [Wick-0.4.27-win-x64.zip](https://github.com/m4iii/Wick/releases/download/v0.4.27/Wick-0.4.27-win-x64.zip)，解压到固定目录，双击 `Wick.exe`。日常使用无需管理员权限。
3. 在任务栏右侧找到设备图标和百分比。没有可用读数时，从系统托盘的线框电池图标打开设备列表。图标可能收在托盘的向上箭头里。

<img src="docs/charging-strip.png" width="120" alt="任务栏显示正在充电的键盘和 79%">

任务栏上的闪电表示正在充电。托盘的线框电池是固定图标，填充比例不代表电量。

**从旧版升级**时，右击托盘图标，选择「退出 Wick」，把新包解压到原目录，再启动 `Wick.exe`。设置和电量历史会保留。如果启用了开机自启，保持原路径即可。以后可在「关于 Wick → 检查更新」中查看新版本。

## v0.4.27 更新

- **滚轮切换详情。** 在任务栏电量上滚动，已打开的详情页、历史图和列表选中项跟着切换，保留当前的「24 小时」或「7 天」视图。
- **插拔和唤醒后自动同步。** 接收器插拔或电脑唤醒后，Wick 会重新检查设备。Rainy75 仍按原设置查询，[睡眠时间不计入键鼠空闲时间](docs/guide.md#睡眠与唤醒)。
- **减少查询和磁盘写入。** 悬停直接显示已有读数。轮播、悬停和滚动都不会单独触发写盘，短时间内对同一文件的保存会合并到后台处理。
- **设备管理和提醒。** 右击可移除暂时不用的设备，重连后自动恢复。支持准确电量和充电状态的设备充到 100% 时可收到一次提醒。
- **手动检查更新。** 右击打开「关于 Wick」子菜单，查看版本、更新说明和下载入口。

[查看所有版本](https://github.com/m4iii/Wick/releases)

## 支持的设备

| 设备 | 连接方式 | 可查看的信息 |
| --- | --- | --- |
| ATK 鼠标 | 2.4 GHz 接收器 `373B:10C9` | 电量、充电状态、有效电压 |
| WOB Rainy75 | 2.4 GHz 接收器 `320F:5088` | 电量和充电状态，默认手动刷新 |
| DJI Mic Mini | USB 接收器 `2CA3:4011` | TX1 / TX2 的七档估算电量、充电和降噪状态 |
| HUAWEI FreeClip 等蓝牙设备 | Windows 蓝牙 | 系统提供的整机电量和连接状态 |

同一硬件编号可能对应多款产品，接收器固件和报告格式也需要匹配。蓝牙设备需要向 Windows 提供电量，暂不区分左耳、右耳和充电盒。

> [!IMPORTANT]
> **Rainy75 默认只在手动刷新时查询。** 部分接收器在查询期间可能出现漏键或重复输入。建议在停止打字后点击键盘行的刷新按钮。右键菜单的全局「立即刷新」也会查询键盘，悬停、滚轮切换和 F5 不会触发键盘查询。[查看键盘说明](docs/guide.md#rainy75)

> [!NOTE]
> **DJI Mic Mini** 的 `≈` 表示按档位估算。读取发射器状态需要独立的 WinUSB 接口。即使录音正常，该接口也可能尚未配置。请先阅读 [DJI 接口说明](docs/guide.md#dji-mic-mini)。

## 常用操作

| 操作 | 效果 |
| --- | --- |
| 悬停在任务栏图标或百分比上 | 展开已有读数，不额外查询设备。悬停时暂停轮播，移开后恢复 |
| 在任务栏图标或百分比上滚动 | 向上切到上一台，向下切到下一台。详情页打开时同步切换设备，保留所选历史范围 |
| 点击设备行 | 查看 24 小时或 7 天电量历史，有足够样本后显示预计续航或充满时间 |
| 悬停在历史图的柱子上 | 查看对应的采样时间和电量，不会触发设备查询 |
| 点击行内刷新按钮 | 单独查询这一台。20 秒内重复点击会播放动画并沿用已有结果 |
| 右击设备行 | 立即刷新、设置间隔、名称、提醒和轮播偏好，或[删除设备，重连后自动恢复](docs/guide.md#删除设备与重新连接) |
| 右击任务栏数字或托盘图标 | 设置全局刷新间隔、轮播间隔、低电量阈值、仅使用托盘图标或开机自启 |
| 右击 → 充满提醒 | 默认开启。设备从充电中达到 100% 时通知一次，DJI 的估算电量除外。[查看提醒规则](docs/guide.md#接收器插拔与充满提醒) |
| 右击 → 关于 Wick | [检查更新](docs/guide.md#关于-wick-和检查更新)、查看发布说明、反馈问题或查看许可 |
| 在详情页按 ↑ / ↓、F5、Esc | 切换设备、刷新常规读数、关闭面板 |

## 设置刷新间隔

右击任务栏电量，打开「全局刷新间隔」，默认值为 **30 秒**。例如，想让键盘每半小时更新一次、其他设备保持 30 秒，可在键盘子菜单中选择「刷新间隔 → 30 分钟」。选回「跟随全局」即可取消单独设置。

| 设备菜单 | 可选间隔 |
| :---: | :---: |
| <img src="docs/device-menu.png" width="280" alt="Rainy75 菜单中的刷新间隔和空闲查询开关"> | <img src="docs/refresh-intervals.png" width="164" alt="跟随全局及 15 秒到 1 小时的九档刷新间隔"> |

**Rainy75** 还需开启「仅空闲时查询键盘电量」才会自动查询。需同时满足两个条件，即刷新间隔已到、键盘和鼠标已连续空闲 20 秒。一直移动鼠标会推迟查询。键盘读数的有效期跟随当前间隔，过期后标注「上次」并退出轮播。[了解空闲查询和失败重试](docs/guide.md#rainy75)

### 任务栏轮播

默认每 **5 秒** 切换设备。只要有设备达到低电量阈值（默认 **15%**），任务栏就只在低电量组内轮播。悬停仍能看到全部设备。未连接的设备显示 **—**，保留上次读取时间和历史记录。

<details>
<summary>查看深色和浅色菜单</summary>

| 深色 | 浅色 |
| :---: | :---: |
| <img src="docs/menu-dark.png" width="280" alt="Windows 11 深色菜单"> | <img src="docs/menu-light.png" width="280" alt="Windows 11 浅色菜单"> |

</details>

## 隐私和卸载

Wick 在本机读取设备状态，不记录按键内容，不采集麦克风音频。日常监控无需联网。只有手动点击「检查更新」时，Wick 才会向 GitHub 查询公开版本，不发送设备列表或电量历史。项目链接和下载由默认浏览器打开。设置、历史和[诊断快照](docs/guide.md#diagnostics)保存在 `%LOCALAPPDATA%\Wick`。「开机自启」默认关闭，开启后，Wick 会在你登录 Windows 时自动运行。

卸载时先关闭「开机自启」，退出 Wick，再删除解压目录。若不需要保留设置和历史，可一并删除上面的数据目录。手动配置过 DJI 接口的用户可查看[驱动说明](docs/guide.md#dji-mic-mini)。

## 从源码构建

在 Windows 上安装 [.NET 10 SDK](https://dotnet.microsoft.com/zh-cn/download/dotnet/10.0)，打开 PowerShell。重新构建前，应先退出从目标目录运行的 Wick。

```powershell
git clone https://github.com/m4iii/Wick.git
Set-Location Wick
.\build.ps1 -Test
.\dist\Wick.exe
```

`-Test` 运行离线检查，使用模拟数据，不查询真实键盘。构建结果为 `dist\Wick.exe`，检查日志为 `work\test.log`。[更多诊断命令](docs/guide.md#diagnostics)

## 反馈与许可

提交 [Issue](https://github.com/m4iii/Wick/issues/new) 时，请附上 Wick 版本、Windows 版本、设备型号、连接方式和复现步骤。请先遮盖序列号、蓝牙地址和个人路径，避免上传完整的本地数据目录。

Wick 使用 [MIT 许可证](LICENSE)。交互与设备适配参考了 [BatteryHub](https://github.com/ferloom/Wireless-Device-Battery-Monitor)、[WirelessBatteryLite](https://github.com/lky-hjh/WirelessBatteryLite) 和 [dji-mic-mini-monitor](https://github.com/hogancv/dji-mic-mini-monitor)。详见[第三方声明](THIRD-PARTY-NOTICES.md)。
