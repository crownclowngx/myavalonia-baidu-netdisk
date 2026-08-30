# G11 V2 RemoteRoot 作用域与上传冲突策略实施记录

> 完成日期：2026-08-30
> 状态：已完成
> 发布属性：`publishable=false`

> 后续修订：本记录中的 `/apps`/RemoteRoot 浏览边界已由 G19 替代；上传默认自动重命名、协议映射和
> 非幂等安全策略继续有效。当前产品根目录为“全部文件” `/`。

## 1. 本步目标

让 `RemoteRoot` 成为浏览和上传共同遵守的安全边界，并把上传同名冲突从 HTTP 魔法数字提升为明确的业务策略。
默认策略必须保留远端已有文件，只有未来具有显式确认交互时才允许选择覆盖。

## 2. 实施结果

- 新增窄接口 `IRemotePathScope` 与会话实现 `AccountRemotePathScope`，每次操作读取最新设置；
- 使用路径段边界判断包含关系，`/apps/test` 不会错误包含 `/apps/testing`；
- Document 首次登录、恢复与配置变化后从 RemoteRoot 加载；
- 面包屑只显示应用根以下路径，上级、后退、目录激活和公开导航统一在请求前校验；
- 目录响应中的对象路径也执行作用域校验，异常数据不会形成越界入口；
- 上传提交与执行阶段分别校验目录和最终目标，持久化旧任务执行前也会重新校验；
- 新增 `UploadConflictPolicy`，HTTP 适配器集中映射 `AutoRename → rtype=1`、`Overwrite → rtype=3`；
- precreate/create 始终接收同一策略，当前产品路径只发送 `AutoRename`；
- 自动重命名允许服务端返回同目录的新路径，并由执行结果回写传输任务的实际 Target；
- 覆盖策略仅保留为受测试的协议能力，本步没有增加任何覆盖入口。

## 3. SOLID 与朴素设计说明

- 单一职责：路径边界、HTTP 数字映射、传输执行、队列持久化分别由独立类型负责；
- 依赖倒置：Document、提交服务和执行器依赖 `IRemotePathScope`，不读取设置文件；
- 接口隔离：没有创建综合网盘服务，路径作用域只暴露 Root、Contains 与 EnsureContains；
- 简单结果对象：`TransferExecutionResult` 只报告实际目标，不让执行器修改 Coordinator 的状态机或存储；
- 默认失败关闭：缺少/无效配置、越界路径、跨目录创建结果都会在继续操作前拒绝。

## 4. 测试与验证

- Debug `--no-restore -warnaserror` 构建：通过，0 警告、0 错误；
- G4/G5/G6/G11 相关离线测试：通过；
- 覆盖 RemoteRoot 首次加载、应用根面包屑、上级禁用、越界导航、相似前缀、上传提交越界、
  rtype 两种映射、precreate/create 一致性、自动重命名结果与任务实际 Target 回写。

按用户要求，本步没有运行 G18 全量门禁，也没有运行 AIFLOW、Windows CI、ZIP、真实 Host、ALC 或发布门禁。

## 5. 偏差与后续

- G13 的复制/移动目标选择器尚未出现，因此其 RemoteRoot 验收留到 G13；
- G12 会在相同作用域基础上加入 locateupload、会员分片计划与下载断点续传；
- 当前没有覆盖按钮。若实验后确需覆盖，必须新增明确确认并复用现有 `Overwrite` 策略，不得在 Adapter 写死。

## 6. 回滚

可按本步提交整体回滚。若只关闭交互，应保留 `IRemotePathScope` 与默认自动重命名，不得恢复到根目录越界浏览或
`rtype=3` 默认覆盖。回滚不修改用户设置、凭据、传输历史或网盘数据。
