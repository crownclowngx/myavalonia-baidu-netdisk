# G7：单文件下载闭环

## 实际修改与设计思路

新增 `IDownloadSubmissionService`、`ILocalSaveFilePicker` 和 `ILocalDirectoryLauncher`。Document 使用 SDK
已有的保存文件交互选择最终路径，不要求 Host 增加文件夹 API；Application 只接收字符串路径和远端不可变事实。

`BaiduDownloadExecutor` 每次执行先通过 filemetas 获取一次性 dlink，再使用规定 `User-Agent: pan.baidu.com`、
`ResponseHeadersRead` 和 128 KiB 固定缓冲区流式复制。dlink 只存在于执行栈与 HTTP 请求中，不进入任务 Store、
日志或异常。显式重试会从 filemetas 重新获取链接，绝不复用上一次值。

2026-08-29 的真实账号回归发现，filemetas 并不保证返回 `server_filename`。下载元数据模型因此只保留
fs_id、size、可选 MD5 和 dlink：文件显示名与保存路径已经在目录列表及任务提交阶段冻结，HTTP Adapter
不得再把一个非下载必要的展示字段当成门禁，避免任务在打开下载流之前被错误判为失败。

同一次回归还确认 dlink 会跳转到实际 CDN。初始请求和每一次重定向都必须重新注入 access_token，并持续
使用 `User-Agent: pan.baidu.com`；只给初始 dlink 加 Token 会使最终 CDN 请求返回 HTTP 403。实现通过
最多 10 跳的显式流式重定向循环构造每一跳请求，与官方 SDK 的 Token Transport 语义保持一致；同时拒绝
HTTPS 降级、把最终响应生命周期绑定到内容流，并继续禁止把 Token 和 dlink 写入任务、日志或异常。

真实响应还出现过包含非十六进制字符的 md5 值。提交服务、filemetas Adapter 和 Executor 统一通过
`Md5Digest` 只接受 32 位十六进制摘要；格式无效时不持久化也不参与内容比较，但文件长度仍必须完全一致。
这既保留合法 MD5 的强校验，也避免把服务端不可用的展示值误当成文件损坏证据。失败页点击“重试”后 Tool
会自动切换到活动筛选，让从零开始的重新下载和进度状态立即可见。

数据先写到目标同目录、含 Task ID 的 `.part`；写入完成后 flush-to-disk，校验长度和可用 MD5，最后用
`File.Move(overwrite:false)` 原子发布。已有文件时依次选择 `name (1).ext`，检查与 Move 之间发生竞争也继续编号，
绝不覆盖。失败、取消、校验错误和发布失败均在 finally 清理临时文件。

Tool 的完成下载行增加“打开目录”；它依赖窄端口，进程启动仍留在 UI Infrastructure。删除了 G5 的下载
占位执行器，Coordinator 按原有 Strategy 自动选择真实 Download Executor。

## SOLID 与朴素模式

- Submission 负责冻结事实，Executor 负责下载算法，HTTP Adapter 负责协议，UI Adapter 负责选择/打开目录（SRP）。
- Executor 仅依赖账号会话与 `IBaiduDownloadApi`，Tool 仅依赖目录打开端口（DIP/ISP）。
- G5 Coordinator 和状态机无需为下载修改（OCP）。仅使用 Adapter、Strategy 和现有 Coordinator。

## 测试与开发门禁

新增测试覆盖流式复制、128 KiB 读取上限、同目录 `.part`、不覆盖自动编号、取消清理、长度/MD5 校验、
显式重试重新获取 dlink、filemetas 缺少 `server_filename` 的兼容映射、User-Agent/Token 注入、敏感异常扫描、loopback 302 重定向、
下载提交事实和 Tool 打开目录。测试使用临时目录、HttpTest、loopback TCP 和 Fake API，不访问外网或真实账号。

```powershell
dotnet restore BaiduDiskPlugin.slnx --locked-mode
dotnet build BaiduDiskPlugin.slnx -c Debug --no-restore -warnaserror
dotnet test BaiduDiskPlugin.slnx -c Debug --no-build --no-restore
dotnet build BaiduDiskPlugin.slnx -c Release --no-restore -warnaserror
dotnet test BaiduDiskPlugin.slnx -c Release --no-build --no-restore
```

门禁结果：Debug/Release 构建零警告，60 个离线测试全部通过。

## 偏差、发布状态与回滚

- 保存文件交互按计划使用 SDK 现有能力；未实现断点续传或覆盖模式，无需求偏差。
- 未运行真实账号下载、AIFLOW、Windows CI/Smoke、ReleaseAcceptance、ALC 或真实 Host；未生成 ZIP。
- 当前 `publishable=false`。回滚本提交会恢复禁用下载入口及 G5 下载占位状态，上传与浏览不受影响。
