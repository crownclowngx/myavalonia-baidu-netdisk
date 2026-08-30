# SOLID 与设计模式说明

依赖方向固定为 `Domain → Application ports/use cases → Infrastructure adapters → ViewModel/View`。
Domain 不引用 Application；Application 不引用 Flurl、HTTP DTO、DPAPI、Avalonia Window/Storage 或具体文件选择器。

- SRP：会话、凭据 Store、HTTP Adapter、状态机、Coordinator、Executor 和 UI 投影各有单一原因。
- OCP：上传/下载通过 `ITransferTaskExecutor` Strategy 扩展，Coordinator 不随协议步骤改变。
- LSP：测试 Fake 与真实 Adapter 遵循同一窄端口和取消语义。
- ISP：Lifecycle、Submission、文件选择、目录打开和 UI Dispatcher 均为最小接口。
- DIP：Application 依赖端口；组合根是唯一选择 DPAPI、Flurl、文件系统和 Avalonia Adapter 的位置。

模式保持朴素：Adapter 隔离外部技术，Coordinator 管理队列，Strategy 区分方向，Observer 发布快照，
显式状态机集中校验转换。没有 AIFLOW、MediatR、通用仓储、服务定位器或无业务价值抽象。

## V1 交互改造补充

- SRP：Document 只拥有单标签导航与通知；Tool 只拥有筛选、确认和操作反馈；Coordinator 是清理、
  批量取消/重试和任务持久化的唯一所有者；View code-behind 只转发双击与键盘手势。
- OCP：`TransferHistoryScope` 扩展清理类别，Tool 不读取 Coordinator 的字典或 Store。
- ISP：新增 `IClipboardService` 只表达复制文本，不把 Host Window 或 Clipboard 暴露给业务界面。
- DIP：Document/Tool 依赖剪贴板、目录打开、登录和 Coordinator 端口，平台实现只在组合根选择。
- Observer：Coordinator 快照继续驱动 Tool，但任务行按稳定 Task ID 增量更新，高频进度不再整表重建。

V1 没有引入新的框架型模式。内嵌二段确认是 Tool 的局部状态，不使用消息总线；Standalone 演示
Coordinator 只是开发期端口 Test Double，不复制正式 worker、状态机或持久化算法。

## V2 开放能力补充

- SRP：路径作用域、文件命令、详情查询、关键词/索引、语义 capability 分属独立应用服务；Document 只编排可见状态；
- OCP：新增开放接口通过窄 Port/Adapter 加入，传输 Coordinator 和已有领域模型不因搜索能力改写；
- LSP：Standalone 与测试 Fake 遵守同一端口、取消、网盘根目录和账号代次语义；
- ISP：关键词搜索、详情、文件管理和语义搜索没有合并成“万能百度 API”；未获权专项能力不创建空接口；
- DIP：Application 只依赖账号会话、路径作用域、时钟与 API 端口；Flurl、JSON 和 Avalonia 仍停留在外层。

V2 继续只使用 Adapter、Observer、Strategy 和显式状态等朴素模式。会话索引是带身份约束的内存字典，
capability 是 10 分钟短期缓存；没有 AIFLOW、MediatR、通用仓储、事件总线或为未来付费能力预留的抽象。

## G19 全部文件根目录补充

- SRP：`NetdiskRootPathScope` 只表达产品根目录 `/`，登录设置不再决定文件浏览范围；
- DIP：Document、上传、文件管理、搜索和元数据仍依赖 `IRemotePathScope`，没有把 `/` 散落到各用例；
- 兼容策略：`RemoteRoot` 仅保留为 settings.json V1 字段，会话边界统一归一化，不新增迁移框架；
- 根目录保护继续位于文件命令服务，禁止修改或删除 `/`，普通一级目录不再被误认为应用根目录。

该修订只使用一个固定作用域实现和现有端口，没有增加读写双根、策略工厂或权限规则引擎。
