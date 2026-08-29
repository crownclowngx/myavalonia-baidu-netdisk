# V1-A：交互契约与测试基线

## 实际修改与设计思路

在 127 个离线测试基线上冻结 Document 排序/导航/通知以及 Tool 清理、批量操作、账号恢复和稳定行身份。
新增 `IClipboardService` 窄端口、`TransferHistoryScope` 与 `TransferBatchResult`，不改变任务 schema v1、
贡献 ID 或生命周期。

## SOLID 与朴素模式

剪贴板以 Adapter 隔离 UI SDK；批量结果只返回安全计数，不暴露 Coordinator 集合。继续使用显式状态机、
Coordinator 和 Observer，没有引入消息总线、MediatR 或通用仓储。

## 门禁、偏差与回滚

最终 141 个离线测试通过，行覆盖率 84.90%，分支覆盖率 65.25%。未运行 AIFLOW、Windows CI、发布门禁
或真实网络。无任务数据迁移；回滚新增契约时需同时回滚 Tool 调用方和测试 Fake。
