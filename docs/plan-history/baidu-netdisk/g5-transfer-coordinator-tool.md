# G5：传输 Coordinator 与 Tool

## 实际修改

- 固定 `TransferTaskRecord` schema v1：稳定 UUID、方向、账号及代际、源/目标事实、远端文件 ID、
  总字节数、预期 MD5、状态、进度、速度、尝试次数、时间和脱敏错误。
- 将纯值 `BaiduErrorCategory` 下沉到 Domain，修正任务模型反向引用 Application 的分层问题；
  `BaiduApiException` 仍位于 Application，HTTP errno/status 映射仍位于 Infrastructure。
- 新增显式 `TransferTaskStateMachine`，合法状态限定为 `Queued`、`Running`、
  `WaitingForAuthentication`、`Cancelling`、`Completed`、`Failed`、`Interrupted`。
- 新增插件 singleton `BaiduTransferCoordinator`。Channel 仅传递任务 ID 用于唤醒；上传和下载各自只有
  一个 reader/worker，同方向串行、不同方向可以并行。
- Coordinator 成为任务恢复的单一所有者；Lifecycle 只按窄生命周期端口启停它，不再重复读取 Task Store。
- 启动时把遗留的 `Running`/`Cancelling` 恢复为 `Interrupted`；显式重试复用 Task ID、递增 Attempt；
  终态历史最多保留 200 条。
- 进度先写入内存快照，UI 发布最多 10Hz，周期持久化最多 1Hz；每次状态转换仍同步等待持久化完成。
- 新增右侧、关闭行为为 Hide 的 singleton 传输中心 Tool，包含活动/完成/失败筛选、紧凑任务行、进度、
  速度、取消与重试。Tool Dispose 仅解除事件订阅，不管理后台 worker。
- G6/G7 前分别登记明确失败的上传/下载占位执行器；浏览器传输按钮仍保持禁用，避免产生不可执行任务。

## SOLID 与朴素模式取舍

- **SRP**：状态机只校验转换，Store 只持久化，Executor 只执行一个方向，Coordinator 只协调队列和状态，
  Tool 只投影不可变快照。
- **OCP/DIP**：Coordinator 依赖 `ITransferTaskExecutor`、`ITransferTaskStore`、`IClock`，G6/G7 可替换执行器，
  不需要修改队列算法。
- **ISP**：Lifecycle 只依赖窄接口 `ITransferRuntimeLifecycle`；提交调用方只依赖
  `ITransferSubmissionService`，不会获得取消任意任务或停止运行时的权限。
- 使用朴素的 **Coordinator** 汇集共享传输状态、显式**状态机**守住转换、**Strategy** 按方向选择执行器、
  **Observer** 把快照推给 Tool。没有引入通用仓储、消息总线、MediatR 或服务定位器。

## 测试与开发门禁

新增测试覆盖非法转换、等待认证取消、崩溃恢复、双方向并行、同方向串行、取消与同 ID 重试、进度节流、
Tool 退订不停止 Coordinator，以及 Headless 真实 View 构造。全部测试继续使用内存 Store、Fake Executor、
固定时钟和 Headless Avalonia，不访问网络、浏览器、真实账号或个人目录。

执行命令：

```powershell
dotnet restore BaiduDiskPlugin.slnx --locked-mode
dotnet build BaiduDiskPlugin.slnx -c Debug --no-restore -warnaserror
dotnet test BaiduDiskPlugin.slnx -c Debug --no-build --no-restore
dotnet build BaiduDiskPlugin.slnx -c Release --no-restore -warnaserror
dotnet test BaiduDiskPlugin.slnx -c Release --no-build --no-restore
```

门禁结果：Debug/Release 构建零警告，36 个离线测试全部通过。

## 偏差、发布状态与回滚

- 无需求偏差。真实上传和下载 Executor 按计划分别留到 G6/G7，当前占位执行器失败关闭。
- 未运行 AIFLOW、Windows CI/Smoke、ReleaseAcceptance、ALC、真实 Host 或真实账号测试；未生成 ZIP。
- 当前 `publishable=false`。
- 回滚本提交可移除 Tool、Coordinator 和新增任务进度字段，恢复 G4 的浏览与登录能力；任务 JSON 仍由
  G3 的坏文件隔离策略保护，不应手工删除用户数据。
