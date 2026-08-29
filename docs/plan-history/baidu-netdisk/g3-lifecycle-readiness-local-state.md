# G3：Lifecycle、Readiness 与本地状态

## 实际修改与设计思路

Lifecycle 成为插件级资源的唯一启停所有者：先创建数据目录、恢复本地账号、启动传输运行时，
随后立即 Ready；账号网络验证在后台进行。关闭会取消后台验证，在十秒内部门限和 Host token 的共同约束下
等待运行时停止。

G5 引入真实 Coordinator 后，任务快照由 Coordinator 在启动阶段自行恢复；Lifecycle 不再预读同一 Store，
从而保持单一所有者并避免一次初始化发生两次磁盘读取。

Readiness 由 Lifecycle 单写、Document/Tool 只读，符合 SRP/ISP。任务 Store 采用版本化原子 JSON，
写入使用同目录临时文件、flush-to-disk 与覆盖移动；坏文件隔离而不是静默覆盖。

Standalone 通过真实 `BaiduDiskPluginModule.Configure` 构造私有 Provider，但不模拟 manifest、Dock、ALC 或 Host。

## 门禁与回滚

覆盖原子往返、坏文件隔离、后台验证不阻塞、关闭取消、状态顺序和数据路径。门禁结果为 locked restore、
双配置零警告构建和 22 个离线测试全部通过。回滚删除 Lifecycle/Store 注册即可，不改变 Host 协议；当前
`publishable=false`。
