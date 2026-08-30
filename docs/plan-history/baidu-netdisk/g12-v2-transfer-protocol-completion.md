# G12 V2 传输协议补齐实施记录

> 后续修订：G12 引用的 G11 RemoteRoot 边界已由 G19 的“全部文件” `/` 根目录替代；传输协议和完整性策略不变。

> 完成日期：2026-08-30
> 状态：已完成
> 发布属性：`publishable=false`

## 1. 本步目标

补齐 locateupload、会员分片计划和安全下载续传，使上传与下载遵守 G10 冻结的当前公开协议，且不扩大
执行器、HTTP Adapter 或 Coordinator 的职责。

## 2. 上传实施结果

- 上传链调整为 precreate → locateupload → 缺失分片 → create；
- locateupload 结果只接受 HTTPS 且主机为 `d.pcs.baidu.com` 或其 `.pcs.baidu.com` 子域；
- 分片请求使用校验后的短期主机，不再固定写入生产上传域名；
- 新增 `IUploadPlanFactory`，普通/VIP/SVIP 分别使用 4/16/32 MiB 分片与 4/10/20 GiB 上限；
- 未知 vip_type 按普通账号保守处理，最大分片数统一为 1024；
- 上传提交和执行前都会验证计划，大文件在计算 MD5 或读取内容前失败；
- 原有 RemoteRoot、自动重命名、create 未知结果核对与实际 Target 回写保持不变。

## 3. 下载实施结果

- 下载端口显式接收起始偏移并返回服务端实际接受的起点；
- Range 在每一跳重定向重新发送，只有 206 与匹配 Content-Range 才允许追加；
- Range 收到 200 时清空旧内容并从零写入，416 与错位范围按完整性错误使部分文件失效；
- `.part` 继续使用目标文件名和任务 ID 的稳定命名，显式重试前重新获取 dlink 与 filemetas；
- 续传时先把已有部分计入全文件 MD5，再追加剩余内容；
- 取消和可重试失败保留 `.part`，完整性错误删除；完成后仍执行长度、MD5 和无覆盖原子发布；
- 实际发布文件若自动编号，Coordinator 继续持久化真实 Target。

## 4. 设计说明

- `IUploadPlanFactory` 只做账号事实到传输边界的转换；
- `UploadRoute` 与 `DownloadOpenResult` 是窄结果对象，不把 Flurl 类型泄漏到 Application；
- HTTP Adapter 负责协议数字、主机与 Content-Range，执行器负责本地文件事实和完整性；
- 没有新增复杂状态机、通用策略框架或隐藏后台重试，所有恢复仍由用户显式重试触发。

## 5. 验证

- Debug `--no-restore -warnaserror` 构建通过，0 警告、0 错误；
- G6/G7/G12 相关离线测试通过；
- 覆盖会员计划、超限拒绝、安全/不安全上传主机、动态分片主机、Range 请求、206、Content-Range、
  200 回退、稳定 part 续传、全文件 MD5、取消保留与原子发布。

按用户要求，本步未运行 G18 全量门禁，也未运行 AIFLOW、Windows CI、ZIP、真实 Host、ALC 或发布门禁。

## 6. 回滚

可整体回滚本步提交。回滚不会删除用户现有 `.part`、最终下载文件、设置、凭据或传输历史；若临时关闭续传，
仍应保留 G11 的 RemoteRoot 和安全冲突策略，不能恢复默认覆盖。
