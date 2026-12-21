# 开发交接

先阅读 README.md 了解当前功能、运行方法与边界，再查阅 specs/writer-017.md（恢复）、writer-016.md（中文字体字号）、writer-015.md（服务商预设）、writer-014.md（聊天历史）。

技术栈：.NET 10 / C# / WPF / Open XML SDK。范围仅为文字编辑器，可嵌入表格、图片和基础公式。

验证：运行 scripts/verify.ps1 -OutputDirectory artifacts/checks。发布：scripts/update-desktop.ps1。源码修改后不要覆盖已运行且含未保存内容的窗口；发布脚本使用独立版本目录。

所有 evidence/ 和 artifacts/ 都是本机生成数据，不入库。不要提交 API Key、用户文档、聊天记录、恢复副本、机器清单或外部软件文件。测试所需的基础样本由检查程序生成。旧版环境探针是可选研究工具，不属于应用运行依赖。

当前本机完整验收218 PASS；干净克隆会跳过缺失的历史实机样本，因此以实际成功检查数为准。PDF文字层与独立分页打印已实现，详见specs/writer-018.md、writer-019.md及docs/print-validation.md。主编辑器已有基础自动分页。2026-11-14 继续 writer-021：编辑分页与打印共用正文栏宽，表格行/图片/公式按页对齐，超高对象在编辑器续页，视口外拖选会滚动。2026-11-16：打印预览、系统打印和 PDF 导出改用同一 PageSlicePlanner，超高图片或表格会续到后面的页，不再停在 WPF 分页器的第一页高度。150 段中文样本的页数和页内文字应保持不变。这些检查写在 tests/Writer.Checks 的 print-preview 与 paged-editing，需在 Windows 上运行 scripts/verify.ps1；本环境没有 .NET SDK 和 WPF 桌面，verify.ps1 未运行。横向合并表格在删行后把光标放回剩余单元格，避免按网格列数越界。工作区（Ctrl+Shift+O）已有“恢复备份管理”：可查看未使用的 session 和已恢复备份，删除所选、清理已恢复备份，或把已恢复备份留到下次启动再选。使用中的副本不能删除，启动恢复列表仍不含未移回的 restored 文件。本环境不能代替实机鼠标、输入法或实体打印。分页实机验收和复杂 DOCX 扩展仍未做。保留现有 DOCX 内容保护、导入另存副本和恢复加密机制。不得声称完整还原 WPS。

2026-11-17：恢复目录会自动清掉启动时不会列出的空白 session，以及已经释放的 .lock。进程释放自己的租约时删掉锁；若没有可恢复文档，空白 session 一并去掉。含文档的副本、正在使用的租约、已恢复备份和读不出的副本仍留下。某个文件删不掉就保留，不把程序打崩。本环境没有 .NET SDK 和 WPF 桌面，`scripts/verify.ps1` 未运行。编辑区分页未标为完成。

2026-11-17：新增 scripts/pack-desktop.ps1。它调用 scripts/update-desktop.ps1 做 win-x64 自包含发布（仍写入独立版本目录，不覆盖正在运行的 EXE），再把该目录打成 zip 到 git 忽略的 artifacts/packages/。解压后双击 IndependentOffice.Writer.exe，或双击同目录的独立文字.cmd。使用者不需要 Git、.NET SDK 或仓库脚本。scripts/desktop-setup.iss 是可选的 Inno Setup 源文件；没有 ISCC.exe 时仍然只生成 zip，不提交安装包、证书或编译器。检查在 scripts/check-pack.ps1，并由 scripts/verify.ps1 先调用；样本由检查程序生成。没有 SDK 时跳过真实发布，也不替换正在运行的程序。本环境没有 .NET SDK 和 WPF 桌面，verify.ps1 未运行。2026-11-21 交付尚未完成：指定 Windows 机器上的安装与启动验收、verify.ps1 全量回归、实体打印机、真实鼠标和输入法、复杂 DOCX、签名安装包。编辑区分页未标为完成，不得声称与 Word/WPS 版式一致。

2026-11-24：WRITER-022 增加普通超链接。插入菜单和 Ctrl+K 可写入显示文字以及 http(s)、mailto、文件路径或 #文档内位置；同一文本容器里编辑、删除和撤销。仿 Word 的 Hyperlink 样式、仿 WPS 的同名字符样式、文件链接和文档内锚点可以往返。简单 HYPERLINK 域保存为普通超链接。带未知开关的 HYPERLINK 域和链接内修订按原标记保留。链接内图片、其他域、段落修订和不受支持的表格仍拒绝打开，不改原文件。页眉页脚、脚注和批注若同时存在，状态栏说明它们不会写入副本。书签目的地、链接颜色和 PDF 可点击注释仍未做。本环境没有 .NET SDK 和 WPF 桌面，`scripts/verify.ps1` 未运行。不得声称与 Word/WPS 版式一致，也不得声称完整还原 WPS。

2026-12-17：补齐 .NET 10.0.405 环境并跑通 `scripts/verify.ps1`（282 PASS，0 警告 0 错误）。新增 `DocxStore.Compat.cs` 兼容导入模式（支持 Word/WPS 分节、样式与主题字体 `Hans`、中文字符/行缩进、多级列表、文本框及 `mc:AlternateContent`、脚注/尾注提取、BMP/GIF/WebP 转码缩放、模板表格控件）、表格横向合并与拆分、拖放打开、`.md`（含表格）/`.txt`（UTF-8/GB18030）导入导出、另存为（`Ctrl+Shift+S`）、安全剪贴板与截图粘贴、`#锚点` 跳转、`Ctrl+Enter` 分页符与 `Ctrl+\` 清除格式。已补充 MIT `LICENSE`、刷新 `README.md`，并用 `scripts/pack-desktop.ps1` 生成最新 `win-x64` 自包含发布 zip（未签名）。仍不得声称与 Word/WPS 版式一致或完整还原 WPS。

2026-12-21：新增文字 RGB 颜色与删除线全链路支持（模型、WPF 桥接、严格/兼容 DOCX 架构零错误往返、Markdown `~~删除线~~`）、工具栏色板/删除线/快捷标题样式（`Ctrl+Alt+0/1/2/3`）及左侧文档大纲跳转；`scripts/verify.ps1` 通过 **283 PASS**（0 警告 0 错误），打包 `v0.2.0-preview` 自包含 zip。