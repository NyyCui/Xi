# Xi · 汐

[简体中文](README.md) · [Releases](https://github.com/NyyCui/Xi/releases) · [License](LICENSE)

A portable Windows monitor with a native C++ collector and an on-demand WinUI 3 dashboard. The interface is in Simplified Chinese.

![Average and peak CPU and memory usage with synthetic data](docs/images/trends.png)

## Run

On Windows 10 build 19041 or newer (x64), extract the entire release ZIP and launch `Xi.exe`. Keep the runtime folder beside it. Click the tray icon for the dashboard. Closing the dashboard keeps monitoring active. Right-click the tray icon to pause or exit. Exit before upgrading and back up your data first.

## Privacy

Local records include foreground apps, executable paths, keyboard and mouse counts and system samples. Key frequency tracking is optional and off by default. Xi does not store typed text or window titles. The default directory is `%LOCALAPPDATA%\XiMonitor`. The optional gateway test sends local network probes. Do not upload your database, settings or unredacted screenshots.

## Build

Use PowerShell 7.2+, VS 2022 C++ x64 build tools, Windows SDK 10.0.26100 and .NET 10 SDK. Run `./package.ps1` at the repository root to build the self-contained ZIP. See [build and test instructions](docs/BUILD.md) and [third-party notices](THIRD_PARTY_NOTICES.md).
