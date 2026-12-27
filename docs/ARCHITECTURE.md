# 数据流

1. [C++ 常驻端](../Core/main.cpp) 采集资源、前台和输入计数，按分钟分组，在 SQLite 事务成功后释放待写入数据。
2. [历史索引](../Center/HistoryIndex.cs) 以增量检查点构建小时与每日汇总。旧版记录保留原有粒度。
3. [读取器](../Center/AnalyticsLoader.cs) 在后台读取同一快照，切页取消过期查询。应用与进程由 [SoftwareLedger](../Center/SoftwareLedger.cs) 合并。
4. [图表](../Center/LevelCharts.cs) 分别展示有效采样均值和峰值。[任务栏](../Core/taskbar.h) 和 [桌面组件](../Core/motion.h) 由常驻端绘制。
5. [实时页](../Center/LiveDashboard.cs) 按可见性控制采样，与历史存储独立。[系统诊断](../Center/HealthLog.cs) 限制每种查询的事件数，再对照本机回溯记录。
6. [温度采样](../Core/sensors.h) 优先读共享内存。[CPU 辅助进程](../Core/temperature.h) 按需访问本机 WMI 或系统目录的 AMD ADL，后者只取 [ADL_PMLOG_TEMPERATURE_CPU](https://github.com/GPUOpen-LibrariesAndSDKs/display-library/blob/master/include/adl_defines.h)。[厂商传感器](../Core/cpu_external.h) 仅在自动模式下按整机厂商查询 [HP CMI](https://h20331.www2.hp.com/hpsub/downloads/cmi_whitepaper.pdf#page=10) 和 [Dell Command &#124; Monitor](https://www.dell.com/support/manuals/en-pg/command-monitor/dcm_rg_10.9/dcimnumericsensor?guid=guid-73240455-4440-463b-a011-b1c2e450053d&lang=en-us)，校验 CPU 名称、传感器状态和温度单位。匿名管道串行收发，超时后结束进程并延迟重试。[显卡选择](../Core/gpu_temperature.h) 用适配器 LUID 关联 Windows 计数器，手动读取时可按 PCI 地址查询系统 NVML。
