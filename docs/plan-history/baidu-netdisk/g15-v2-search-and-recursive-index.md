# G15：关键词搜索、递归列表与受控会话索引

> 后续修订：关键词搜索和递归索引根目录已由 G19 固定为“全部文件” `/`。

## 1. 实际修改与设计思路

G15 在现有 RemoteRoot 安全边界上增加两条彼此独立的查询路径：服务端关键词搜索用于直接查找，listall
用于按页构建当前会话的跨目录事实源。二者共用窄端口 `IBaiduFileSearchApi`，但由
`IRemoteSearchService` 统一承担账号、路径、频控和索引生命周期，HTTP DTO 不进入 Application 或 UI。

设计遵循朴素的 SOLID 分工：

- `BaiduFileSearchApi` 只映射 search/listall 请求和响应；路径与关键字交给 Flurl 在 query 边界编码一次；
- `RemoteSearchService` 只协调用例，不知道 Avalonia 控件；
- `BaiduDriveDocument` 只管理当前标签页的搜索交互、取消和可见结果；
- 会话索引采用内存字典，不引入数据库、Repository 总线或通用缓存框架；
- 本地文件名匹配始终标记为“会话索引”，绝不称为语义搜索。

## 2. 已完成能力

- keyword search 支持当前目录或应用根目录、递归开关、分类条件和服务端分页；
- 中文、空格及 `&` 等特殊字符保持业务原值，由 HTTP 边界安全编码；
- 搜索结果复用详情、下载、复制路径和文件管理，并可打开所在目录；
- listall 支持服务端 cursor、ctime、mtime，每次显式读取一页；
- 默认滚动窗口频率为每分钟最多 8 次，达到预算后直接给出可恢复提示，不忙等、不循环重试；
- 索引绑定 AccountId、Account.Generation 与 RemoteRoot，只存在于当前进程内；
- 账号变化和目录变化使索引整体失效；
- Document 使用 250ms 合并延迟、CancellationToken 和 generation，旧搜索结果不能覆盖新关键字；
- UI 提供直接搜索、返回目录、打开所在目录、索引下一页和查询会话索引入口。

## 3. 协议核对

核对日期：2026-08-30。

- 第一事实源仍为 `docs/baidu-open-api/source-baseline.md` 固定的百度开放平台关键词搜索与递归列表页面；
- 官方 MCP 当前生成客户端交叉确认 listall 为
  `GET /rest/2.0/xpan/multimedia?method=listall`，并包含 path、recursion、start、limit、order、desc；
- 本实现继续按已冻结的开放平台页面契约支持 cursor、ctime 与 mtime，不从页长推导下一游标。

## 4. 测试与门禁

本 G 完成时执行：

- `dotnet build BaiduDiskPlugin.slnx --no-restore -warnaserror`：通过，0 警告、0 错误；
- `dotnet test tests/BaiduDiskPlugin.Tests/BaiduDiskPlugin.Tests.csproj --no-restore --filter "G4DriveBrowserTests|G11RootScopeAndConflictTests|G15SearchAndIndexTests"`：35 项通过。

覆盖关键词和中文路径编码、空查询前置拒绝、分页参数、cursor、ctime/mtime、RemoteRoot 越界响应、八次频控、
账号代次切换失效，以及连续搜索的迟到结果保护。按约定，本 G 不执行全量门禁、Windows CI、发布、打包或
宿主 ALC；统一本地全量门禁留到 G18 一次执行。

## 5. 偏差与遗留

- 会话索引当前按用户显式点击逐页增长，不后台自动扫盘，避免实验期无意消耗 listall 配额；
- ctime/mtime 已进入端口和应用用例，当前 UI 尚未提供日期选择器；可在交互稳定后补充，不影响协议能力；
- 搜索分类选择沿用领域枚举的朴素下拉显示，G18 可继续调整中文展示；
- 本地索引只按文件名匹配，不读取文件内容，也不替代 G16 的服务端语义搜索。

## 6. 回滚

可先隐藏“索引下一页”和“查会话索引”，保留服务端关键词搜索；再隐藏搜索栏并移除
`IRemoteSearchService` 注册。索引没有持久化文件，不需要数据迁移或清理；目录浏览、详情、文件管理和传输
不依赖 G15，可以继续工作。
