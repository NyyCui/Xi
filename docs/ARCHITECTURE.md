# 数据流

1. [C++ 常驻端](../Core/main.cpp) 采集资源、前台和输入计数，按分钟分组，在 SQLite 事务成功后释放待写入数据。
2. [历史索引](../Center/HistoryIndex.cs) 以增量检查点构建小时与每日汇总。旧版记录保留原有粒度。
3. [读取器](../Center/AnalyticsLoader.cs) 在后台读取同一快照，切页取消过期查询。应用与进程由 [SoftwareLedger](../Center/SoftwareLedger.cs) 合并。
4. [图表](../Center/LevelCharts.cs) 分别展示有效采样均值和峰值。[任务栏](../Core/taskbar.h) 和 [桌面组件](../Core/motion.h) 由常驻端绘制。
