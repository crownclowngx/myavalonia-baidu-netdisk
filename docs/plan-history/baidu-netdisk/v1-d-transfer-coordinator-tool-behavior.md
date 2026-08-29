# V1-D：传输 Coordinator 与 Tool 行为

## 实际修改与设计思路

Coordinator 新增终态单项移除、按完成/异常清空、批量取消和当前账号批量重试。清空一次修改、一次落盘、
一次发布；落盘失败恢复终态记录。活动任务只能取消，不能通过清空绕过状态机。Tool 行按 Task ID 缓存并
增量更新，高频进度不再 Clear/Add 整个集合。

## SOLID 与朴素模式

Coordinator 继续是任务事实与持久化的唯一所有者；Tool 只提交用户意图并观察快照。批量操作复用现有
状态机、账号代际、CancellationTokenSource 和 Store，没有新增调度框架。

## 门禁、偏差与回滚

测试覆盖终态约束、清空分类、单次持久化、失败回滚、批量取消、跨账号跳过、稳定行实例和 Dispose。
任务 schema v1 不变。回滚新增接口前先隐藏 Tool 入口，不手工删除任务 JSON。
