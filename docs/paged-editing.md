# 主编辑器自动分页

主编辑窗口按纸张尺寸、页边距和实际换行高度，把同一个可编辑文档显示在多张固定高度纸张上。超过正文高度的下一行进入下一页；删除后重新回流。状态栏显示光标页和总页数。

实现保留一个 WPF RichTextBox 文本容器，避免按页拆散正文、撤销历史和输入法上下文。分页展示层投影原有行布局，并把实际输入控件移到光标所在纸张。页间空白不是正文字符，不写入 DOCX。纸张改变后重新测量。

验证命令：

```powershell
. ./scripts/dotnet-env.ps1
dotnet build tests/Writer.Checks -c Release -o artifacts/paged-check
dotnet artifacts/paged-check/Writer.Checks.dll paged-editing evidence/writer/paged-editing
```

四项检查在实际显示的 MainWindow 上运行：90 次原生段落换行命令生成多页并移动光标；删除、撤销、重做重新分页；单个长中文段落跨页；150 段 DOCX 保存重开内容及页数一致。生成 `sheets.png` 供人工检查页间隔、正文和上下留白。

边界：这是编辑器行布局的自动分页；复杂表格跨页、超高行内对象、孤行控制及跨页鼠标拖选仍需要进一步完善。导出与打印使用 WPF 有限页面排版，其复杂对象的分页位置可能与编辑视图不同。输入法候选窗、跨页选择和对象拖动仍需更多实际交互回归，不能据此声称完成 Word/WPS 级排版兼容。
