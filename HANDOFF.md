# 开发交接

先阅读 README.md 了解当前功能、运行方法与边界，再查阅 specs/writer-017.md（恢复）、writer-016.md（中文字体字号）、writer-015.md（服务商预设）、writer-014.md（聊天历史）。

技术栈：.NET 10 / C# / WPF / Open XML SDK。范围仅为文字编辑器，可嵌入表格、图片和基础公式。

验证：运行 scripts/verify.ps1 -OutputDirectory artifacts/checks。发布：scripts/update-desktop.ps1。源码修改后不要覆盖已运行且含未保存内容的窗口；发布脚本使用独立版本目录。

所有 evidence/ 和 artifacts/ 都是本机生成数据，不入库。不要提交 API Key、用户文档、聊天记录、恢复副本、机器清单或外部软件文件。测试所需的基础样本由检查程序生成。旧版环境探针是可选研究工具，不属于应用运行依赖。

当前本机完整验收218 PASS；干净克隆会跳过缺失的历史实机样本，因此以实际成功检查数为准。PDF文字层与独立分页打印已实现，详见specs/writer-018.md、writer-019.md及docs/print-validation.md。主编辑器已有基础自动分页。2026-11-14 继续 writer-021：编辑分页与打印共用正文栏宽，表格行/图片/公式按页对齐，超高对象在编辑器续页，视口外拖选会滚动。2026-11-16：打印预览、系统打印和 PDF 导出改用同一 PageSlicePlanner，超高图片或表格会续到后面的页，不再停在 WPF 分页器的第一页高度。150 段中文样本的页数和页内文字应保持不变。这些检查写在 tests/Writer.Checks 的 print-preview 与 paged-editing，需在 Windows 上运行 scripts/verify.ps1；本环境没有 .NET SDK 和 WPF 桌面，verify.ps1 未运行。横向合并表格在删行后把光标放回剩余单元格，避免按网格列数越界。工作区（Ctrl+Shift+O）已有“恢复备份管理”：可查看未使用的 session 和已恢复备份，删除所选、清理已恢复备份，或把已恢复备份留到下次启动再选。使用中的副本不能删除，启动恢复列表仍不含未移回的 restored 文件。本环境不能代替实机鼠标、输入法或实体打印。分页实机验收和复杂 DOCX 扩展仍未做。保留现有 DOCX 内容保护、导入另存副本和恢复加密机制。不得声称完整还原 WPS。