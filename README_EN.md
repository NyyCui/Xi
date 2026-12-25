<div align="center">

<img src="docs/images/xi.png" width="76" alt="Xi">

# 汐 · Xi

A Windows system monitor and activity tracker

[![Release](https://img.shields.io/github/v/release/NyyCui/Xi?color=2563eb)](https://github.com/NyyCui/Xi/releases/latest)
[![Downloads](https://img.shields.io/github/downloads/NyyCui/Xi/total)](https://github.com/NyyCui/Xi/releases)
[![Windows x64](https://github.com/NyyCui/Xi/actions/workflows/windows.yml/badge.svg?branch=main)](https://github.com/NyyCui/Xi/actions/workflows/windows.yml)
[![Stars](https://img.shields.io/github/stars/NyyCui/Xi)](https://github.com/NyyCui/Xi/stargazers)
[![GPL v3](https://img.shields.io/badge/license-GPLv3-blue)](LICENSE)

**[Download Windows x64 ZIP](https://github.com/NyyCui/Xi/releases/latest/download/Xi-win-x64.zip)**　·　[All releases](https://github.com/NyyCui/Xi/releases)　·　[简体中文](README.md)

</div>

Xi shows network speed, CPU load and memory use in the taskbar. Click its tray icon to see which apps took up your day, how often you used the keyboard and how far your pointer travelled.

![Xi dashboard with sample data](docs/images/overview.png)

## Space or Backspace?

Turn on the heatmap in 键鼠统计 and check back at the end of the day. Hover over a key to see how many times you pressed it.

![Example keyboard heatmap](docs/images/keyboard.png)

Xi tracks your busiest minute at the keyboard, clicks by mouse button, wheel steps and estimated pointer travel. Expand an app in the usage ranking to see how many presses and clicks it received while in the foreground.

## Where the time went

Xi groups processes by app. Expand a row for the breakdown or set a daily reminder. Compare time spent working and playing across days, weeks, months or years. Browse the 52-week activity calendar or export daily totals as CSV.

## At the edge of the screen

<img src="docs/images/dock.gif" width="330" alt="The edge strip opening into a panel">

The blue strip shows CPU load and the purple strip shows memory use. Hover to open the panel and scroll to switch views.

For a clear desktop, choose tray-only mode. You can still show selected metrics in the taskbar as a single line, two compact rows or small gauges.

![Taskbar options](docs/images/taskbar.png)

## A brief spike or a busy afternoon?

Solid lines show averages and dashed lines show peaks. Click an hour to see what happened minute by minute.

![CPU and memory trends](docs/images/trends.png)

To see which apps were busy during a slowdown, enable **性能回溯** in 资源监控. Next time, click the hour, sort by peak and expand a minute with a snapshot. Switch between CPU and memory rankings or open an app to see its processes.

<details>
<summary>View a performance snapshot with sample data</summary>

<img src="docs/images/replay.png" width="548" alt="CPU and memory use by app at a selected time">

</details>

You can also check app traffic, disk usage, battery wear, system events and CPU or GPU temperatures on supported hardware.

## Get started

[Download the portable ZIP](https://github.com/NyyCui/Xi/releases/latest/download/Xi-win-x64.zip) for Windows 10 version 2004 or later, including Windows 11 x64. Extract the entire archive and run `Xi.exe`. The interface is in Simplified Chinese. Right-click the tray icon to pause or quit.

Xi starts collecting local statistics on first launch. The optional heatmap stores daily counts per key. Xi does not save typed text or key sequences. [Privacy details](docs/PRIVACY.md)

## Development

The C++ collector runs in the background. The WinUI 3 dashboard starts on demand.

[Guide](docs/GUIDE.md) · [FAQ](docs/FAQ.md) · [Build and benchmarks](docs/BUILD.md) · [Architecture](docs/ARCHITECTURE.md) · [Contributing](CONTRIBUTING.md) · [Security](SECURITY.md) · [Changelog](CHANGELOG.md) · [Third-party notices](THIRD_PARTY_NOTICES.md)
