<div align="center">

<img src="docs/images/xi.png" width="72" alt="汐的图标">

# 汐 · Xi

**在任务栏看电脑现在忙不忙，打开统计中心看看一天是怎么过的。**

[![最新版本](https://img.shields.io/github/v/release/NyyCui/Xi?color=2563eb&label=Release)](https://github.com/NyyCui/Xi/releases/latest)
[![下载次数](https://img.shields.io/github/downloads/NyyCui/Xi/total)](https://github.com/NyyCui/Xi/releases)
[![Windows x64 构建](https://github.com/NyyCui/Xi/actions/workflows/windows.yml/badge.svg?branch=main)](https://github.com/NyyCui/Xi/actions/workflows/windows.yml)
[![GPL v3](https://img.shields.io/badge/license-GPLv3-blue)](LICENSE)

**[下载 Windows x64 绿色版](https://github.com/NyyCui/Xi/releases/latest/download/Xi-win-x64.zip)**　·　[更新记录](CHANGELOG.md)　·　[使用指南](docs/GUIDE.md)　·　[English](README_EN.md)

</div>

电脑突然卡了几秒，等任务管理器打开，一切又正常了。到底是哪个软件占满了 CPU？

开启性能回溯后，汐会在高负载时多留几份快照。缓过来再查，也能看到当时的应用排行。平时它就待在托盘里，点一下蓝色波浪，今天开过哪些软件、时间花在哪儿、键盘敲了多少次都能查到。

![汐的统计中心，前台应用、键鼠次数和一天的时间分布](docs/images/overview.png)

**第一次用**　完整解压 `Xi-win-x64.zip`，打开 `Xi` 文件夹，双击 `Xi.exe`。保留旁边的 `runtime` 文件夹。支持 Windows 10 2004 及以上版本和 Windows 11，均为 x64。免安装，不用注册。

**从旧版升级**　先从托盘退出汐，把新版解压到新文件夹，再启动 `Xi.exe`。如果之前把统计库放在旧程序目录里，记得先把数据迁出去。

## 今天写代码，退格按了多少次？

下面这把键盘只统计 VS Code。8,581 次按键里，空格占了 691 次，退格排第二，按了 405 次。换成游戏再看一眼，亮起来的可能就是 W、A、S、D 了。

<p align="center"><img src="docs/images/app-heat.png" width="620" alt="VS Code 的按键热力图和最常用的四个键"></p>

在「键鼠统计」打开 **按键热力图** 和 **按应用记录键位**，用一阵子，再从「查看范围」选软件。鼠标放到键帽上，可以看次数和占比。汐按天累加每个键按了几次，不保存输入的文字或按键顺序。

<details>
<summary>这一个小时，哪个软件里打字最多？鼠标又点在哪儿？</summary>

点一下小时柱状图。下午两点到三点，1,724 次按键里有 848 次在记事本。换成鼠标点击，排第一的就成了文件资源管理器。

<img src="docs/images/input-hour.png" width="48%" alt="按键次数排行"> <img src="docs/images/clicks-hour.png" width="48%" alt="同一小时的鼠标点击排行">

[查看整台电脑的键盘热力图](docs/images/keyboard.png) · 鼠标还会分开统计左键、中键、右键、滚轮和移动距离。

</details>

## 刚才卡的那一分钟，谁在忙？

在「资源监控 → 历史趋势」打开 **性能回溯**。下次再卡，选中那一小时，点「峰值优先」，展开有快照的那一分钟。

下图是同一份快照。左边按 CPU 排，右边按读取量排。点开一个软件，还能往下查是哪个进程。

<img src="docs/images/replay.png" width="48%" alt="15:51 的 CPU 排行"> <img src="docs/images/replay-io.png" width="48%" alt="按进程读取量查看快照">

想看眼前的变化，切到[实时监控](docs/images/live.png)，可以暂停最近 60 秒的曲线。查闪退就去[系统诊断](docs/images/health.png)，点开一次异常，对照前后五分钟的性能快照。

<details>
<summary>平时多久记录一次？</summary>

开启回溯后，平时每 5 分钟留一份进程快照，CPU 达到 80% 或内存达到 85% 时会提高采样频率。快照保留最近 30 天，最多 50 万条进程记录。这个限制只针对回溯快照。[查看采样规则](docs/GUIDE.md#性能回溯)

![平均值和峰值分别绘制的历史趋势](docs/images/trends.png)

</details>

## 今天用得最久的，和切回去最多的，是同一个软件吗？

「应用使用」里可以按 **时长、按键、点击、切入前台、最长连续** 排序。浏览器开了十几个进程，排行里也只占一行。选中它，看看跟上期比多用了多久，哪几段时间最活跃。

![选中 VS Code 后查看按键、点击、首次和末次使用时间](docs/images/application-dashboard.png)

从这里可以[展开进程明细](docs/images/app-members.png)，给软件设个每日限额，或者点「在时间轴查看」，直接跳到用过它的那几段。

## 中途回了两分钟消息，怎么算？

从 9:00 到 10:15，编辑器用了 43 分钟，终端用了 30 分钟，剩下 2 分钟在回消息。点总览里的「专注估算」，会看到一段 **1 小时 13 分钟** 的专注记录。

![两款工作应用合成一段，明细列出扣掉的两分钟](docs/images/time-focus.png)

工作类应用之间可以来回切。临时切到「其他」类应用，两分钟内回来还能接着算，中间的时间会扣掉。默认工作满 30 分钟计入专注，点时间轴旁的时长就能改。常用浏览器查文档，也可以在「应用使用」里把它归到工作。

切到周或月，就能按星期和小时看自己的作息。想自己做表，在「设置 → 监控与数据」导出每日 CSV。

## 热点流量怎么突然少了几个 G？

在「网络流量」点一下最高的那组柱子，先看是下载还是上传，再点「分钟明细」找出具体时间。常用手机热点的话，可以设个月额度，在这里看本月还剩多少。

![下载和上传并排显示，选中小时查看用量](docs/images/network-trend.png)

想查哪个软件用得多，切到「应用流量」看 Windows 在当前网络下的记录。趋势图统计的是物理网卡收发量，两处统计范围可能不同。「即时诊断」还能测 3 秒应用网速和网关延迟。

## 桌面上留多大地方，自己挑

<p align="center"><img src="docs/images/dock.gif" width="330" alt="鼠标移到桌面边缘时展开悬浮窗"></p>

可以把汐收成屏幕边上的细条，鼠标经过时再展开。再点一次已经选中的贴边模式，就只留托盘图标。任务栏监控可以单独打开，三种样式都能改指标和顺序。

![任务栏上的三种显示方式](docs/images/taskbar.png)

在「设置 → 监控与数据」点 **检测温度**，可以看到 CPU 和 GPU 各自的读数和来源。部分 AMD 电脑可以直接从驱动读取，部分惠普和戴尔机型有厂商传感器。遇到「—」时可以试试 Core Temp 或 HWiNFO 共享内存。[查看支持的来源](docs/GUIDE.md#cpu-温度来源)

## 汐自己占多少资源？

常驻监控用 C++ 写，打开统计中心时才启动 WinUI 3 界面。下面是 v1.5.0 在一台 AMD 电脑上的空闲实测，每种模式采样约 60 秒，任务栏模式的读数包含辅助进程。

| 统计中心关闭时 | 平均 CPU（整机） | 平均私有内存 |
| --- | ---: | ---: |
| 仅托盘 | 0.0032% | 7.40 MiB |
| 开启任务栏监控 | 0.0292% | 10.92 MiB |

[构建与测试方法](docs/BUILD.md) · [项目架构](docs/ARCHITECTURE.md)

## 数据和更新

- 数据默认保存在 `%LOCALAPPDATA%\XiMonitor`。换存储位置时会一起迁移。右键托盘图标可以暂停统计或退出。[隐私说明](docs/PRIVACY.md)
- 按键热力图、按应用记录键位和性能回溯默认关闭。文中的统计截图使用示例数据。
- 「设置 → 常规 → 语言」可以切换中英文。点左上角的菜单按钮，侧栏就能收成一列图标。
- 在[「设置 → 关于」](docs/images/about.png)点 **检查更新** 时，汐会向 GitHub 查询最新正式版。[全部版本](https://github.com/NyyCui/Xi/releases)

[常见问题](docs/FAQ.md) · [参与贡献](CONTRIBUTING.md) · [安全反馈](SECURITY.md) · [第三方许可](THIRD_PARTY_NOTICES.md) · [GPL v3](LICENSE)
