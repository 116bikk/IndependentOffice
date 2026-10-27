# 初始入库验证 · 2026-10-27

## 干净源码验证

将 Git 暂存区导出到新的空目录，不复制本机 evidence/ 和 artifacts/，运行：

```powershell
./scripts/verify.ps1 -OutputDirectory artifacts/checks
```

结果：187 PASS，进程退出码0。基础测试样本均由程序生成，包括中文DOCX、图片、表格、公式、AI模拟请求、加密聊天及故障恢复。无需本机历史样本、用户密钥、WPS或REA运行环境。

本机保留历史实机与互操作样本时完整基线为216 PASS。干净源码验证有意跳过这些可选样本，因此检查数量不同，不应将187项描述为216项全部重跑。

入库前检查已排除 evidence/、artifacts/、bin/、obj/、聊天、恢复副本、锁文件和本机密钥设置。对暂存文本执行常见 API Key、GitHub token、私钥标记扫描，未发现匹配。这是有限格式检查，不能等同全面安全审计。

本机原始阶段记录保留在被忽略目录中。旧README与交接文档已在 artifacts/pre-github-docs/ 本地备份；仓库说明只保留当前功能、构建方法和已知限制。仓库保持私有，暂不添加开源许可。
