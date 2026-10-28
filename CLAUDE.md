# 开发交接

先阅读 README.md 了解当前功能、运行方法与边界，再查阅 specs/writer-017.md（恢复）、writer-016.md（中文字体字号）、writer-015.md（服务商预设）、writer-014.md（聊天历史）。

技术栈：.NET 10 / C# / WPF / Open XML SDK。范围仅为文字编辑器，可嵌入表格、图片和基础公式。

验证：运行 scripts/verify.ps1 -OutputDirectory artifacts/checks。发布：scripts/update-desktop.ps1。源码修改后不要覆盖已运行且含未保存内容的窗口；发布脚本使用独立版本目录。

所有 evidence/ 和 artifacts/ 都是本机生成数据，不入库。不要提交 API Key、用户文档、聊天记录、恢复副本、机器清单或外部软件文件。测试所需的基础样本由检查程序生成。旧版环境探针是可选研究工具，不属于应用运行依赖。

当前本机完整验收218 PASS；干净克隆会跳过缺失的历史实机样本，因此以实际成功检查数为准。PDF文字层与独立分页打印已实现，详见specs/writer-018.md、writer-019.md及docs/print-validation.md。下一项评估编辑区分页；实体打印仍待验收。保留现有 DOCX 内容保护、导入另存副本和恢复加密机制。不得声称完整还原 WPS。