# 随手复制 · Markdown 表格修复

在 Obsidian 桌面端粘贴 AI 回答时，自动将断开的 Markdown 表格行接回去。Windows 托盘程序和此插件可分别使用。

## 安装

1. 从 [Releases](https://github.com/sunyia123/SuishouCopy/releases/latest) 下载 **SuishouCopy-Obsidian-v*.zip**。
2. 解压至目标库的 **.obsidian/plugins/**，确保 main.js 和 manifest.json 都位于 **suishou-markdown-paste** 子文件夹中。
3. 在 Obsidian 的设置里进入「第三方插件」，重新加载已安装插件列表，启用「随手复制 · Markdown 表格修复」。在笔记中照常按 Ctrl + V。

## 使用

- 在启用了「随手复制 · Markdown 表格修复」的 Obsidian 库里，照常按 Ctrl + V。插件从本次粘贴的文字中识别表格，合并被真实换行拆开的行和单独掉到下一行的末尾竖线，用 `<br>` 保留单元格换行。表格外的 Markdown 直接保留。粘贴可用 Ctrl + Z 撤销。
- 已粘贴的内容可连同表头、分隔行和出错的行一起选中，按 Ctrl + P 搜索「修复选中的 Markdown 表格」。如需把选区复制为普通文本，可搜索「复制为 Obsidian Markdown」。
- 在软件托盘图标上右键点击「复制为 Obsidian Markdown」，可以修复当前剪贴板里的 Markdown 表格并重新复制为纯文本。它会替换当前剪贴板的富文本格式，文件、图片及受保护内容会跳过。正常自动复制仍提供 Markdown 原文和适用的富文本。生成富文本时单元格内仅接受无属性的 `<br>` 换行。
- 识别范围为 18 万字符以内、带外侧竖线和表头分隔行的 Markdown 表格。代码块、独立公式块、正文段落和无法确定边界的行会保留。复制自网页的纯 HTML 表格或 Excel 制表符内容沿用原有粘贴方式。
- 自动修复插件独立工作，随手复制退出后仍有效。如需在另一个库使用，请把插件包中的 suishou-markdown-paste 文件夹放进该库的 .obsidian\plugins，再在 Obsidian 社区插件中启用。可随时在社区插件设置中停用。

## 本地运行

插件运行只需 main.js 和 manifest.json，无需编译。插件不联网、不后台读取剪贴板、不记录粘贴内容。自动修复和选区修复仅改变当前编辑器中的插入或选中内容，只有显式复制命令才写入系统剪贴板。检测到 Easy Typing 正在处理粘贴时使用其单次纯文本粘贴标志，不修改其配置。

## 验证

在源码的 obsidian 目录执行 node tests.js。测试覆盖断行、空行、代码、公式、引用、转义竖线、选择与粘贴事件。还可以用 Obsidian CLI 调用本地自检，在独立的内存节点中检查表格渲染。

    obsidian eval 'code=app.plugins.getPlugin("suishou-markdown-paste").checkRendering().then(x=>JSON.stringify(x))'

自检预期一次插入、4 行数据、12 个数据单元格和 6 处单元格换行。
