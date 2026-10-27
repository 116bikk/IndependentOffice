# WRITER-010：基础可编辑数学公式

验收状态：2026-10-25 完整 149 项 PASS、Release 零警告零错误，分式真实插入/双击修改/撤销重做/保存/新进程重开通过，其余三类为程序检查覆盖。

2026-10-25。C#/WPF/Open XML SDK 基线继续适用：采用结构化模型、WPF 版式和 DOCX 原生 Office Math（OMML），不把公式作为图片持久化。本规格是独立软件行为，不是 WPS 私有实现或实测结论。

## 首版功能

“公式…”按钮插入公式；选中现有公式后该按钮打开编辑，双击公式亦可编辑。对话框包含类型、主体和参数及实时预览，允许分式、上标、下标和平方根四类。分式主体为分子、参数为分母；上下标主体为底数/表达式、参数为脚标；平方根仅填根号内表达式，参数留空。每项 1–128 字符，保留 Unicode 与空格，不允许控制字符/换行。内容作为数学文本，不做计算或自动解析 LaTeX。

公式可出现在普通段落、一级列表和表格单元格中，与中文、直接格式、图片混排。选中公式时图片操作与图片拖框不作用于它；公式不计正文字符，查找不能跨公式拼接文字。纯公式文档不显示空提示。插入/修改各为一次撤销事务，取消/验证失败不改正文，保存重开后仍可重新编辑类型和参数。

首版编辑是对话框式，不是 Word 式公式内部逐字符光标编辑；不提供公式字号/颜色、嵌套结构、矩阵、积分、求和、组合上下标、根指数或公式编号。本版 WPF 排版是简化实现，不承诺与 Word/WPS 的数学字体微排版一致。

## 模型及文件

InlineEquation 包含 Kind/Base/Argument；TextSegment.Equation 是空文本的结构节点，不能同时携带文字/图片。WPF InlineUIContainer 内使用标准 Border/Grid/StackPanel/TextBlock，JSON Tag 保留模型；限制性撤销序列化后从模型恢复缺失的显示，不放宽 XAML 安全设置。

DOCX 段落直接包含 m:oMath；分式 m:f/num/den、上标 m:sSup/e/sup、下标 m:sSub/e/sub、平方根 m:rad（degHide=1、空 deg 与 e）。各参数写为 m:r/m:t 并保留空格。导入只接受该明确子集；复合、嵌套、未建模的数学属性/样式或其他结构明确拒绝，不扁平化成文本后覆盖源文件。导入与保存沿用失败原子性和另存副本保护。

技术依据：[OfficeMath 结构说明](https://devblogs.microsoft.com/math-in-office/officemath/)、[SDK 上标](https://learn.microsoft.com/en-us/dotnet/api/documentformat.openxml.math.superscript?view=openxml-3.0.1)、[SDK 根式](https://learn.microsoft.com/en-us/dotnet/api/documentformat.openxml.math.radical?view=openxml-3.0.1)。实际 schema/XML 和跨进程检查优先于推测。

验收要求：四结构混合列表/表格往返、独立 OMML XML/schema、插入位置与编辑撤销、限制性序列化、图片隔离与查找边界、非法输入/保存/打开保护、第二代保存；桌面插入、修改、保存与重开单独记录实际完成范围。
