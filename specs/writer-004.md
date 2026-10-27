# WRITER-004 段落间距、行距与缩进

2026-10-21。独立实现规格，不代表 WPS 新增实测。本轮用户确认文字优先，表格/演示另行排期，复杂 DOCX 由开发按子集规划。

## 操作

工具栏“段落设置…”打开模态设置窗口，作用于光标所在段落或选区涉及的全部段落。选区恰好结束在下一段开头时，不修改下一段；Ctrl+A 包含末尾空段。

支持段前、段后间距，左右缩进，首行缩进和固定行距，单位均为磅。首行正数为向内缩进，负数为悬挂。自动行距用 0 表示；固定行距决定行框高度，过小可能遮挡大字号文字，窗口提供提示。

混合值显示空白；空白表示各段保留原值。应用前对所有目标段落完成验证，任何一段无效则全部不改。取消/Escape 不应用。应用多个字段、多段修改合为一项撤销/重做，恢复保存快照时恢复干净状态。所有文字、字符格式和对齐保留。

## 值与持久化

- 段前/段后：0–200 pt；左右缩进：0–300 pt。
- 首行：-300–300 pt，且左缩进 + 首行缩进不得小于 0。
- 固定行距：1–400 pt，或 0 自动。所有数值步长 0.05 pt，即 1 twip。
- WPF：Margin 表示左右缩进与前后间距，TextIndent 表示首行；固定行距使用 LineHeight 与 BlockLineHeight，自动使用 NaN 与 MaxHeight。
- DOCX：spacing before/after 和 exact line、ind left/right/firstLine/hanging 使用 twip，1 pt = 20 twips。自动写 line=240、lineRule=auto。首行与悬挂只写其中一个。
- 默认所有间距/缩进为 0，自动行距。新建和读回均采用明确的零段落外边距，避免 WPF 自动外边距影响往返。

读取支持直接磅数格式；字符单位缩进、按行段间距、自动段前段后、倍数/最小值行距目前拒绝打开，保留当前文档。样式/主题继承仍不支持。WPF 段落间距折叠和字体度量可能与其他排版器不同，未承诺与 WPS 像素级或分页一致。左右缩进总和过大可能留下很窄的文字区域，当前未按页面宽度额外约束。

实现依据：[WPF LineStackingStrategy 官方文档](https://learn.microsoft.com/en-us/dotnet/api/system.windows.linestackingstrategy?view=windowsdesktop-10.0)。该文档仅支持技术映射，不构成互操作验证。

## 验收

`ParagraphChecks` 覆盖模型/WPF、schema、独立 XML、两进程往返、精度、空段、多段边界、撤销/重做含行框策略、非法值原子拒绝、对话框输入、失败打开和真实桌面样本。完整检查 67 项通过（历史 54 + paragraph-write 9 + paragraph-verify 2 + paragraph-desktop 2）。GUI 记录见 `evidence/writer/paragraph/verification.md`。

下一项：一级项目符号与十进制编号，先明确列表结构、退出列表、续号/重启、保存回读和撤销边界，再独立实现。
