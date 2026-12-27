#pragma once
#include <windows.h>

// Core UI runs on the monitor's message thread. Choose a language only on
// startup/settings changes, never query the OS or open files in the paint path.
// Keep the recorded event names stable across languages for historical queries.
namespace XiText
{
inline bool english = false;
constexpr bool useEnglish(int preference, LANGID system)
{
    // Same [Xi] Language values as the statistics center. Unknown values follow Windows.
    return preference == 2 || (preference != 1 && PRIMARYLANGID(system) != LANG_CHINESE);
}
inline void selectLanguage(int preference)
{
    english = useEnglish(preference, GetUserDefaultUILanguage());
}

struct Text
{
    const wchar_t *zh, *en;
    const wchar_t *operator()() const { return english ? en : zh; }
};

inline constexpr Text name{L"汐", L"Xi"};
inline constexpr Text trayTip{L"汐 · 单击打开统计中心，右键调整显示方式", L"Xi · Click for statistics, right-click for options"};
inline constexpr Text statistics{L"统计中心", L"Statistics"};
inline constexpr Text settings{L"设置", L"Settings"};
inline constexpr Text modes[]{{L"横向悬浮窗", L"Floating bar"}, {L"竖向贴边", L"Side dock"}, {L"完全贴边 · 细条", L"Edge strip"}};
inline constexpr Text trayOnly{L"仅托盘", L"Tray only"};
inline constexpr Text resume{L"继续统计", L"Resume tracking"};
inline constexpr Text pause{L"暂停统计", L"Pause tracking"};
inline constexpr Text exitAfterMove{L"迁移完成后退出汐", L"Exit Xi after moving data"};
inline constexpr Text exit{L"退出汐", L"Exit Xi"};

// Floating panel. The short labels also fit the 76-DIP side dock.
inline constexpr Text download{L"下载", L"Down"};
inline constexpr Text keyboard{L"键盘", L"Keys"};
inline constexpr Text mouse{L"鼠标", L"Clicks"};
inline constexpr Text active{L"活跃", L"Active"};
inline constexpr Text today{L"今日", L"Today"};
inline constexpr Text session{L"连续", L"Session"};
inline constexpr Text foreground{L"前台", L"App"};
inline constexpr Text minutes{L" 分", L"m"};
inline constexpr Text pausedBar{L"统计已暂停 · 右键继续", L"Paused · Right-click to resume"};
inline constexpr Text paused{L"已暂停", L"Paused"};
inline constexpr Text pausedShort{L"暂停", L"Paused"};
inline constexpr Text tabs[]{{L"状态", L"System"}, {L"键鼠", L"Input"}, {L"时间", L"Time"}};
inline constexpr Text normalMode{L"常规模式", L"Expand"};
inline constexpr Text stripMode{L"完全贴边", L"Edge strip"};

// Taskbar. The vertical layout uses short labels, menus use full names.
inline constexpr Text styles[]{{L"A   单行", L"A   Single line"}, {L"B   紧凑双行", L"B   Compact rows"},
                               {L"C   微型仪表", L"C   Mini gauges"}};
inline constexpr Text metrics[]{{L"网速", L"Network speed"}, {L"CPU", L"CPU"}, {L"GPU", L"GPU"},
                                {L"温度", L"Temperature"}, {L"内存", L"Memory"}, {L"键鼠", L"Keyboard and mouse"}};
inline constexpr Text shortMetrics[]{{L"网速", L"Net"}, {L"CPU", L"CPU"}, {L"GPU", L"GPU"},
                                     {L"温度", L"Temp"}, {L"内存", L"RAM"}, {L"键鼠", L"Input"}};
inline constexpr Text disabled{L"未开启", L"Off"};
inline constexpr Text keyTotal{L"键 ", L"Keys "};
inline constexpr Text clickTotal{L"   鼠 ", L"   Clicks "};
inline constexpr Text missing{L"暂无读数", L"Unavailable"};
inline constexpr Text overview{L"实时概览", L"Live overview"};
inline constexpr Text recording{L"正在统计", L"Tracking"};
inline constexpr Text taskbarHint{L"单击查看详情     ·     右键配置显示", L"Click for details   ·   Right-click for options"};
inline constexpr Text showTaskbar{L"显示在任务栏", L"Show on taskbar"};
inline constexpr Text temperatureOptions[]{{L"CPU 与 GPU", L"CPU and GPU"}, {L"仅 CPU", L"CPU only"}, {L"仅 GPU", L"GPU only"}};
inline constexpr Text temperatureDisplay{L"温度显示", L"Show temperatures"};
inline constexpr Text resetOrder{L"恢复默认顺序", L"Restore default order"};
inline constexpr Text moveFirst{L"移到首位", L"Move to front"};
inline constexpr Text hideFullscreen{L"全屏时隐藏", L"Hide in full screen"};
inline constexpr Text taskbar{L"任务栏组件", L"Taskbar widget"};

// Notifications.
inline constexpr Text openError{L"无法打开 XiCenter.exe，请检查安装目录。", L"Can't open XiCenter.exe. Check the Xi folder."};
inline constexpr Text trafficLimit{L"本月累计流量已达到设置的提醒阈值。", L"You reached your monthly data limit."};
inline constexpr Text takeBreak{L"已经持续使用一段时间，起来活动一下吧。", L"Time to get up and stretch."};
inline constexpr Text memoryAlert{L"内存占用达到提醒阈值。", L"Memory usage reached your alert threshold."};
inline constexpr Text saveError{L"统计记录暂时无法保存，请检查磁盘空间。", L"Can't save statistics. Check your free disk space."};
inline constexpr Text startupHint{L"汐已在后台运行。单击托盘图标查看统计，右键可调整显示方式。",
                                  L"Xi is running in the background. Click the tray icon for statistics or right-click for options."};
inline constexpr Text dailyLimit{L"%s 今天已使用 %llu 分钟，已达到每日上限。", L"%s reached its daily limit at %llu minutes today."};
inline constexpr Text cpuAlert{L"持续高负载 · CPU ≥ %d%% 达 3 分钟", L"High CPU usage · At least %d%% for 3 minutes"};
inline constexpr Text temperatureAlert{L"高温提醒 · %s %d°C，已达到设置的 %d°C。", L"High temperature · %s at %d°C (limit %d°C)"};

// Storage warnings can appear before the tray icon is created.
inline constexpr Text storage{L"汐 · 数据存储", L"Xi · Data storage"};
inline constexpr Text locationError{L"无法读取存储位置，请检查文件。\n", L"Can't read the data location. Check this file.\n"};
inline constexpr Text readError{L"无法读取统计库，请检查磁盘或权限。\n", L"Can't read the database. Check the drive and permissions.\n"};
inline constexpr Text folderError{L"存储目录当前不可用，请检查磁盘或权限。\n", L"Data folder unavailable. Check the drive and permissions.\n"};
inline constexpr Text journalsFound{L"统计文件缺失且留有数据库日志，已停止写入。请检查目录。\n",
                                    L"Found database logs but no database. Writes are paused. Check this folder.\n"};
inline constexpr Text databaseError{L"本地统计库无法打开，请检查文件完整性和目录权限。\n",
                                    L"Can't open the database. Check the file and folder permissions.\n"};
inline constexpr Text missingHistory{L"没有找到原有统计数据，汐将从现在开始重新记录。\n",
                                     L"Previous data was not found. Xi will start a new history.\n"};
inline constexpr Text saveLocationError{L"无法记录数据位置，请检查目录权限。\n", L"Can't save the data location. Check folder permissions.\n"};
inline constexpr Text moveError{L"迁移后无法重新打开统计库。已保留数据，请检查存储目录后重新启动汐。",
                                L"Can't reopen the database after moving it. Your data is still there. Check the folder and restart Xi."};
inline constexpr Text reopenError{L"无法重新打开统计库，请检查数据目录后重新启动汐。", L"Can't reopen the database. Check the data folder and restart Xi."};
} // namespace XiText
