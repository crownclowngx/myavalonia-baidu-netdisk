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
