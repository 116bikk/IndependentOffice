<p align="center">
  <img src="docs/media/poster.png" alt="独立文字品牌海报：深蓝背景、薄荷绿笔与层叠纸张，标语为让想法，自然成文" width="100%">
</p>

<h1 align="center">独立文字 · IndependentOffice</h1>

<p align="center">
  <strong>让想法，自然成文。</strong><br>
  一款专注文字创作的 Windows 桌面编辑器。<br>
  把文字、图片、表格、公式与 AI 辅助，放进同一份文档。
</p>

<p align="center">
  <img src="https://img.shields.io/badge/Windows-x64-4B8BEF?style=flat-square" alt="Windows x64">
  <img src="https://img.shields.io/badge/.NET-10-8064C4?style=flat-square" alt=".NET 10">
  <img src="https://img.shields.io/badge/UI-WPF-55779E?style=flat-square" alt="WPF 桌面界面">
  <img src="https://img.shields.io/badge/Status-Preview-65BDA9?style=flat-square" alt="开发预览版">
  <a href="docs/verification.md"><img src="https://img.shields.io/badge/Clean%20source-187%20PASS-3B9E7A?style=flat-square" alt="干净源码基线187项通过，非实时CI状态"></a>
</p>

<p align="center">
  <a href="#preview">界面预览</a> ·
  <a href="#features">功能亮点</a> ·
  <a href="#start">快速开始</a> ·
  <a href="#ai">AI 助手</a> ·
  <a href="#roadmap">开发路线</a>
</p>

<p align="center"><sub>顶部为品牌视觉海报。下面的功能画面均为实际软件截图。</sub></p>

---

<a id="preview"></a>

## 为表达留出空间

把常用操作收进悬浮工具栏，把版面留给内容。写一段文字、整理一份提案，或把表格和公式放进说明文档，都在同一个编辑窗口完成。

<p align="center">
  <img src="docs/media/editor.png" alt="实际编辑器界面：深色工具栏与助手、白色文档纸张，含中文、表格和分式" width="100%">
</p>
<p align="center"><sub>实机测试样本：中文排版、表格与基础公式；此画面展示的是恢复后的文档副本。</sub></p>

<a id="features"></a>

## 从写下第一句话，到整理成一份文档

<table>
  <tr>
    <td width="50%" valign="top">
      <h3>01 · 中文写作</h3>
      <p>宋体、黑体、微软雅黑等常用字体优先显示；四号、小四、五号等中文字号可直接选择。粗体、对齐、段落间距、查找替换和撤销重做随手可用。</p>
    </td>
    <td width="50%" valign="top">
      <h3>02 · 丰富内容</h3>
      <p>插入 PNG/JPEG 图片、矩形表格、基础公式，以及 http(s)、邮箱、文件和文档内超链接。拖动图片或表格边界调整尺寸，让文字和结构一起表达想法。</p>
    </td>
  </tr>
  <tr>
    <td valign="top">
      <h3>03 · AI 辅助</h3>
      <p>使用自己的 API Key，连接 DeepSeek、Kimi 或通义千问。先对话、再预览，由你决定是否插入正文；历史会话可在本机继续。</p>
    </td>
    <td valign="top">
      <h3>04 · 工作区与恢复</h3>
      <p>将多份文档按任务分组，通过卡片或快捷键切换。保留工作区并退出，下次启动继续；本机加密恢复副本减少中断带来的损失。</p>
    </td>
  </tr>
</table>

### 多份文档，也能保持有序

工作区保存每份文档的独立编辑状态。需要下次继续时，使用右上角的 **“保留工作区并退出”**，启动后选择恢复。恢复内容以副本打开，原文件不会被自动覆盖。同一工作区里的 **“恢复备份管理”** 可以查看尚未恢复的副本和已经恢复过的备份，删除所选或清理已恢复备份；使用中的副本不能删除。已恢复备份默认不会出现在下次启动的列表里，除非选择留到下次启动再恢复。该操作不会关闭或覆盖当前文档。

<p align="center">
  <img src="docs/media/workspace.png" alt="实际工作区界面：文档分组、文档卡片与保留工作区并退出按钮" width="100%">
</p>

<details>
<summary><strong>查看纸张样式与格式支持</strong></summary>

<br>

