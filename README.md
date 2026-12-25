<div align="center">

<img src="docs/images/xi.png" width="76" alt="Xi">

# 汐 · Xi

**看见电脑的运行状态，也看见自己的数字生活。**

[![Release](https://img.shields.io/github/v/release/NyyCui/Xi?color=2563eb)](https://github.com/NyyCui/Xi/releases/latest)
[![Downloads](https://img.shields.io/github/downloads/NyyCui/Xi/total)](https://github.com/NyyCui/Xi/releases)
[![Windows x64](https://github.com/NyyCui/Xi/actions/workflows/windows.yml/badge.svg?branch=main)](https://github.com/NyyCui/Xi/actions/workflows/windows.yml)
[![Stars](https://img.shields.io/github/stars/NyyCui/Xi)](https://github.com/NyyCui/Xi/stargazers)
[![GPL v3](https://img.shields.io/badge/license-GPLv3-blue)](LICENSE)

**[下载 Windows x64 绿色版](https://github.com/NyyCui/Xi/releases/latest/download/Xi-win-x64.zip)**　·　[全部版本](https://github.com/NyyCui/Xi/releases)　·　[English](README_EN.md)

</div>

今天按了多少次退格？下午的时间都花在哪个软件里？刚才电脑卡了一下，CPU 是瞬间跑满，还是一直很忙？汐把**键鼠活动、应用使用时间和系统负载**放在同一个统计中心。无需安装或登录，记录保存在本机。

![深色总览，按小时查看前台活动与软件排行](docs/images/overview.png)

*本文界面均来自隔离测试，使用模拟数据。贴边动图由组件渲染帧合成。*

## 三步开始

1. 在 [最新版本](https://github.com/NyyCui/Xi/releases/latest) 下载 **Xi-win-x64.zip**。支持 Windows 10 2004（19041）及以上的 x64 系统，包括 Windows 11。普通用户无需下载 Source code。
2. 完整解压，打开 `Xi` 文件夹，双击 `Xi.exe`。保留旁边的 `runtime` 文件夹，首次启动按引导选择显示方式。
3. 单击托盘图标打开统计中心。关掉统计中心后仍会计数，需要暂停或完全退出时，右键托盘图标。

升级前先退出汐，备份数据目录，将新版解压到新文件夹。程序位置变更后，请重新开关一次开机启动。[使用指南](docs/GUIDE.md)

## 你最常按的是哪个键？

![键位热力图，颜色越深代表按得越多](docs/images/keyboard.png)

打开 **键鼠统计**，就能看到今天敲了多少次键、最忙的一分钟按了多少次。再往下看，键盘和鼠标各有一张分时图，能看出你什么时候集中打字，什么时候更多地用鼠标。

| 想了解什么 | 怎么看 |
| --- | --- |
| 空格、回车、退格，谁用得最多？ | 保持「键盘次数」开启，再打开「按键热力图」。颜色越深，次数越多，悬停或点击键帽看具体次数。 |
| 平均键速怎么算？ | 按键总次数除以有击键的分钟数。输入一个汉字可能按好几次键，所以键速和每分钟字数不同。 |
| 鼠标一天走了多远？ | 查看以像素估算的指针移动距离、滚轮步数，以及左键、中键、右键各自的点击次数。 |
| 在哪个软件里敲键最多？ | 到「应用使用」展开软件，查看各进程在前台时累计的按键、点击与切入次数。 |

**热力图默认关闭**，开启后才按天累计每个键的次数。已有的按键总数无法补算成热力图。汐不保存输入文字、按键顺序、窗口标题或鼠标轨迹。

## 时间花在哪儿了？

- **从软件看到进程**　按图标和软件名查看排行，属于同一软件的已识别进程合并展示。展开可查前台时长和切换次数。给应用设定每日限额，到点提醒，软件继续运行。
- **从一天看到一年**　按日、周、月、年切换，查看 24 小时活动分布、深夜使用、工作与娱乐占比。单个应用连续使用满 30 分钟会计入专注估算。
- **和以前的自己比较**　在「数据回顾」选择对照时段，翻看近 52 周活跃日历和个人纪录。需要自己分析时，可导出每日 CSV，文件不含程序路径和键位明细。

## 在屏幕边缘留一点空间

<img src="docs/images/dock.gif" alt="贴边细条沿屏幕边缘展开为悬浮面板" width="330">

完全贴边时，只留 6 个逻辑像素。上面的蓝色表示 CPU，下面的紫色表示内存。鼠标停留展开面板，滚轮切换状态、键鼠和时间，图钉可以固定面板。再次点击已选中的贴边模式，就能收起到托盘。

**只想在任务栏看网速？** 选择「仅托盘」，再打开「任务栏监控」。它默认关闭，首次启用选中 B。三种样式都能调整指标顺序和背景。

| A · 极简数字 | B · 双行紧凑 | C · 微型仪表 |
| --- | --- | --- |
| 单行显示，适合只看几项 | 上下两行，方便对照上传与下载 | 用小仪表观察负载变化 |

![任务栏显示项目、排列和透明背景预览](docs/images/taskbar.png)

任务栏空间不足时会精简或隐藏。界面支持深浅主题、逐显示器缩放，省电模式下可减少动画。

## 看懂一次卡顿

![CPU 与内存曲线，实线为均值，虚线为峰值](docs/images/trends.png)

一小时里 CPU 曾跑到 **100%**，这一小时的平均占用仍可能只有 **53%**。实线看持续负载，虚线看采样峰值。选中某个小时可以继续看分钟明细，曲线留空表示没有有效读数。

| 页面 | 能看到什么 |
| --- | --- |
| 网络流量 | 网卡上下行、断开记录、Windows 提供的当前网络应用流量历史，以及手动测速。系统历史和本机采样的范围可能不同。 |
| 资源监控与磁盘空间 | CPU、内存、GPU、显存、硬件温度、磁盘读写和目录占用变化。 |
| 电池与电源、系统健康 | 充放电趋势、电池损耗估算、持续高负载和系统事件。 |

温度、功率、风扇和 NVMe 健康数据取决于硬件、驱动与权限。「—」表示没有取得数据。温度历史需单独开启。

## 数据放在哪里？

首次启动即开始统计。请在本人或使用者同意的设备上运行。默认目录是 `%LOCALAPPDATA%\XiMonitor`，可在设置中迁移、查看分表用量或关闭部分统计。记录可能包含软件路径、进程标识和使用时间，数据库没有额外加密。长期保留明细会增加磁盘占用。[隐私说明](docs/PRIVACY.md)

## 常驻开销

C++ 常驻端负责采样，WinUI 3 统计中心按需启动。下表是本机一次隔离短测的结果。每种模式使用模拟输入，预热 4 秒后观察 20 秒，取结束时的常驻进程工作集。

| 仅托盘 | 完全贴边 | 展开面板 | 任务栏 |
| --- | --- | --- | --- |
| 21.45 MiB | 19.18 MiB | 20.36 MiB | 28.57 MiB |

另行测试统计中心时，遍历 12 个页面、切换深浅主题并截图，观测到的工作集峰值约 335 MiB。这个值包含测试截图开销。不同设备和设置下的实际占用会有差异。

## 开发与反馈

[使用指南](docs/GUIDE.md) · [隐私](docs/PRIVACY.md) · [源码构建](docs/BUILD.md) · [架构](docs/ARCHITECTURE.md) · [FAQ](docs/FAQ.md) · [参与贡献](CONTRIBUTING.md) · [安全反馈](SECURITY.md) · [更新记录](CHANGELOG.md)

[GNU GPL v3](LICENSE) · [第三方许可](THIRD_PARTY_NOTICES.md)
