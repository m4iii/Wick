# Wick

**在 Windows 11 任务栏看无线设备的电量。** Wick 只占一个位置。滚动切换设备，悬停查看全部，点开查看电量变化。设备电量偏低时，任务栏会优先显示它。

[**下载 Wick v0.4.14 · Windows x64**](https://github.com/m4iii/Wick/releases/download/v0.4.14/Wick-0.4.14-win-x64.zip)　·　[所有版本](https://github.com/m4iii/Wick/releases)　·　[使用指南](docs/guide.md)　·　[反馈问题](https://github.com/m4iii/Wick/issues)

| 悬停查看全部设备 | 点击查看电量历史 |
| :---: | :---: |
| <img src="docs/hover.png" width="330" alt="四台设备的电量列表，已断开的耳机显示横线"> | <img src="docs/overview.png" width="330" alt="ATK 鼠标的电压、24 小时电量历史与设备列表"> |

## 快速开始

1. 准备 Windows 11 x64 和 [.NET 10 桌面运行时](https://dotnet.microsoft.com/zh-cn/download/dotnet/10.0)。在微软下载页选择 **.NET Desktop Runtime → Windows → x64**。
2. 在 [Releases](https://github.com/m4iii/Wick/releases/latest) 下载 `Wick-0.4.14-win-x64.zip`，解压后双击 `Wick.exe`。日常使用无需管理员权限。
3. 在任务栏右侧找到设备图标和百分比。没有可用读数时，从系统托盘的线框电池图标打开设备列表。图标可能收在托盘的向上箭头里。

<img src="docs/charging-strip.png" width="120" alt="任务栏显示正在充电的键盘和 79%">

任务栏上的闪电表示正在充电。托盘的线框电池是固定图标，填充比例不代表电量。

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
| 悬停在任务栏图标或百分比上 | 展开设备列表，暂停自动轮播，移开后恢复 |
| 在图标或百分比上滚动 | 向上切到上一台，向下切到下一台，在当前轮播组内循环 |
| 点击设备行 | 查看 24 小时或 7 天电量历史，有足够样本后显示预计续航或充满时间 |
| 点击行内刷新按钮 | 单独查询这一台。20 秒内重复点击会播放动画并沿用已有结果 |
| 右击设备行 | 刷新、重命名、设置提醒或调整是否参与轮播 |
| 右击任务栏数字或托盘图标 | 设置轮播间隔、低电量阈值、仅使用托盘图标或登录时启动 |
| 在详情页按 ↑ / ↓、F5、Esc | 切换设备、刷新常规读数、关闭面板 |

默认每 **5 秒** 切换设备。只要有设备达到低电量阈值（默认 **15%**），任务栏就只在低电量组内轮播。悬停仍能看到全部设备。未连接的设备显示 **—**，保留上次读取时间和历史曲线。

<details>
<summary>查看深色和浅色菜单</summary>

| 深色 | 浅色 |
| :---: | :---: |
| <img src="docs/menu-dark.png" width="280" alt="Windows 11 深色菜单"> | <img src="docs/menu-light.png" width="280" alt="Windows 11 浅色菜单"> |

</details>

## 隐私和卸载

Wick 在本机读取设备状态，运行时不联网，不记录按键内容，不采集麦克风音频。设置、历史和诊断信息保存在 `%LOCALAPPDATA%\Wick`。登录时启动默认关闭。

卸载时先取消「登录时启动」，退出 Wick，再删除解压目录。若不需要保留设置和历史，可一并删除上面的数据目录。手动配置过 DJI 接口的用户可查看[驱动说明](docs/guide.md#dji-mic-mini)。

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
