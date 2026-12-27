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

Keep your network speed in the Windows taskbar. When the computer freezes and recovers before you can open Task Manager, go back to that minute in Xi.

[Download the x64 ZIP](https://github.com/NyyCui/Xi/releases/latest/download/Xi-win-x64.zip), extract it, and run `Xi/Xi.exe`. Keep the `runtime` folder alongside it. Requires Windows 10 version 2004 or later, or Windows 11.

![Dashboard](docs/images/overview.png)

## Where did those 1,724 keystrokes go?

Almost half were in Notepad. Switch to clicks for the same hour and File Explorer takes the lead. Click a bar under **键鼠统计** to see the breakdown by app and process.

<img src="docs/images/input-hour.png" width="48%" alt="Keystrokes by app"> <img src="docs/images/clicks-hour.png" width="48%" alt="Clicks by app">

Turn on **按键热力图** and **按应用记录键位** to give each app its own keyboard. Select an app under **查看范围** or open its details from **应用使用**. Hover over a key to see its count and share.

![Keyboard heatmap for one app](docs/images/app-heat.png)

<details>
<summary>See the whole keyboard</summary>

![Keyboard heatmap across all apps](docs/images/keyboard.png)

Xi also tracks the busiest minute, left, middle and right clicks, scroll steps and estimated pointer travel.

</details>

## What happened at 3:51 pm?

Enable **性能回溯** under **资源监控**. The solid line shows average load and the dashed line shows peaks. Pick an hour, sort by peak and expand a minute with a snapshot.

![CPU and memory trends](docs/images/trends.png)

Rank apps by CPU, memory, reads or writes. Expand an app to see the processes behind it. The I/O counters include files, network and devices.

<img src="docs/images/replay.png" width="48%" alt="CPU ranking"> <img src="docs/images/replay-io.png" width="48%" alt="Read volume ranking">

Xi saves a snapshot every five minutes and takes extra samples at 80% CPU or 85% memory usage. New snapshots rotate over 30 days with a cap of 500,000 process records.

## One app, many processes

An app gets one place in the ranking. Check time in the foreground alongside keystrokes, clicks and switches. Set a daily reminder for any app, compare periods, look back over 52 weeks or export daily totals to CSV.

![App and process details](docs/images/app-members.png)

## Along the edge or in the taskbar

<img src="docs/images/dock.gif" width="330" alt="Hover to expand the strip">

The thin strip shows CPU in blue and memory in purple. Hover to expand it, then scroll to switch views. Select the active dock mode again to leave just the tray icon. The optional taskbar display has three layouts with customizable metrics.

![Taskbar layouts](docs/images/taskbar.png)

Under **Settings → Monitoring & data**, select **Check temperature**. If enhanced readings are available, you can turn them on after the check. Expand **Advanced** to choose the source. All three taskbar layouts let you show either temperature or both.

## When a program stops responding

Check the last 60 seconds in **Live monitoring**. Pause the graphs and sort apps by CPU, memory, reads or writes.

![Live graphs and top apps](docs/images/live.png)

In **System diagnostics**, pick an app to see when it crashed or stopped responding. Open [an event](docs/images/health-detail.png) to check for performance snapshots within five minutes of it. Switch to the full timeline to see Windows updates, restarts, sleep and wake events.

![App incidents and system events](docs/images/health.png)

## Local data and updates

Right-click the tray icon to pause or quit. Records stay on the PC in `%LOCALAPPDATA%\XiMonitor` by default. Both heatmaps and performance snapshots are opt-in. Daily key counters store frequencies without typed text or key order. The screenshots use sample data. [Privacy](docs/PRIVACY.md)

Under **设置 → 关于**, select **检查更新** to check GitHub for the latest stable release. Quit Xi from the tray before starting a new copy.

![About Xi](docs/images/about.png)

## Development

The C++ collector runs in the background. The WinUI 3 dashboard starts on demand.

[Guide](docs/GUIDE.md) · [FAQ](docs/FAQ.md) · [Build and benchmarks](docs/BUILD.md) · [Architecture](docs/ARCHITECTURE.md) · [Contributing](CONTRIBUTING.md) · [Security](SECURITY.md) · [Changelog](CHANGELOG.md) · [Third-party notices](THIRD_PARTY_NOTICES.md)