<img src="docs/media/paper.png" alt="实际纸张菜单：A4、A3、A5、B5 ISO、Letter、Legal及纵横方向" width="100%">

| 类型 | 当前支持 |
| --- | --- |
| 文字 | 中文输入、系统字体、自定义字体名称、16种中文字号与数字磅值、粗体/斜体/下划线 |
| 段落 | 对齐、段落间距、缩进、固定行距、一级项目符号与编号 |
| 图片 | PNG/JPEG 行内图片、等比调整尺寸、拖动边框、删除与撤销 |
| 表格 | 矩形表格、增删行列、列宽调整、单元格文字与基础边框 |
| 公式 | 分式、上标、下标、平方根；可再次编辑的基础结构 |
| 超链接 | 显示文字加 http(s)、mailto、文件路径或 #文档内位置；可插入、编辑、删除，并随 DOCX 保存重开。Word 的 Hyperlink 样式和 WPS 里同名字符样式可以读入。带未知开关的 HYPERLINK 域、链接内的修订会原样保留。链接里的图片、普通域、脚注和批注仍不载入正文 |
| 页眉页脚 | 默认页眉和页脚中的文字、已支持的字符与段落格式，以及 PAGE、NUMPAGES。显示在纸张边距里，可编辑、撤销，并随 DOCX 保存重开。首页不同、奇偶页、表格、图片和其他域会原样保留。打印预览和 PDF 这一轮不绘制页眉页脚 |
| 纸张 | A4、A3、A5、B5 ISO、Letter、Legal，纵向与横向 |
| 文件 | DOCX 读取/保存/重开；独立 DOCX 导出；PDF 图像外观与可搜索文字层导出 |

字体取决于本机安装情况，缺失字体由系统替代。主编辑器按纸张正文高度自动分页，支持输入跨页、删除回流，以及能放进一页的表格行、图片和公式整行换页。高于一页的对象会在编辑器、打印预览、系统打印和 PDF 的后续页继续显示。拖选超出滚动区域时会跟着滚动。真实鼠标、输入法候选窗和实体打印机仍待 Windows 验收。参见 [分页说明](docs/paged-editing.md)。

</details>

<a id="ai"></a>

## AI 在旁边，决定权在你

起草、润色，或先聊聊灵感。回复先留在侧栏，点击 **“插入正文”** 才会写入文档；插入后可以撤销。

<p align="center">
  <img src="docs/media/assistant.png" alt="实际AI助手界面：历史会话恢复、可调整宽度的侧栏、回复预览和插入正文" width="100%">
</p>
<p align="center"><sub>实际聊天验收截图。对话内容为测试故事，非用户私有文档；不同迭代的界面细节可能略有变化。</sub></p>

**设置 → 选择服务商 → 粘贴 API Key → 保存。** 接口地址和默认模型自动填写，也支持高级设置中的自定义兼容接口。

| 服务商 | 配置方式 |
| --- | --- |
| DeepSeek | 内置官方接口与默认模型 |
| Kimi · 月之暗面 | 内置官方接口与默认模型 |
| 通义千问 | 内置中国内地接口，需要对应地域的 Key |
| 自定义 | 填写完整 Chat Completions URL 与模型名称 |

- 不配置 AI 也可进行本地文档编辑。
- 默认不自动发送文档；勾选“附带选区”后，发送所选文字。已发送的上下文会用于当前会话续聊。
- 勾选“联网”后，发送前会按提问里的主题检索公开网页，并在回复下列出来源。写作要求和字数不会被当成搜索词，与主题无关的页面也不会当作来源。无需另配搜索密钥。默认关闭。API Key 只发给已配置的对话接口。检索失败、超时或结果无关时仍把原问题发给模型，并在侧栏说明，不编造来源。来源列表和这条说明都不会随“插入正文”自动写入文档。
- Key、聊天历史与恢复副本使用 Windows 当前用户 DPAPI 在本机加密。AI 调用会连接所选服务商，费用由服务商计费。
- Kimi、千问已验证预设和模拟请求，尚未进行真实账号调用；不将接口配置通过等同服务商实测通过。

<a id="start"></a>

## 在你的电脑上运行

当前是**开发预览版**。没有公开下载地址，也没有商店签名的安装包。

开发者可以在 Windows x64 上打出一个**自带运行时的压缩包**。拿到 zip 的人解压后就能打开，不需要 Git、.NET SDK，也不需要本仓库的脚本。步骤见 [运行包说明](docs/runnable-package.md)。

