# 分页预览与打印实机验证

本机样本为150段连续编号中文，预览分页为6页。Ctrl+P打开独立预览，翻页后显示第2页的第26–50段。预览纸张固定白底黑字，避免继承深色主题；编辑文档不替换。

发现并修复：WPF原生PrintDialog以Application.MainWindow为所有者，导致二级预览发起的打印对话框可能被预览遮挡。调用期间临时设置预览为MainWindow并在finally恢复，增加打印防重入。依据：[WPF Win32PrintDialog源码](https://github.com/dotnet/wpf/blob/main/src/Microsoft.DotNet.Wpf/src/PresentationFramework/MS/Internal/Printing/Win32PrintDialog.cs)。没有复制其内部实现。

修复后实机确认系统打印对话框跟随预览；按Escape取消后，预览仍在第2页，没有输出文件或提交任务。随后选择本机Microsoft Print to PDF，在系统对话框填写页码2–3，保存隔离测试PDF。

实际虚拟打印输出经PDFium独立解析和渲染，确为2页。目视核验第一页第26–50段、第二页第51–75段，符合原分页第2和第3页，页边留白正常，未裁掉文本。截图及PDF保留于被忽略的evidence/writer/print-preview/。

2026-11-16：预览、系统打印和 PDF 导出改为按编辑器同一套切片绘制。图片或表格高于正文时，超出的部分画到后面的页，不再停在 WPF 分页器的第一页高度。应用导出的 PDF 仍带可搜索文字层；某一页若只剩图片的下半段，该页栅格不是空白页。150 段中文样本的页数和页内文字不因这次续页而改变。上述行为写在自动检查里，需在 Windows 上运行 `scripts/verify.ps1`。

边界：没有提交实体打印任务，实体设备/驱动仍待验证。此前的 Microsoft 虚拟打印输出被驱动栅格化，pypdf不能提取文字；它不等同本应用“导出PDF”的可搜索文字层功能。若需可搜索PDF，应使用应用导出。尚未验收双面、多份、不连续页码或每张纸多页。
