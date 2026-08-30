# G16：语义搜索能力探测与条件接入

> 后续修订：语义搜索 dirs 根目录已由 G19 固定为“全部文件” `/`。

## 1. 实际修改与设计思路

G16 将语义搜索实现为和关键词搜索完全分离的条件能力。`IBaiduSemanticSearchApi` 只负责当前官方协议，
`ISemanticSearchService` 负责探测、能力状态、短期缓存和 RemoteRoot，Document 只在 Available 时开放输入。
未获权时不创建本地替代算法，也不把 G15 的文件名 contains 匹配称作语义搜索。

实现保持朴素：一个窄 Adapter、一个应用服务、一个 capability 枚举和一组 Document 命令，没有通用插件框架、
规则引擎或多层缓存。能力缓存仅保存枚举和身份，不保存搜索内容。

## 2. 已完成能力

- 固定 `POST /xpan/unisearch`、query 参数、空 JSON body、scene=mcpserver、stream=0、search_type=1；
- dirs 使用当前账号数字 UK 和 RemoteRoot，category 使用整数 JSON 数组；
- 展平官方 `data[].list[]` 响应，映射文件、分类、content、abstract 和 thumbnail；
- 派生 content/abstract 在基础设施边界裁剪为最多 500 字符，不写日志或磁盘；
- capability 包含 Unknown、Available、Unavailable、PermissionRequired、QuotaLimited；
- 用户主动探测，成功空结果也标记 Available；20013、配额/频控、404 安全降级；
- capability 以账号 ID、generation、RemoteRoot 绑定并缓存 10 分钟，换号立即回到 Unknown；
- Available 时才显示正式语义输入和执行入口；搜索结果复用详情、下载、文件管理和打开所在目录；
- 实际搜索时若权限或配额变化，缓存立即降级并关闭正式入口；
- 语义能力失败不改变 G15 关键词搜索和会话索引。

## 3. 协议核对

核对日期：2026-08-30。除 G10 固定的开放平台页面外，本 G 交叉核对百度官方 Go SDK 当前
`baidudriver/api/file_unisearch.go`：源码明确给出 dirs 的 uk/path 结构、category JSON 数组、空对象 body、
`data[].list[]` 响应，以及 content/OCR、fsid、path、时间和大小字段。

## 4. 测试与门禁

本 G 完成时执行：

- `dotnet build BaiduDiskPlugin.slnx --no-restore -warnaserror`：通过，0 警告、0 错误；
- `dotnet test tests/BaiduDiskPlugin.Tests/BaiduDiskPlugin.Tests.csproj --no-restore --filter "G1DomainAndHttpTests|G4DriveBrowserTests|G16SemanticSearchTests"`：38 项通过。

覆盖请求 method/body/query、中文自然语言、分组映射、派生文本限长、error_no=20013、限额、不可用、空结果、
短期缓存、账号切换、RemoteRoot 越界、条件 UI，以及语义拒绝后普通关键词搜索仍可使用。按约定不执行
Windows CI、发布、打包、宿主 ALC 或全量测试；统一本地全量门禁留到 G18。

## 5. 偏差与遗留

- 当前官方 SDK 响应模型公开 content 和 OCR，但未给出可稳定识别“内容预处理未完成”的独立 error_no；
  本实现不猜测错误码。成功空结果和权限/配额/不可用已明确区分，未知业务错误保持 Unknown 并允许手动重试；
- OCR 字段本轮不展示，避免在交互实验期扩大敏感派生内容；
- capability 只在进程内缓存，不持久化应用权限判断，避免过期权限在下次启动被误用。

## 6. 回滚

隐藏探测按钮即可关闭全部语义交互；随后可移除 `ISemanticSearchService` 与
`IBaiduSemanticSearchApi` 注册。关键词搜索、递归索引、目录浏览和文件管理没有依赖语义端口，不需要数据迁移。
