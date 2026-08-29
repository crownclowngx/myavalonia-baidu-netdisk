# G6：单文件上传闭环

## 实际修改与设计思路

新增 `IUploadSubmissionService` 与 `ILocalFilePicker`，Document 只负责选择文件和提交意图，不接触
Avalonia Storage、HTTP DTO 或文件流。提交服务冻结账号 ID/代际、本地绝对路径、远端目标、文件长度和时间；
Coordinator 仍是任务身份、状态与持久化的唯一所有者。

`BaiduUploadExecutor` 实现检查、4 MiB 分片 MD5、precreate、缺失分片 upload 和 create。0 字节文件使用
标准空内容 MD5 形成单分片事实；每次读取和 create 前重新核对文件长度与 UTC 修改时间。单次内存上限为
一个 4 MiB 分片，分片请求显式传递 Content-Length；固定 uploadid/partseq/content 的步骤允许一次认证重放，
create 明确禁止自动重放。

create 响应不确定时，仅分页查询父目录并核对目标路径、长度和可用 MD5；核对失败会保留原错误，不再次
调用 create。秒传直接完成；`rtype=3` 作为朴素的自动重命名冲突策略。上传成功只发布父目录变化事件，
仅路径完全匹配的 Document 刷新，其他 Document 的路径、分页与选择不受影响。

## SOLID 与朴素模式

- Submission、Executor、HTTP Adapter、文件选择 Adapter 和目录事件各自承担一个原因明确的职责（SRP）。
- Executor 依赖 `IBaiduUploadApi`、`IBaiduRemoteFileApi`、`IBaiduAccountSession` 等窄端口（DIP/ISP）。
- G5 的 Strategy 只替换 Upload 方向实现，Coordinator 无需修改（OCP）。
- 使用简单 Adapter 和 Observer；没有新增通用仓储、消息总线、MediatR 或服务定位器。

## 测试与开发门禁

新增测试覆盖 0 字节、单分片、多分片、固定 4 MiB 边界、只传缺失分片、秒传、文件中途变化、账号代际、
create 未知结果核对成功/失败、单次 create 边界、multipart Content-Length/固定参数、提交事实、最小目录事件、
模块对象图和 Tool Hide 描述符。所有文件均位于随机临时目录，HTTP 使用 HttpTest，不访问真实网络或账号。

```powershell
dotnet restore BaiduDiskPlugin.slnx --locked-mode
dotnet build BaiduDiskPlugin.slnx -c Debug --no-restore -warnaserror
dotnet test BaiduDiskPlugin.slnx -c Debug --no-build --no-restore
dotnet build BaiduDiskPlugin.slnx -c Release --no-restore -warnaserror
dotnet test BaiduDiskPlugin.slnx -c Release --no-build --no-restore
```

门禁结果：Debug/Release 构建零警告，48 个离线测试全部通过。

## 偏差、发布状态与回滚

- 冻结协议确认分片为 4 MiB，无协议偏差。未实现并行分片和断点续传，符合一期边界。
- Standalone 文件交互默认返回取消，不触碰个人目录；未运行真实账号上传。
- 未运行 AIFLOW、Windows CI/Smoke、ReleaseAcceptance、ALC 或真实 Host；未生成 ZIP。
- 当前 `publishable=false`。回滚本提交后上传按钮恢复禁用，G5 Coordinator/Tool 与浏览能力保留。
