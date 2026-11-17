# 运行包

这是未签名的开发预览，不是商店发布版本。仓库没有公开下载地址。

## 开发者：在 Windows 上打包

需要 Windows x64、PowerShell 和 .NET SDK 10.0.402（见 `global.json`）。

```powershell
./scripts/pack-desktop.ps1
```

脚本先调用 `scripts/update-desktop.ps1`，在 `artifacts/desktop/` 下新建一个版本目录并发布 win-x64 自包含程序，不覆盖正在运行的 `IndependentOffice.Writer.exe`。然后把该目录打成：

```text
artifacts/packages/<时间>-<id>/IndependentOffice-Writer-win-x64.zip
```

`artifacts/packages/current.txt` 指向最新 zip。这些目录都在 git 忽略的 `artifacts/` 里，不要提交。

若本机已经安装 Inno Setup 6，并且 `ISCC.exe` 在 `PATH` 或 `INDEPENDENTOFFICE_ISCC` 中，同一目录还会多一个 `IndependentOffice-Writer-win-x64-setup.exe`。没有这个编译器时，zip 仍然会生成。安装包同样未签名，源文件是 `scripts/desktop-setup.iss`。不要把编译器、证书或生成的安装包放进仓库。

开发机上继续用 `./scripts/launch.ps1` 打开 `artifacts/desktop/current.txt` 指向的程序，不必先解压 zip。

检查打包规则，而不真正发布：

```powershell
./scripts/check-pack.ps1
```

完整检查仍是 `./scripts/verify.ps1 -OutputDirectory artifacts/checks`。它会先跑上面的打包检查。没有 .NET SDK 时，打包检查会跳过真实发布，并用自己生成的目录检查 zip。

## 使用者：解压后直接打开

不需要 Git，不需要 .NET SDK，也不需要仓库里的 PowerShell 脚本。

1. 向开发者要 `IndependentOffice-Writer-win-x64.zip`。
2. 解压整个压缩包，让其中的文件留在同一个文件夹。
3. 双击 `IndependentOffice.Writer.exe`。也可以双击 `独立文字.cmd`。
4. Windows 若提示未知发布者，这是未签名预览的正常现象。

压缩包里的 `使用说明.txt` 是同样的步骤。文档、API Key、聊天记录和恢复副本不会打进包里。程序写在本机的数据位于 `%LOCALAPPDATA%\IndependentOffice`，并按当前 Windows 用户加密，不能直接拷到另一台电脑或另一个用户下继续用。

独立文字目前是文字编辑器的开发预览，可以在文档里使用已经实现的表格、图片和基础公式。它不是 Word 或 WPS，不保证版式一致。

## 这一步还没有做完

指定的 Windows 机器还没有用这个 zip 完成启动验收。实体打印机、真实鼠标、输入法候选窗、复杂 DOCX、签名安装包，以及在那台机器上重跑 `verify.ps1`，都还没完成。编辑区分页也还没有验收结束。
