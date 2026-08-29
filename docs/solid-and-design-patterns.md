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
