# G2：OAuth、安全凭据与登录闭环

## 实际修改与设计思路

普通设置与敏感凭据分离保存。SecretKey、Access Token 和 Refresh Token 被序列化后整体使用 Windows
CurrentUser DPAPI 保护，明文缓冲区在使用后清零；不可用时只能由用户明确选择 session-only。

`BaiduAccountSession` 是 Token 和账号快照的唯一所有者。一个 SemaphoreSlim 合并并发刷新，只有明确标记
可重放的操作在认证失败后获得一次重放机会。设备码轮询使用可替换时钟和延迟，因此测试不真实等待。

LoginWindow 只负责配置和授权交互，通过浏览器与对话框适配器隔离 Avalonia/Process 副作用。

## 门禁与回滚

覆盖 session-only、DPAPI 往返、明文扫描、坏凭据隔离、pending→success、并发 single-flight、非幂等不重放
和 ViewModel 输入验证。门禁结果为 locked restore、双配置零警告构建和 17 个离线测试全部通过，
当前 `publishable=false`。回滚会删除登录入口和凭据文件格式，
不会影响远端数据；若已有本地 credentials.bin，应先执行本地退出。
