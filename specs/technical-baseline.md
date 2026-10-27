# 技术基线与适用性

检查先于工程创建。2026-10-18 实测：Windows x64；.NET SDK 6.0.428；Microsoft.WindowsDesktop.App 6.0.36；Microsoft.WindowsDesktop.App.Ref 存在；git、rg、Node 可定位。原始结果见 evidence/environment。

选择 C# + WPF + Open XML SDK。WPF RichTextBox/FlowDocument 可提供中文文字与选区格式编辑；DOCX 通过 SDK 显式读写，不能将 WPF 自带 XAML/RTF 序列化当作 DOCX。DocumentFormat.OpenXml 3.3.0 的 NuGet 还原明确返回框架兼容，实际 Release 构建通过。global.json 固定现有 SDK；package reference 固定版本，未静默升级全局 SDK。

.NET 6 曾是复用本机现有环境的研究原型基线，已结束官方支持。2026-10-20 使用官方 `dotnet-install.ps1` 把 .NET SDK 10.0.402 侧装到 `D:\Tools\dotnet10`，系统级 .NET 6 安装未改动；两个工程目标框架改为 `net10.0-windows`，`global.json` 固定 10.0.402，脚本通过 `scripts/dotnet-env.ps1` 设置 `DOTNET_ROOT` 和 `PATH`。迁移后 Release 构建零警告零错误，34 项自动检查和 7 场景 GUI 验收均重跑通过；2026-10-21 打开失败提示本地化并补充 ACL 拒绝读取检查后完整检查增至 36 项，GUI 7 场景再次通过；细节见 `evidence/environment/dotnet10-migration.md`。该迁移只在当前 Windows 11 x64 机器验证，未验证 ARM64、其他发行版或发布打包。

WPF 不直接提供 Word 分页布局引擎或完整 DOCX 语义，Open XML SDK 也不提供文档渲染。这些能力不能由本轮测试推定。

公开参考：

- [WPF RichTextBox Overview](https://learn.microsoft.com/en-us/dotnet/desktop/wpf/controls/richtextbox-overview)
- [Open XML 文档读写](https://learn.microsoft.com/en-us/office/open-xml/word/how-to-open-and-add-text-to-a-word-processing-document)
- [DocumentFormat.OpenXml 3.3.0](https://www.nuget.org/packages/DocumentFormat.OpenXml/3.3.0)

模块边界：当前只实现 Writer。电子表格与演示模块没有创建功能代码、没有研究覆盖率声明；先完成 WPS WRITER-001 对照证据再决定下一功能。
