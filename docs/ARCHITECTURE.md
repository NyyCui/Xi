# 数据流

1. [C++ 常驻端](../Core/main.cpp) 采集资源、前台和输入计数，按分钟分组，在 SQLite 事务成功后释放待写入数据。
2. [历史索引](../Center/HistoryIndex.cs) 以增量检查点构建小时与每日汇总。旧版记录保留原有粒度。
3. [读取器](../Center/AnalyticsLoader.cs) 在后台读取同一快照，切页取消过期查询。应用与进程由 [SoftwareLedger](../Center/SoftwareLedger.cs) 合并。
4. [图表](../Center/LevelCharts.cs) 分别展示有效采样均值和峰值。[任务栏](../Core/taskbar.h) 和 [桌面组件](../Core/motion.h) 由常驻端绘制。
5. [实时页](../Center/LiveDashboard.cs) 按可见性控制采样，与历史存储独立。[系统诊断](../Center/HealthLog.cs) 限制每种查询的事件数，再对照本机回溯记录。
6. [温度采样](../Core/temperature.h) 在独立进程中按需调用系统目录的 AMD ADL。按 [AMD 的传感器定义](https://github.com/GPUOpen-LibrariesAndSDKs/display-library/blob/master/include/adl_defines.h) 只取 ADL_PMLOG_TEMPERATURE_CPU。主程序与辅助进程使用匿名管道，超时停止，后台失败后退避重试。
