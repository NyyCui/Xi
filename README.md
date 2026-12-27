<div align="center">

<img src="docs/images/xi.png" width="76" alt="Xi">

# 汐 · Xi

Windows 桌面监控与使用统计

[![Release](https://img.shields.io/github/v/release/NyyCui/Xi?color=2563eb)](https://github.com/NyyCui/Xi/releases/latest)
[![Downloads](https://img.shields.io/github/downloads/NyyCui/Xi/total)](https://github.com/NyyCui/Xi/releases)
[![Windows x64](https://github.com/NyyCui/Xi/actions/workflows/windows.yml/badge.svg?branch=main)](https://github.com/NyyCui/Xi/actions/workflows/windows.yml)
[![Stars](https://img.shields.io/github/stars/NyyCui/Xi)](https://github.com/NyyCui/Xi/stargazers)
[![GPL v3](https://img.shields.io/badge/license-GPLv3-blue)](LICENSE)

**[下载 Windows x64 绿色版](https://github.com/NyyCui/Xi/releases/latest/download/Xi-win-x64.zip)**　·　[全部版本](https://github.com/NyyCui/Xi/releases)　·　[English](README_EN.md)

</div>

汐可以放在 Windows 任务栏上。你可以随手瞄一眼网速，等电脑从卡顿里缓过来，还能回头查那一分钟谁占满了 CPU。

[下载绿色版](https://github.com/NyyCui/Xi/releases/latest/download/Xi-win-x64.zip)，完整解压，打开 `Xi` 文件夹，双击 `Xi.exe`。支持 Windows 10 2004 及以上版本和 Windows 11（x64）。

![统计中心总览](docs/images/overview.png)

## 这一小时，键盘都用在哪儿了？

下午两点到三点，敲了 1,724 次键，记事本占了快一半。换到鼠标那张图，排第一的却是文件资源管理器。打开「键鼠统计」，点一下柱子，就能看到自己的这份排行。

<img src="docs/images/input-hour.png" width="48%" alt="这一个小时的按键分布"> <img src="docs/images/clicks-hour.png" width="48%" alt="同一时段的鼠标点击分布">

**再往下看，可以把键盘单独切到某个软件。** 写代码的时候，退格和回车哪个用得多？玩了两小时游戏，W、A、S、D 到底按了多少次？把鼠标停在键帽上就能看到次数。

![单个软件的键盘热力图](docs/images/app-heat.png)

在「键鼠统计」打开「按键热力图」和「按应用记录键位」，用一会儿电脑，再从「查看范围」里选软件。也可以直接从「应用使用」点进软件详情。

<details>
<summary>看看整台电脑的热力图和鼠标统计</summary>

![整台电脑的按键热力图](docs/images/keyboard.png)

汐还会找出你敲键最快的那一分钟，分开统计鼠标左、中、右键的点击次数，算一算滚轮滚了多少步、指针跑了多远。

</details>

## 刚才卡了一下，谁在忙？

还在卡的话，打开「资源监控 → 实时监控」。上面是过去一分钟的曲线，下面是应用排行。看 CPU，或者切到内存、读取、写入，点暂停就能留住眼前这几秒。

![最近一分钟的资源曲线和应用排行](docs/images/live.png)

想事后再查，可以提前在「资源监控 → 历史趋势」打开**性能回溯**。下次再卡，点进当天的 CPU 或内存曲线，选「峰值优先」，展开对应的那一分钟。

![平均占用和峰值画在同一张图上](docs/images/trends.png)

左边按 CPU 排，右边看谁读得最多。点开软件名能看每个进程的占用。同一分钟里有好几份快照，也可以换个时间点，看看负载是怎么变的。

<img src="docs/images/replay.png" width="48%" alt="按 CPU 占用排序"> <img src="docs/images/replay-io.png" width="48%" alt="按读取量排序">

平时每 5 分钟留一份快照。CPU 达到 80% 或内存达到 85% 时会多记几次。读写量来自 Windows 进程 I/O，包含文件、网络和设备传输。[采样间隔和保留时间](docs/GUIDE.md#性能回溯)

## 哪个软件最近老是崩？

打开「系统诊断」，日期切到本周。点一下排行里的软件，就能单独看它哪天闪退了、哪天卡着没反应。再点进[某次记录](docs/images/health-detail.png)，看看前后五分钟有没有留下性能快照。

![系统诊断中的异常应用排行和事件时间线](docs/images/health.png)

Windows 记下了哪个模块出错、报了什么异常代码，点进去都能看到。遇到电脑自己重启，也可以在这里对一下开关机、睡眠、唤醒和系统更新的时间。

## 浏览器开了十几个进程，算多久？

排行里同一个软件只占一行。时长按它在前台的时间算，展开就能看到各个进程分到了多少次按键和点击。想少刷一会儿视频，也可以给软件设个每日限额，到点提醒。

![软件使用时长、进程和键鼠明细](docs/images/app-members.png)

把日期切到周、月或年，可以对比两个时段，也可以在 52 周活跃日历里找出最忙的那几天。想自己做表，在「设置 → 监控与数据」里导出每日 CSV。

## 桌面上留多大地方，自己挑

<img src="docs/images/dock.gif" width="330" alt="鼠标经过时，细条展开成悬浮窗">

完全贴边时，蓝色看 CPU，紫色看内存。鼠标移过去就展开，滚一下滚轮切到键鼠次数或使用时长。再点一次已经选中的贴边模式，桌面就清空了，汐还在托盘里。

任务栏监控默认关闭。打开后可以选单行数字、双行紧凑或微型仪表，指标和顺序都能改。

![任务栏监控的三种样式](docs/images/taskbar.png)

## 这台电脑能读到 CPU 温度吗？

打开「设置 → 监控与数据」，点 **检测温度**。如果看到「增强读取可用」，点一下就能开启。

![CPU 温度试读](docs/images/temperature-trial.png)

任务栏上可以只看 CPU 温度、只看 GPU 温度，或者两个一起看。想指定温度来源，展开「高级」即可。[温度设置说明](docs/GUIDE.md#cpu-温度来源)

## 数据与更新

- 单击托盘图标打开统计中心，右键可以暂停统计或退出。统计保存在本机，默认放在 `%LOCALAPPDATA%\XiMonitor`，换目录时会一起迁移。
- 两种热力图和性能回溯默认关闭。热力图按天累计键位次数，不保存输入文字和按键顺序。截图使用示例数据。[隐私说明](docs/PRIVACY.md)
- 在「设置 → 关于」查看版本。点「检查更新」才会向 GitHub 查询新版。升级前先从托盘退出汐，再解压新版本。

![关于汐与检查更新入口](docs/images/about.png)

## 开发

常驻端用 C++ 编写，统计中心用 WinUI 3，打开时才启动。

[使用指南](docs/GUIDE.md) · [常见问题](docs/FAQ.md) · [构建与性能测试](docs/BUILD.md) · [架构](docs/ARCHITECTURE.md) · [参与贡献](CONTRIBUTING.md) · [安全反馈](SECURITY.md) · [更新记录](CHANGELOG.md) · [第三方许可](THIRD_PARTY_NOTICES.md)
