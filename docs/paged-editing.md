# 主编辑器自动分页

主编辑窗口按纸张尺寸、页边距和实际换行高度，把同一个可编辑文档显示在多张固定高度纸张上。超过正文高度的下一行进入下一页；删除后重新回流。状态栏显示光标页和总页数。

实现保留一个 WPF RichTextBox 文本容器，避免按页拆散正文、撤销历史和输入法上下文。分页展示层投影原有行布局，并把实际输入控件移到光标所在纸张。页间空白不是正文字符，不写入 DOCX。纸张改变后重新测量。

验证命令：

```powershell
. ./scripts/dotnet-env.ps1
dotnet build tests/Writer.Checks -c Release -o artifacts/paged-check
dotnet artifacts/paged-check/Writer.Checks.dll paged-editing evidence/writer/paged-editing
```

六项检查在实际显示的 MainWindow 上运行：90 次原生段落换行命令生成多页并移动光标；删除、撤销、重做重新分页；单个长中文段落跨页；150 段 DOCX 保存重开内容及页数一致；每个段落的屏幕坐标命中原段落；查找最后一段后自动滚动至末页。生成 `sheets.png` 供人工检查页间隔、正文和上下留白。

2026-10-29 实际鼠标验证：通过 `paged-host` 打开自建 60 段样本，在 55% 缩放下从第一页第 24 段拖选到第二页第 27 段，随后从第二页反向拖选至第一页第 25 段。两个方向的选中文字和高亮都覆盖正确页间范围。按 Ctrl+B、Ctrl+S 后，`paged-ui-verify` 独立读取 DOCX：60 段原文均保留，第 25、26 段及第 27 段选中前缀为粗体，相邻正文保持普通字重。

本地实际截图与选区文本保存在 `evidence/writer/paged-editing/forward-selection.*`、`reverse-selection.*`，测试文档为 `selection-host.docx`。这些运行证据不随源码上传。

2026-11-03 补充自动回归：逐页点击上下留白的映射结果必须留在该页；150 个短段落切换 A4 横向后页数增加，保存为 `landscape-editing.docx` 并重新载入后页数及纸张参数一致；切回纵向后页数恢复。以上为显示中的 MainWindow 对象检查，未替代真实鼠标与输入法验收。

边界：这是编辑器行布局的自动分页；复杂表格跨页、超高行内对象、孤行控制及拖选到视口外的连续自动滚动仍需要进一步完善。反向选区的光标端点与 Shift 续选尚须进一步核对。导出与打印使用 WPF 有限页面排版，其复杂对象的分页位置可能与编辑视图不同。输入法候选窗和对象拖动仍需更多实际交互回归，不能据此声称完成 Word/WPS 级排版兼容。
