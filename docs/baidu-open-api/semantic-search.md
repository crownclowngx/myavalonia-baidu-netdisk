# 语义搜索协议与能力门控

最后核对：2026-08-30。

现行页面和官方 Go SDK 描述 `POST https://pan.baidu.com/xpan/unisearch`：业务参数位于 query string，body
传空 JSON 对象 `{}`，scene 固定为 `mcpserver`。query 为自然语言搜索条件，dirs 是包含 uk/path 的 JSON
对象数组；category 是整数 JSON 数组。V2 固定 stream=0、search_type=1。结果按 `data[].list[]` 分组，
可包含文件名、路径、分类、content、abstract 和 thumbnail。

语义搜索可能依赖企业认证、白名单、内容预处理或额外配额。插件使用以下 capability 状态：

- `Unknown`：尚未探测；
- `Available`：当前账号和应用可调用；
- `Unavailable`：服务不存在或当前场景不适用；
- `PermissionRequired`：缺少接口权限；
- `QuotaLimited`：配额或频控限制。

只有 Available 才显示正式入口。不可用时保留关键词搜索，不在客户端用普通 contains 冒充语义搜索。
content、abstract 和 thumbnail 属于用户派生内容，不写日志，退出账号后清理会话缓存。

## G16 实现约束

- 只有用户点击“探测语义搜索”才发送专用哨兵查询，不在登录或启动时自动探测；
- capability 缓存 10 分钟，并绑定 AccountId、generation 和 RemoteRoot；任一事实变化后回到 Unknown；
- `error_no=20013` 映射 PermissionRequired，配额/频控映射 QuotaLimited，404 映射 Unavailable；
- 成功但空结果仍表示接口可调用，和权限/限额状态严格区分；
- 只有 Available 才展示自然语言输入入口；调用期间能力失效时立即降级；
- content/abstract 在 HTTP 边界最多保留 500 字符，只存在当前 Document 会话，不进入日志或持久化。
