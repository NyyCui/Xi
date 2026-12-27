# 更新记录

## v1.5.0

### 简体中文

- 应用排行可以按时长、按键、点击、切入次数或最长连续使用排序。选中软件，看看和上期比多用了多久，再跳到它的时间轴。
- 总览里的专注估算可以点开了。工作类应用之间切换会接着算，短暂切出去的时间会扣掉。默认门槛为 30 分钟，可自行调整。
- 时间分析新增每日时间轴和跨天活动热力图。可筛选单个软件或专注时段，查看各段实际用时。
- 网络流量把下载和上传放在同一张图里。点选小时查看分钟明细，也能查应用流量、设置月额度或做即时诊断。
- 从 v1.3.0 升级还会获得中英文切换、可折叠侧栏、更多 CPU 温度来源，以及任务栏和统计写入修复。

### English

- Rank apps by time, keys, clicks, switches or longest session. Select one to compare periods and jump to its timeline.
- Open a focus session from Overview. Switching between work apps keeps it going. Short breaks are deducted. The default threshold is 30 minutes.
- Explore the daily timeline and hourly heatmaps across days. Filter by app or focus session to see exactly which apps contributed.
- Compare downloads and uploads on one chart. Drill into an hour, review app traffic, set a monthly budget or run diagnostics.
- Upgrading from v1.3.0 also brings English and Chinese UI, a collapsible sidebar, more CPU temperature sources, and fixes for taskbar and data storage.

## v1.4.0 · 本地开发版 / Local build

### 简体中文

- 在「设置 → 常规 → 语言」切换中英文。统计中心、托盘、桌面组件和任务栏会一起切换。
- 点左上角的菜单按钮，把侧栏收成一列图标。下次打开统计中心会保留这个选择。
- 任务栏用温度计区分温度和使用率，滚轮不再改变指标顺序。
- 任务栏、实时监控和温度历史自动查找 CPU 温度。部分 AMD 电脑可直接读取驱动，部分惠普和戴尔机型可使用已有的厂商传感器。
- 「检测温度」分别显示 CPU、GPU 的读数和来源。新增 Core Temp、AIDA64 和两种 Hardware Monitor，手动读取时也会检查独显。
- 最小化统计中心会暂停实时采样。恢复窗口后，网速和磁盘读写从新的采样间隔开始计算。
- 修复数据库写入中断后重试可能重复计数的问题。跨年导出可复用每日汇总。
- 目录扫描按变化大小排列，腾出空间最多的文件夹也能一眼看到。

### English

- Change the language in **Settings → General → Language**. The tray, desktop widget and taskbar switch with the statistics window.
- Collapse the sidebar to icons. Xi remembers your choice the next time you open the window.
- A thermometer marks temperatures on the taskbar. Scrolling keeps your metrics in place.
- The taskbar, live monitor and temperature history now detect CPU sensors automatically, including supported AMD drivers and HP and Dell sensor interfaces.
- See the source of each CPU and GPU temperature. Xi can now read Core Temp, AIDA64, LibreHardwareMonitor and Open Hardware Monitor, and check additional GPUs on demand.
- Minimizing the window pauses live sampling. Network and disk speeds use a fresh interval when you return.
- Fixed double counting after an interrupted database write. Multi-year CSV exports can reuse daily totals.
- Folder scans rank changes by size, so you can see where you freed up the most space.

## v1.3.0

- 「资源监控」可切换历史趋势和实时监控。对照过去 60 秒的 CPU、内存、GPU、磁盘和网速曲线，按占用或读写量找出最忙的应用。
- 「系统诊断」把应用崩溃、无响应、异常重启、更新和负载记录排成时间线。点开事件，可以对照前后 5 分钟内的性能快照。
- 在「设置 → 监控与数据」点击「检测温度」，可自动试读 CPU 温度。增强读取默认关闭。
- 设置精简为四个分类。搜索可跨分类查找选项，任务栏关闭时只保留开关。
- 任务栏三种样式都能选 CPU、GPU 或双温显示。实时测温复用独立进程，停止后释放。

## v1.2.0

- 在「键鼠统计」打开「按应用记录键位」，可以分别看每个软件的键盘热力图。
- 工作集快照并入「性能回溯」。选中快照后可按 CPU、内存、读取、写入排序，展开看进程明细。
- 在「设置 → 关于」查看版本，手动检查更新、查看新版变化并下载绿色包。
- 重新排版键鼠、应用、资源和网络详情，为长名称和小窗口留出空间。

## v1.1.0

- 新增性能回溯。打开「资源监控 → 性能回溯」后，从 CPU 或内存曲线进入分钟详情，展开查看当时的应用和进程排行。
- 支持峰值优先、仅有快照、同一分钟内切换采样时刻，以及按 CPU 或内存排序。原有工作集快照仍可查看。
- 回溯默认关闭，开启后复用常驻采样定时器，高负载时提高采样频率，按时间和记录数量滚动清理。
- 调整详情弹窗退出时的焦点、页面滚动和内容释放顺序，减少关闭闪烁与连续点击误触。

## v1.0.0

首个正式版。沿用 beta.2 的程序代码，更新中英文首页、键盘热力图与贴边演示。正式版本自动标记为 Latest，测试版单独发布。提供 Windows x64 绿色包和 SHA-256 校验文件。

## v1.0.0-beta.2

首个公开测试版，适用于 Windows x64。支持五种桌面显示方式、三种任务栏样式、应用与键鼠统计、资源曲线、长期回顾和 CSV 导出。

- 分开显示时段均值与采样峰值，支持查看分钟明细。
- 前台时长按分钟边界拆分，按键按发生日期归档。
- 自定义存储位置，支持迁移与数据缺失提醒。

首次使用请阅读隐私说明。已有用户请先退出旧版并备份数据。传感器和任务栏的可用性取决于设备、驱动和系统布局。

## v1.0.0-beta.1

首次自动构建遇到 WinRT 测试集合类型诊断，未发布二进制。beta.2 改用显式数组。
