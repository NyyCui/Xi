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

汐可以把网速、CPU 和内存占用放在任务栏上。点开托盘图标，还能看到今天哪个软件用得最久，敲了多少次键，鼠标又跑了多远。

![汐的统计中心，使用示例数据](docs/images/overview.png)

## 今天按得最多的是哪个键？

在「键鼠统计」里打开按键热力图，用上一天再回来看。空格和退格哪个用得多，玩游戏时 WASD 按了多少次，键盘上都能看出来。把鼠标移到键帽上就能看到具体次数。

![按键热力图示例](docs/images/keyboard.png)

汐也会记下你敲键最快的一分钟，分别统计鼠标左、中、右键的点击次数、滚轮步数和指针移动距离。在「应用使用」里展开一个软件，就能看到它在前台时的按键和点击次数。

## 一天的时间都去哪儿了

同一个软件开了好几个进程，排行里也只占一行。点开可以看明细，还能给它设个每日限额，到点提醒一下。

把时间范围从今天切到一周、一个月或一年，就能对比工作和娱乐各占了多少时间。想翻翻过去一年的记录，可以看看 52 周活跃日历，或者把每天的统计导出成 CSV。

## 桌面上留一条细边

<img src="docs/images/dock.gif" width="330" alt="鼠标悬停，贴边细条展开成面板">

把悬浮窗贴到屏幕边上，蓝色看 CPU，紫色看内存。鼠标移过去，面板就会展开。滚一下滚轮，切换到键鼠统计或使用时间。

喜欢干净的桌面，可以选「仅托盘」，再按需打开任务栏监控。这里有单行数字、双行紧凑和微型仪表三种样式，显示哪些指标、怎么排，都可以自己选。

![任务栏样式预览](docs/images/taskbar.png)

## 回看电脑卡顿的那几分钟

资源曲线用实线画平均值，虚线画峰值。两条线放在一起，很容易看出 CPU 是短暂冲高，还是一直在忙。点进某个小时，还能逐分钟看。

![CPU 和内存的平均值与峰值](docs/images/trends.png)

想知道刚才是谁占满了 CPU？先在「资源监控」打开**性能回溯**。下次电脑卡顿，点进对应的小时，选「峰值优先」，展开有快照的那一分钟，就能看到当时排在前面的软件。点一下软件名，还能看到每个进程占了多少。

<details>
<summary>查看性能回溯截图（示例数据）</summary>

<img src="docs/images/replay.png" width="548" alt="按分钟展开 CPU 和内存排行">

</details>

统计中心里还能查应用流量、磁盘空间、电池损耗和系统事件。硬件支持的话，也能看 CPU 和 GPU 温度。

## 开始使用

在 Windows 10 2004 及以上版本或 Windows 11（x64）上，[下载绿色版](https://github.com/NyyCui/Xi/releases/latest/download/Xi-win-x64.zip)，完整解压后双击 `Xi.exe`。右键托盘图标可以暂停统计或退出。

汐从首次启动开始统计，数据保存在本机。按键热力图默认关闭，开启后按天累计各键次数，不保存输入的文字或按键顺序。[查看隐私说明](docs/PRIVACY.md)

## 开发

常驻端用 C++ 编写，统计中心用 WinUI 3，打开时才启动。

[使用指南](docs/GUIDE.md) · [常见问题](docs/FAQ.md) · [构建与性能测试](docs/BUILD.md) · [架构](docs/ARCHITECTURE.md) · [参与贡献](CONTRIBUTING.md) · [安全反馈](SECURITY.md) · [更新记录](CHANGELOG.md) · [第三方许可](THIRD_PARTY_NOTICES.md)
