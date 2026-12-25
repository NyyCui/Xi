<div align="center">

<img src="docs/images/xi.png" width="76" alt="Xi">

# 汐 · Xi

**See how your PC runs and where your time goes.**

[![Release](https://img.shields.io/github/v/release/NyyCui/Xi?color=2563eb)](https://github.com/NyyCui/Xi/releases/latest)
[![Downloads](https://img.shields.io/github/downloads/NyyCui/Xi/total)](https://github.com/NyyCui/Xi/releases)
[![Windows x64](https://github.com/NyyCui/Xi/actions/workflows/windows.yml/badge.svg?branch=main)](https://github.com/NyyCui/Xi/actions/workflows/windows.yml)
[![Stars](https://img.shields.io/github/stars/NyyCui/Xi)](https://github.com/NyyCui/Xi/stargazers)
[![GPL v3](https://img.shields.io/badge/license-GPLv3-blue)](LICENSE)

**[Download Windows x64 ZIP](https://github.com/NyyCui/Xi/releases/latest/download/Xi-win-x64.zip)**　·　[All releases](https://github.com/NyyCui/Xi/releases)　·　[简体中文](README.md)

</div>

How many times did you press Backspace today? Which app took most of your afternoon? Did CPU usage spike for a few seconds or stay high for an hour? Xi tracks input counts, foreground time and system load on your PC. No account or installation required. The interface is in Simplified Chinese.

![Daily dashboard](docs/images/overview.png)

*The screenshots and animation use sample data from isolated UI tests.*

## Get started

1. On Windows 10 version 2004 (build 19041) or newer, including Windows 11 x64, download **Xi-win-x64.zip** from [the latest release](https://github.com/NyyCui/Xi/releases/latest). Choose the portable archive rather than GitHub’s source archive.
2. Extract everything and run `Xi/Xi.exe`. Keep the adjacent `runtime` folder. Choose your desktop layout on first launch.
3. Click the tray icon to open the dashboard. Closing the dashboard leaves collection active. Right-click the icon to pause or quit.

Before updating, quit Xi and back up the data directory. Extract the new version to a fresh folder. Re-enable automatic startup if the executable moved.

## Which keys get the most use?

![Daily key frequencies](docs/images/keyboard.png)

- **Keyboard** shows total key presses, the busiest minute and average presses per minute with keyboard activity. One character can take several presses.
- **Heatmap** is off by default. Enable keyboard counting and the heatmap in 键鼠统计. Hover over a key or click it to see its frequency. Earlier totals cannot be split into keys retroactively.
- **Mouse** separates left, middle and right clicks, wheel steps and estimated pointer travel in pixels. Explore the hourly charts or expand an app to compare input counts.

## Where did the day go?

Xi groups recognized processes by app. Expand an entry to see foreground duration, switches and input counts. A daily limit sends a reminder and keeps the app running.

Compare work and entertainment across 24 hours, check late-night use and explore the 52-week activity calendar and personal records. Focus time estimates continuous use of an app for at least 30 minutes. Compare periods or export daily totals as CSV.

## On the desktop

<img src="docs/images/dock.gif" alt="An edge strip expanding into a panel" width="330">

Hover over the edge strip to expand it. Blue shows CPU and purple shows memory. Scroll to switch views or pin the panel. Choose tray-only mode to hide the widget entirely.

**Taskbar monitoring** is optional. Choose A for a single line, B for two compact rows (default on first use) or C for small gauges. Reorder metrics and choose a transparent, translucent or pill background. The overlay can hide when space is limited.

![Taskbar options](docs/images/taskbar.png)

## Understanding spikes

![CPU and memory averages and peaks](docs/images/trends.png)

Solid lines show interval averages and dashed lines show sample peaks. A brief 100% reading can coexist with a 53% hourly average. Drill down to minutes. Gaps indicate missing readings.

Check network totals, Windows app traffic history, disk usage, battery health and system events. CPU and GPU temperatures, fans and NVMe health depend on driver and device support. A dash means unavailable.

## Local data and overhead

Collection starts on first launch. Xi can store app paths, process identifiers, activity times and input counts locally in `%LOCALAPPDATA%\XiMonitor`. It does not store typed text, key sequences, window titles or pointer trails. The database has no extra encryption. Settings allow moving it to another folder. Use Xi only with the device user's consent.

The C++ collector runs separately from the on-demand WinUI 3 dashboard. One local test per mode used simulated input, 4 seconds of warm-up and 20 seconds of sampling. Values below are final working sets, not memory limits.

| Tray | Edge strip | Panel | Taskbar |
| --- | --- | --- | --- |
| 21.45 MiB | 19.18 MiB | 20.36 MiB | 28.57 MiB |

The separate dashboard reached about 335 MiB during a 12-page light/dark test with screenshot capture. This measures a test peak, not idle usage. Hardware and settings affect results.

## Project links

The following guides are in Chinese.

[Guide](docs/GUIDE.md) · [Privacy](docs/PRIVACY.md) · [Build](docs/BUILD.md) · [Architecture](docs/ARCHITECTURE.md) · [FAQ](docs/FAQ.md) · [Contribute](CONTRIBUTING.md) · [Security](SECURITY.md) · [Changelog](CHANGELOG.md)

[GNU GPL v3](LICENSE) · [Third-party notices](THIRD_PARTY_NOTICES.md)