### 使用者

1. 向开发者要 `IndependentOffice-Writer-win-x64.zip`。仓库里没有下载链接。
2. 用资源管理器解压整个压缩包，让里面的文件留在同一个文件夹。
3. 双击 `IndependentOffice.Writer.exe`。也可以双击 `独立文字.cmd`，它会启动同一个程序。
4. 若 Windows 提示未知发布者，这是未签名预览的正常现象。

不需要安装 Git 或 .NET。文档、API Key、聊天记录和恢复副本不在压缩包里；程序若写出这些数据，位于本机 `%LOCALAPPDATA%\IndependentOffice`。

### 开发者

从源码运行或打包需要 **Windows x64、PowerShell 和 .NET SDK 10.0.402**。版本由 [global.json](global.json) 固定。私有仓库还需要有权限的 Git。

```powershell
# 获取源码；私有仓库需要账号访问权限
git clone https://github.com/116bikk/IndependentOffice.git
cd IndependentOffice

# 启动编辑器（开发运行）
./scripts/run.ps1

# 打出可交给别人的 zip。输出在被忽略的 artifacts/packages/
./scripts/pack-desktop.ps1
```

打包会先运行 `scripts/update-desktop.ps1`：在 `artifacts/desktop/` 下新建版本目录并发布 win-x64 自包含程序，不覆盖正在运行的 EXE，再把该目录压成 zip。`artifacts/packages/current.txt` 记录最新 zip。若本机已安装 Inno Setup 6（`ISCC.exe`），还会在同一目录生成未签名的安装包；没有该编译器时仍然生成 zip。不要把 `artifacts/` 提交进仓库。

```powershell
# 打开最新的开发发布，而不是去解压 zip
./scripts/launch.ps1

# 运行包检查不发布，也不替换正在运行的程序
./scripts/check-pack.ps1

# 自动检查：样本与报告写入被忽略的 evidence/ 与 artifacts/
./scripts/verify.ps1 -OutputDirectory artifacts/checks
```

SDK 脚本优先使用 `INDEPENDENTOFFICE_DOTNET_ROOT`，其次兼容原开发机的 `D:/Tools/dotnet10`，最后查找 `PATH` 中的 `dotnet`；其他机器无需创建这个 D 盘目录。运行编辑器和自动检查不依赖 WPS 或 REA。

### 常用快捷键

| 操作 | 快捷键 | 操作 | 快捷键 |
| --- | --- | --- | --- |
| 新建文档 | `Ctrl+N` | 打开文档 | `Ctrl+O` |
| 保存 | `Ctrl+S` | 查找 / 替换 | `Ctrl+F` / `Ctrl+H` |
| 撤销 / 重做 | `Ctrl+Z` / `Ctrl+Y` | 专注模式 | `F11` |
| 切换文档 | `Ctrl+Tab` | 工作区 | `Ctrl+Shift+O` |
| 发送 AI 提问 | `Ctrl+Enter` | 输入换行 | `Enter` |
| 分页预览与打印 | `Ctrl+P` | 纸张设置 | 顶部纸张样式菜单 |

## 把可验证的进展写清楚

| 验证范围 | 当前结果 | 说明 |
| --- | --- | --- |
| 干净源码检查 | **187 PASS** | 不依赖本机历史证据，样本由测试生成 |
| 本机完整验收 | **225 PASS** | 包含已有实机与互操作样本，因此数量不同 |
| 最近干净构建 | **0 警告 / 0 错误** | .NET 10、Windows x64 |
| 故障恢复 | 已验证 | 含强制终止隔离子进程、加密副本回读和丰富内容保存重开 |
| 运行包布局 | 已写入检查 | `scripts/check-pack.ps1` 用自行生成的发布目录检查 zip。未计入上方 187 项；本环境未重跑 `verify.ps1` |

干净源码结果为 **2026-10-27 基线**，本机结果更新于 **2026-10-28**，不是实时 CI 徽章，也不是功能完成百分比。测试方法见 [验证记录](docs/verification.md)，恢复机制见 [恢复设计](docs/recovery-design.md)，打印实测见 [打印验证](docs/print-validation.md)。

<a id="roadmap"></a>

## 接下来，继续把日常使用打磨好

