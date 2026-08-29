# G8：可靠性、安全与交互封板

## 实际修改与设计思路

Coordinator 订阅账号快照：退出时活动任务进入 `WaitingForAuthentication`；同账号重新登录后仅允许显式重试
并更新代际；不同账号登录中断旧任务且禁止重试，必须重新提交。worker 会保留账号转换状态。

新增统一错误摘要与恢复动作；网络断开映射 `TransientNetwork`，磁盘/权限映射 `LocalIo`。Standalone
真实网络开关默认关闭。登录、浏览和传输界面补齐 AutomationProperties，并降低窄宽度下限；视觉继续使用
动态主题、浅边框、2–6px 圆角和紧凑间距，无渐变、重阴影或动画。

## SOLID、测试与门禁

账号状态由 Session 发布，Coordinator 管理代际，Executor 做最后账号核验；错误分类器不记录原始异常，
展示服务不认识 HTTP。仍只使用 Observer、Coordinator、Strategy、Adapter 和显式状态机。

最终 123 个离线测试覆盖账号切换、网络/本地 IO、OAuth 全状态、HTTP 状态矩阵、登录/Tool/浏览状态、
凭据/JSON 损坏、Host 排空、多 Document、上传/下载和敏感字段。Plugin 行覆盖率 83.48%，分支 65.36%；
Debug/Release 构建零警告。命令见 `docs/testing.md`。

## 偏差、发布状态与回滚

- G0–G8 无已知计划偏差；未运行真实账号测试。
- 未创建或修改 `.github/workflows`、AIFLOW、Windows CI/Smoke、ReleaseAcceptance 或 ZIP。
- 未执行 ALC、真实 Host 或发布验收；当前 `publishable=false`。
- G8 可独立回滚到 G7，上传下载数据格式不变。
