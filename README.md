# 待办助手

Windows 桌面透明待办清单。今天安排明天的事，在日历里回看完成记录。工作时可以固定清单，让鼠标穿透窗口，也可以把它收到屏幕边缘。无需登录，任务和设置保存在本机。

| 版本 | 下载 | 更多 |
| --- | --- | --- |
| **[2.0 正式版](https://github.com/674344331/TodoAssistant/releases/tag/2.0)** | [Windows 程序](https://github.com/674344331/TodoAssistant/releases/download/2.0/TodoAssistant-2.0-win7-win11.zip) · [源码](https://github.com/674344331/TodoAssistant/releases/download/2.0/TodoAssistant-2.0-source.zip) | [SHA-256](https://github.com/674344331/TodoAssistant/releases/download/2.0/SHA256SUMS-2.0.txt) |
| **[2.0.1 预发布版](https://github.com/674344331/TodoAssistant/releases/tag/2.0.1)** | [Windows 试用包](https://github.com/674344331/TodoAssistant/releases/download/2.0.1/TodoAssistant-2.0.1-win7-win11.zip) · [源码](https://github.com/674344331/TodoAssistant/releases/download/2.0.1/TodoAssistant-2.0.1-source.zip) | [测试资料](https://github.com/674344331/TodoAssistant/releases/download/2.0.1/TodoAssistant-2.0.1-QA.zip) · [SHA-256](https://github.com/674344331/TodoAssistant/releases/download/2.0.1/SHA256SUMS-2.0.1.txt) |

**2.0.1 试用说明**　主清单添加未来任务后回到今天，日历保留选中日期。解除固定后恢复原分类和阅读位置。勾选长列表更流畅，「立即备份」会先保存当前设置。旧系统和多屏环境仍待实测，详见 [68 项验收清单](docs/QA-2.0.md)和[评审报告](docs/QA-2.0.1-results.md)。

## 快速开始

1. 完整解压所选版本的 Windows 程序包。保留同目录的 `DeskTodo.exe.config`，双击 `DeskTodo.exe`。
2. 选择「今日」「本月」或「年度」，输入标题并按 Enter 添加。安排未来任务时，先在「今日」底部选择日期。
3. 勾选完成，再点撤销。双击标题编辑，拖动 `≡` 排序。拖动窗口边框调大小，右键托盘图标可恢复默认配色。

**升级或试用前**　先从托盘退出旧版，备份 `%LOCALAPPDATA%\DeskTodo` 整个目录，再启动新版。原任务和设置会自动沿用。[回退须知](#数据与回退)

## 演示

![待办助手 2.0 实际界面演示](assets/demo.gif)

## 2.0 新功能

| 功能 | 如何使用 |
| --- | --- |
| 日历与计划 | 选中日期后展开日、月、年分组。日计划可筛选未来 7 天、30 天或全部未来，点「更多」可改期。 |
| 透明清单 | 在「设置 → 外观与背景」调整背景不透明度（10%–100%）。[清单](assets/preview.png)文字保留原色，按钮悬停或输入框聚焦时才显示衬底。支持[深色配色](assets/dark-preview.png)和本地背景图。 |
| 边缘吸附 | 在「设置 → 边缘吸附」启用左、上或右侧。拖近边缘或越界后松手，移开鼠标收起，悬停或单击边签展开。吸附距离默认 3%，可调 0%–20%。 |
| 固定与轮播 | 点击图钉进入[固定展示](assets/pinned-preview.png)，清单可穿透点击。长列表自动翻页，在图钉上滚动可手动翻页。分类轮播、翻页间隔和动画可单独调整。 |
| 定点提醒 | 默认每整点检查今日及逾期的未完成日任务。选「每天指定时刻」可添加多个时间。智能模式在贴边收起时用气泡，其余时间请求系统通知。也可选「桌面气泡」并点击「测试提醒」。 |

### 日历如何记录完成情况

| 日计划与当日办结 | 月计划 | 年计划 |
| --- | --- | --- |
| <img src="assets/calendar-day.png" width="290" alt="所选日期的日计划与月年办结记录" /> | <img src="assets/calendar-month.png" width="290" alt="月计划和当月进度" /> | <img src="assets/calendar-year.png" width="290" alt="年计划和跨年切换" /> |

- **日计划**到期当天正常显示，次日仍未完成才逾期。补办只在实际完成日计一次，原计划日保留去向。当天完成的事项带删除线，日历星标表示当天的日计划全部完成。
- **月计划和年计划**可以在当前周期勾选或撤销，下个周期自动重置。可回看往期记录、预览未来周期。永久删除会停止后续循环并保留历史。

<details>
<summary>查看设置、边缘吸附和定点提醒</summary>

| 设置分类 | 边缘吸附 | 定点提醒 |
| --- | --- | --- |
| <img src="assets/settings-preview.png" width="260" alt="七个设置分类" /> | <img src="assets/dock.png" width="260" alt="吸附距离和收展延迟" /> | <img src="assets/reminders.png" width="260" alt="提醒时段和提醒方式" /> |

在「设置 → [关于](assets/about.png)」核对版本号。程序退出后不提醒，电脑休眠期间错过的提醒不补发。

</details>

## 数据与回退

通过「设置 → 启动与数据」可以立即备份或打开数据目录。`logs` 保存任务日志，`assets` 保存背景图，`settings.json` 保存配置。

首次新增日计划（包括今天）或改期并写入新版日志前，程序会自动备份到 `backups\before-scheduling-v2-*`。**1.6 无法读取新版日志**。如需回退，请先退出程序并另存当前数据，再还原升级前的完整备份。备份中不包含之后的改动。

## 兼容与编译

兼容目标为 Windows 7 原版至 Windows 11（x86/x64），运行需 .NET Framework 3.5 或完整 4.x。无法启动时可运行 `EnvironmentCheck.vbs`。已在 Windows 11 验证 CLR 2 和 CLR 4，两套环境各通过 28 组核心测试及 WPF 界面测试。旧系统实机、重启自启动及真实系统通知仍待验证。

编译需 .NET Framework 3.5 组件和 4.5 或更新版本提供的 C# 5 编译器。使用上方源码包时双击根目录的 `build.cmd`，从 GitHub 仓库构建时双击 `src/build.cmd`。程序和配置生成在脚本旁的 `out` 目录。

[编译与测试步骤](src/BUILD.txt) · [测试记录](src/TEST-RESULTS.txt) · [历史版本](https://github.com/674344331/TodoAssistant/releases)
