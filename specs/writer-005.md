# WRITER-005 一级项目符号与自动编号

2026-10-21。独立实现增量；表格/演示仍另行排期，不新增 WPS 行为声明。

## 用户行为

- 工具栏提供圆点项目符号、十进制自动编号；正文快捷键 Ctrl+Shift+L / Ctrl+Shift+N。普通段落作用于当前段落或选区；在已有列表内切换类型沿用 WPF 命令语义，可能作用于整个列表，实机已验证两项同时切换。此版不提供只切换列表中某项类型的承诺。
- 同一类型再次点击取消列表，切换类型保留文字、字符格式与段落对齐。结构修改和边距归一在一项撤销/重做内；撤销到保存快照恢复干净状态。
- Enter 续出下一列表项；空项再 Enter 退出为普通段落。Shift+Enter 仍为项内换行。Enter 在有实际键盘焦点的窗口中验收。
- 工具栏“↺”将选区涉及的整个十进制列表从 1 开始，按钮提示明确作用范围；当前起始值为 1 时禁用。不提供从光标处拆分重启、自定义起始值输入或跨独立列表的动态续号 UI。
- 当前连续列表自动递增；导入保留支持的非 1 起始值。独立列表保留各自起始值。导入同一编号引用被普通段落中断时，计算后续起始值，转换为独立可显示列表。
- 查找替换、字体/段落设置、段落计数适用于列表项；正文与选区字符统计、查找词自动填充排除自动序号。
- 此版本只做一级列表。列表内 Tab 插入文字制表符，Shift+Tab 和 Ctrl+M 不建立嵌套结构。复杂粘贴仍可能产生不支持的结构，保存时明确失败，不保证所有外部粘贴可编辑。

## 模型与文件

TextParagraph 增加 ListKind(None/Bullet/Decimal)、ListId、ListStart。连续同一组的类型和起始值必须一致，普通段落 ID=0、起始值=1；起始范围 1–1000000。WPF 使用真实 List/ListItem，每项一个 Paragraph；不将序号写入 Run。

模型组 ID 在 WPF 导出与 DOCX 导入按文档顺序归一；它是分组身份，非文件原始 numId。列表显示增加固定 18 pt 文字区域偏移；WPF Padding=24 DIP、MarkerOffset=8 DIP，外边距明确为 0。DOCX 直接左缩进写“段落缩进 + 18 pt”，导入减回。首次切换与列表内 Enter 后统一结构外边距，避免 WPF 自动间隔在重开时变化。

DOCX 写 numbering.xml、每组独立 abstractNum/num、level 0、start、bullet 或 decimal、符号 • / %1.；正文用 numPr 的 ilvl/numId 引用。读取仅支持单层、上述符号、直接段落缩进和不带编号样式继承/层级覆盖/符号字体/层级段落格式的定义。缺少编号关系、无效引用、其他层级与类型明确拒绝，保留当前文档。通用 Word/WPS 列表常带额外定义，当前可能被拒绝，不宣称任意列表兼容。

技术依据：[WPF 列表编辑命令](https://learn.microsoft.com/en-us/dotnet/api/system.windows.documents.editingcommands?view=windowsdesktop-10.0)、[Open XML NumberingInstance](https://learn.microsoft.com/en-us/dotnet/api/documentformat.openxml.wordprocessing.numberinginstance?view=openxml-3.0.1)。这些是实现依据，不代替互操作实测。

## 验收与下一项

完整 80 项通过：历史 67 + lists-write 9 + lists-verify 2 + lists-desktop 2。独立 XML、schema、多进程、第二代保存、普通/列表混排、空项、非 1 起始值、重启与撤销、查找替换、段落设置、非法模型/缺失定义与嵌套拒绝均有检查。实际键盘操作与保存重开见 `evidence/writer/lists/verification.md`。

下一项：行内图片，先限定 PNG/JPEG、按原比例缩放、插入/删除/撤销与 DOCX 图像关系往返；浮动排版后续专项处理。
