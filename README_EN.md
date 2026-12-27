<div align="center">

<img src="docs/images/xi.png" width="72" alt="Xi icon">

# 汐 · Xi

**A Windows taskbar monitor with a history you can explore.**

[![Release](https://img.shields.io/github/v/release/NyyCui/Xi?color=2563eb&label=Release)](https://github.com/NyyCui/Xi/releases/latest)
[![Downloads](https://img.shields.io/github/downloads/NyyCui/Xi/total)](https://github.com/NyyCui/Xi/releases)
[![Windows x64](https://github.com/NyyCui/Xi/actions/workflows/windows.yml/badge.svg?branch=main)](https://github.com/NyyCui/Xi/actions/workflows/windows.yml)
[![GPL v3](https://img.shields.io/badge/license-GPLv3-blue)](LICENSE)

**[Download the portable Windows x64 ZIP](https://github.com/NyyCui/Xi/releases/latest/download/Xi-win-x64.zip)** · [Changelog](CHANGELOG.md) · [Guide in Chinese](docs/GUIDE.md) · [简体中文](README.md)

</div>

Your PC freezes for a few seconds. By the time Task Manager opens, CPU usage is back to normal. What happened?

Turn on **Performance history** and Xi takes extra snapshots when load spikes. You can come back later and see which apps were busy. Click the blue wave in the tray to see where your time went, which apps you used and how much you typed.

![Screen time, keyboard and mouse counts, and a breakdown by hour](docs/images/overview.png)

**First run** · Extract the entire `Xi-win-x64.zip` archive, open the `Xi` folder and run `Xi.exe`. Keep the `runtime` folder alongside it. Supports Windows 10 version 2004 or later and Windows 11 on x64. No installer or account needed.

**Upgrading** · Quit Xi from the tray, extract the new version to a fresh folder and launch it. If you keep your data inside the old program folder, move it first from Settings.

## How often did you hit Backspace in VS Code?

This keyboard shows just one app. Of 8,581 keystrokes, Space came first with 691 presses. Backspace came second with 405. Switch to a game and the busiest keys might be W, A, S and D.

<p align="center"><img src="docs/images/app-heat.png" width="620" alt="VS Code keyboard heatmap and the four most used keys"></p>

In **Keyboard & mouse**, turn on **Key heatmap** and **Per-app key counts**. After using an app, select it under **Show** and hover over a key for its count and share. Xi keeps daily counts for each key. It doesn't store typed text or key order.

<details>
<summary>Which app got the most keystrokes? Which got the most clicks?</summary>

Select an hour on the chart. Between 2 and 3 pm, 848 of the 1,724 keystrokes went to Notepad. Switch to clicks and File Explorer takes the lead.

<img src="docs/images/input-hour.png" width="48%" alt="Keystrokes by app"> <img src="docs/images/clicks-hour.png" width="48%" alt="Clicks during the same hour">

[See the keyboard across all apps](docs/images/keyboard.png). Mouse stats include left, middle and right clicks, scroll steps and estimated pointer travel.

</details>

## What happened at 3:51 pm?

Enable **Performance history** in **Resources → History**. Next time your PC slows down, select the hour, choose **Peak first** and expand a minute with a snapshot.

Here's the same snapshot sorted by CPU on the left and bytes read on the right. Expand an app to see the individual processes.

<img src="docs/images/replay.png" width="48%" alt="CPU use at 3:51 pm"> <img src="docs/images/replay-io.png" width="48%" alt="Processes ranked by bytes read">

[Live graphs](docs/images/live.png) let you pause the last 60 seconds. For a crash, open the event in [Diagnostics](docs/images/health.png) and look for snapshots within five minutes of it.

<details>
<summary>How often does Xi sample?</summary>

With history enabled, Xi normally takes a snapshot every five minutes. It samples more often when CPU reaches 80% or memory reaches 85%. The 30-day and 500,000-process limits apply only to performance snapshots.

![Average and peak load plotted separately](docs/images/trends.png)

</details>

## Is the app you use the longest the one you switch to most?

Rank **Apps** by time, keystrokes, clicks, switches or longest session. A browser with a dozen processes takes one row. Select it to compare with the previous period and find its busiest hours.

![App ranking with first and last activity, keyboard counts and clicks](docs/images/application-dashboard.png)

[Expand individual processes](docs/images/app-members.png), set a daily reminder or choose **View timeline** to jump to the times you used that app.

## Does answering a message break a focus session?

Between 9:00 and 10:15, you spent 43 minutes in your editor, 30 in the terminal and two replying to a message. Select the focus estimate in Overview and you'll see one session of **1 hour 13 minutes**.

![A two-minute break excluded from a 75-minute session](docs/images/time-focus.png)

Switch freely between apps in the Work category. If you switch to an app in the Other category and return within two minutes, the session continues and the break is deducted. The default threshold is 30 minutes of work. Change it next to the timeline. If you use your browser for documentation, you can classify it as Work in **Apps**.

Switch to a week or month to compare activity by weekday and hour. Export daily totals as CSV under **Settings → Tracking & data**.

## Where did your hotspot data go?

Select a busy hour under **Network** to compare downloads and uploads, then open the minute breakdown. Set a monthly budget to see how much you have left.

![Hourly downloads and uploads with a selected interval](docs/images/network-trend.png)

**App usage** shows the history Windows provides for the current network. The trends chart measures transfers across physical adapters, so the totals can differ. Under **Diagnostics**, sample app speeds for three seconds or check gateway latency.

## How much space should Xi take up?

<p align="center"><img src="docs/images/dock.gif" width="330" alt="The desktop strip expands on hover"></p>

Dock Xi as a thin strip at the edge of the screen. Hover to expand it, or select the active docking mode again to leave just the tray icon. Taskbar monitoring is optional. All three layouts let you choose and reorder metrics.

![Three taskbar layouts](docs/images/taskbar.png)

Choose **Test temperature** under **Settings → Tracking & data** to see the source of each reading. Some AMD systems expose CPU temperature through the installed driver. Xi can also use sensors on supported HP and Dell models. If a reading is missing, try Core Temp or enable shared memory in HWiNFO. [Supported sources](docs/GUIDE.md#cpu-温度来源)

## What does Xi use in the background?

The C++ monitor stays in the background. The WinUI 3 interface starts when you open the statistics window. We sampled v1.5.0 on one idle AMD PC for about 60 seconds per mode, including the helper process in taskbar mode.

| Statistics window closed | Average CPU across all cores | Average private memory |
| --- | ---: | ---: |
| Tray only | 0.0032% | 7.40 MiB |
| Taskbar enabled | 0.0292% | 10.92 MiB |

[Build and test instructions](docs/BUILD.md) · [Architecture](docs/ARCHITECTURE.md)

## Data and updates

- Records stay on the PC in `%LOCALAPPDATA%\XiMonitor` by default. Changing the storage folder moves your data. Right-click the tray icon to pause or quit. [Privacy](docs/PRIVACY.md)
- Key heatmaps, per-app key counts and performance history are off by default. The activity screenshots use sample data.
- Choose English or Simplified Chinese in **Settings → General → Language**. The menu button in the upper left folds the sidebar down to icons.
- Under [Settings → About](docs/images/about.png), select **Check for updates** to query GitHub for the latest stable version. [All releases](https://github.com/NyyCui/Xi/releases)

[FAQ](docs/FAQ.md) · [Contributing](CONTRIBUTING.md) · [Security](SECURITY.md) · [Third-party notices](THIRD_PARTY_NOTICES.md) · [GPL v3](LICENSE)
