# 待办助手

一款轻量的 Windows 桌面待办工具：透明窗口、日／月／年度任务、图钉穿透展示，以及可自定义的颜色和图片背景。无需登录，任务保存在本机。

**当前版本：1.6** · [下载程序](https://github.com/674344331/TodoAssistant/releases/download/1.6/TodoAssistant-1.6-win7-win11.zip) · [下载源码](https://github.com/674344331/TodoAssistant/releases/download/1.6/TodoAssistant-1.6-source.zip) · [版本记录](https://github.com/674344331/TodoAssistant/releases)

## 演示

![待办助手功能演示](assets/demo.gif)

演示使用隔离的示例数据，由实际程序界面生成；图钉模式的点击穿透需在本机体验。

| 待办清单 | 固定展示 | 设置 |
| --- | --- | --- |
| <img src="assets/preview.png" width="260" alt="待办助手清单" /> | <img src="assets/pinned-preview.png" width="260" alt="图钉固定展示与分页" /> | <img src="assets/settings-preview.png" width="260" alt="配色与背景图片设置" /> |

## 开始使用

1. 从 [Release](https://github.com/674344331/TodoAssistant/releases/latest) 下载 `TodoAssistant-1.6-win7-win11.zip` 并完整解压。
2. 双击 `DeskTodo.exe`。请保留同目录的 `DeskTodo.exe.config`。
3. 在“今日／本月／年度”中输入任务，按 Enter 添加；在设置中调整自启动、轮播和外观。

兼容目标为 **Windows 7 原版（不强制 SP1）至 Windows 11，x86/x64**。程序使用已有的 .NET Framework 3.5 或完整 .NET Framework 4.x，无需 WebView2 或浏览器内核。遇到启动问题可运行程序包内的 `EnvironmentCheck.vbs` 检查环境。

已在 Windows 11 上验证 CLR 2 和 CLR 4 两条运行路径；**Windows 7 实机及重启自启动仍待验证**。兼容目标不等于所有系统组合均已实测。

## 常用操作

| 功能 | 用法 |
| --- | --- |
| 完成与编辑 | 勾选完成，再点恢复；双击标题编辑。 |
| 调整顺序 | 拖动任务左侧 `≡`，或右键“上移／下移”；顺序自动保存。 |
| 日／月／年度 | 日任务保留往期未完成项；月、年任务完成后本期保留删除线，下期恢复未完成。永久删除后不再循环出现，历史保留。 |
| 窗口大小 | 编辑状态下拖动四边、四角；也可在设置中调整宽高。 |
| 固定展示 | 点击设置旁的图钉，只保留分类和清单。**仅图钉可点击，其余区域鼠标穿透**；再点图钉恢复编辑。 |
| 长列表 | 固定展示时自动分页，读完当前分类全部页再切换；图钉上滚轮可手动翻页，并暂停自动展示 10 秒。 |
| 外观 | 设置背景色、字体颜色、字号、不透明度及 PNG/JPG/BMP 背景图片；图片可选择等比裁剪、完整显示或拉伸。 |
| 托盘恢复 | 看不清时，右键托盘 →“恢复默认配色”；只重置背景色、字体颜色。也可单独移除背景图片。 |
| 历史与备份 | 设置中查看历史、打开数据目录或立即备份；往期日任务误勾后可在历史中恢复。 |

窗口最低 260×220，字号最低 10，背景不透明度最低 10%；尺寸随系统缩放并受屏幕工作区限制。每页默认停留 6 秒，可设为 3–60 秒。设置内可收起到托盘，托盘菜单或设置底部可退出程序。

### 1.6 更新

- 修复自定义色板丢失：添加颜色后，即使取消选色框，也会保留色板；取消不会应用当前选色。
- 托盘新增恢复默认配色，保留自定义色板、图片及其他配置。
- 支持本地背景图片、显示方式和图片透明度；图片复制到数据目录，不依赖原图位置，也不上传网络。

## 数据与升级

数据位于 `%LOCALAPPDATA%\DeskTodo`：`logs` 保存历史，`settings.json` 保存设置，`assets` 保存背景图片，`backups` 保存备份。

升级时先从托盘退出旧程序，再解压新版；原任务和设置继续使用。恢复备份前先退出并保留当前数据副本，完整替换 `logs`，不要合并不同备份的日志；需要恢复外观时同步恢复 `settings.json`、`assets`。

**1.5 起新增排序日志。排序后的数据需要 1.5 或更新版本读取；回退更早版本请使用升级前备份。**

## 从源码编译

构建电脑需启用／安装 **.NET Framework 3.5 组件**，并具备 **.NET Framework 4.5 或更高版本的 C# 5 编译器**。无需 Visual Studio、NuGet 或现代 `dotnet` SDK；构建环境要求与运行环境要求不同。

双击 `src/build.cmd`，产物位于 `src/out/`。源码 Release 包直接包含源码文件，解压后双击根目录的 `build.cmd`。建议使用较短的解压路径，以兼容旧 .NET 的路径长度限制。

```powershell
# 在仓库根目录编译
powershell.exe -NoProfile -ExecutionPolicy Bypass -File .\src\build.ps1

# 在同时具备 .NET 3.5 和 4.x 的测试机上验证
powershell.exe -NoProfile -ExecutionPolicy Bypass -File .\src\test.ps1
```

脚本只为当前进程设置执行策略；测试使用隔离数据，不修改自启动。构建限定 .NET 3.5 API、CLR 2 元数据和 x86，并通过配置优先选择 CLR 2、回退 CLR 4。详见 [编译说明](src/BUILD.txt) 和 [验证记录](src/TEST-RESULTS.txt)。

## 项目目录

```text
app/       可运行程序及配置
src/       源码、编译脚本与测试
assets/    README 截图和演示 GIF
```

发行压缩包放在 GitHub Releases，临时构建产物、运行数据和本机备份不加入源码提交。
