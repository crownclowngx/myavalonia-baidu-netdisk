# 语义搜索协议与能力门控

最后核对：2026-08-30。

现行页面描述 `POST https://pan.baidu.com/xpan/unisearch`，scene 固定为 `mcpserver`，query 为自然语言搜索条件，
dir 限制搜索范围。结果可包含文件名、路径、分类、content、abstract 和 thumbnail。

语义搜索可能依赖企业认证、白名单、内容预处理或额外配额。插件使用以下 capability 状态：

- `Unknown`：尚未探测；
- `Available`：当前账号和应用可调用；
- `Unavailable`：服务不存在或当前场景不适用；
- `PermissionRequired`：缺少接口权限；
- `QuotaLimited`：配额或频控限制。

只有 Available 才显示正式入口。不可用时保留关键词搜索，不在客户端用普通 contains 冒充语义搜索。
content、abstract 和 thumbnail 属于用户派生内容，不写日志，退出账号后清理会话缓存。