- [x] 中文排版、DOCX 生命周期与查找替换
- [x] 文档内图片、矩形表格与基础公式
- [x] 多文档分组、AI 助手与本机聊天历史
- [x] 工作区保留与意外中断恢复
- [x] PDF 中文可搜索文字层首版（图像外观保留）
- [x] 独立分页预览、系统打印、页码范围与缩小适应
- [x] 主编辑器基础自动分页、删除回流及保存重开检查
- [ ] 复杂对象跨页、视口外拖选与编辑/打印分页一致性（编辑器、打印预览、系统打印和 PDF 已能把超高对象续到后面的页；实机鼠标、输入法候选窗和实体打印未验收）
- [x] 恢复备份管理与清理入口
- [x] Windows x64 自包含 zip：开发者运行 `scripts/pack-desktop.ps1`，使用者解压后双击 EXE（未签名预览，无公开下载地址）
- [ ] 签名安装包；指定 Windows 机器上的 `verify.ps1` 回归、实体打印、真实鼠标和输入法
- [x] 普通超链接：插入、编辑，以及 Word/WPS 常见 http(s)、文件和文档内链接的 DOCX 往返（见 specs/writer-022.md；不是完整链接兼容）
- [x] 默认页眉页脚：普通文字和 PAGE、NUMPAGES 可显示、编辑并往返（见 specs/writer-023.md；不是 Word/WPS 页眉版式一致）
- [ ] 按规格逐步扩展其余复杂 DOCX 支持

**当前边界：** DOCX 只支持已实现的结构，不保证复杂文档无损往返；导入后的首次保存创建副本。普通超链接可以插入并往返，但不表示已经达到 Word 或 WPS 的链接能力。默认页眉和页脚里的普通文字和页码域可以显示、编辑并写回，但不表示页眉位置、首页不同或奇偶页已经和 Word/WPS 一致；那些尚未支持的页眉结构会原样保留。尚不支持脚注、批注、复杂公式，或与 Word/WPS 一致的精确多页排版。脚注、尾注和批注不会写进保存副本，打开这样的文件时状态栏会说明。打印预览、系统打印和 PDF 这一轮不绘制页眉页脚。编辑分页已与打印共用正文栏宽；超高图片或表格在编辑器、打印预览、系统打印和 PDF 中按正文高度续页。PDF 保留图像外观并提供可搜索文字层；复杂公式和特殊文字的复制顺序仍有边界。工作区可以删除所选恢复副本或清理已恢复备份；启动时仍只列出尚未恢复的副本。不会在启动列表里出现的空白副本，以及已经释放的锁文件，会在启动和退出时自动清掉；正在使用的副本、含文档的副本、已恢复备份和读不出的副本仍会留下。恢复只能回到最近一次成功检查点，不能保证崩溃零丢失，也不恢复旧撤销栈和光标位置。确认后的删除不可撤销，副本只留在本机。实体打印机、真实鼠标和输入法候选窗仍未验收。开发者可在 Windows 上用 `scripts/pack-desktop.ps1` 打出未签名的自包含 zip，解压后双击 EXE 运行，无需 Git、SDK 或仓库脚本；没有公开下载地址。签名安装包，以及 2026-11-21 要交付的指定机器验收和完整测试结果，仍未完成。

项目聚焦文字编辑器，表格和公式作为文档内容存在；暂不开发独立电子表格或演示模块。

<details>
<summary><strong>源码导航与本机数据</strong></summary>

<br>

```text
src/          C# / WPF 编辑器与本项目图标
tests/        独立进程回读、编辑行为与故障检查
specs/        分阶段功能规格与边界
scripts/      开发、验证和发布脚本
docs/         验证说明与经过筛选的展示图片
```

运行时数据位于 `%LOCALAPPDATA%/IndependentOffice`。`evidence/`、`artifacts/`、密钥配置、聊天和恢复副本不入库；README 展示图经过单独筛选，存放于 `docs/media/`。DPAPI 数据不跨 Windows 用户或设备直接迁移。

</details>

---

<p align="center">
  <strong>独立文字 · 让想法，自然成文。</strong><br>
  <sub>Windows 文档编辑器 · 持续开发中的预览版本</sub>
</p>

当前仓库用于私有开发，未授予开源许可。未包含 WPS 私有代码、安装文件或素材。