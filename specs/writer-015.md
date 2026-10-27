# writer-015：国内 AI 服务商预设

日期：2026-10-27

AI 设置提供 DeepSeek、Kimi（月之暗面）、通义千问（中国内地）、自定义兼容接口。新配置默认 DeepSeek，用户只需选服务商并粘贴对应 API Key。高级设置可调整模型；预设地址只读，自定义地址可编辑。保存不发起网络请求。预设要求非空 Key，延续原有 DPAPI 当前用户加密与原子替换。

| 服务商 | 完整接口 | 默认模型 |
| --- | --- | --- |
| DeepSeek | https://api.deepseek.com/chat/completions | deepseek-flash |
| Kimi | https://api.moonshot.cn/v1/chat/completions | kimi-k3.1-pro |
| 通义千问 | https://dashscope.aliyuncs.com/compatible-mode/v1/chat/completions | qwen-plus |

已有配置按完整 URI 识别，保留已有模型与密钥；未知地址保持自定义。切换服务商使用独立窗口内草稿，第一次切换密钥为空，切回恢复该服务商草稿。只保存当前服务商配置；关闭设置后不保留其他草稿。取消不写文件。不自动获取模型列表或查询余额。

官方依据（本日核对）：

- https://api-docs.deepseek.com/api/create-chat-completion/
- https://platform.kimi.com/docs/get-api-key （原 moonshot 快速开始重定向）
- https://help.aliyun.com/en/rpa/user-guide/largelanguagemodel

ProviderChecks 使用实际 WPF 控件验证预填、草稿、密钥隔离、旧配置与相似域名判断；三家模拟 HTTP 检查 URL/model/Bearer，并验证 DPAPI 保存回读。桌面确认已有 DeepSeek 密钥掩码加载，切换 Kimi 后为空并取消，不改用户配置。没有 Kimi/千问真实密钥，不宣称真实服务调用通过。模型权限、地域和额度仍由服务商决定。
