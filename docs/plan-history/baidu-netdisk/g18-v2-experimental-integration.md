# G18：V2 实验性集成与统一本地门禁

## 1. 状态说明

G10–G18 的实验性集成已经完成，但本记录不是最终封板。当前 UI、批量交互和操作反馈仍允许继续实验与修改；
最终封板由后续独立任务执行。项目继续 `publishable=false`，G9 永久跳过。

## 2. 实际修改与设计思路

G18 将 G13–G16 的文件管理、详情/分类、关键词/listall、会话索引和条件语义搜索统一到一个 Document：

- 搜索分类下拉使用中文领域选项，目录、分类、关键词、索引和语义模式显示各自空态/错误标题；
- 搜索结果继续复用详情、下载、文件管理和“打开所在目录”，没有创建第二套结果 ViewModel；
- Standalone 默认注册固定离线账号和样例目录、详情、分类、关键词、listall、语义结果；
- Standalone 文件管理只返回演示结果，真实上传/下载和授权继续失败关闭；
- 正式 Plugin 不引用 Standalone，真实组合根和协议实现没有被预览数据污染；
- 更新 README、SOLID、项目职责、测试结果和 V2 计划，明确 G18 不是交互冻结或最终封板。

设计继续遵守 SOLID：Standalone 类型只是外层 Composition/Test Double；Document 依赖既有窄服务；分类展示
使用简单不可变选项，不引入转换框架；G17 拒绝/延后的能力没有生产端口、菜单或空实现。

## 3. 新增测试与安全检查

新增 `G18V2ExperimentalIntegrationTests`，覆盖：

- 20011/20012/20013 的 Quota、RateLimited、Permission 分类；
- 正式组合根可解析 G13–G16 全部窄端口与应用服务；
- 中文分类选项覆盖全部领域类别；
- 分享、最近、媒体、云解压、转写、AIFLOW、设备和 NAS 没有遗留生产入口；
- listall 拒绝 `has_more=1` 但 cursor 不前进的服务端响应。

覆盖率首次执行时分支为 61.78%，低于 65% 既有门槛。没有降低阈值，而是根据 coverlet 报告补充
Document V2 组合状态测试，覆盖模式文案、命令条件、文件操作、排序、详情、账号和分类投影；定向测试通过后，
分支门禁恢复为 66.08%。

安全检查使用 tracked source 范围确认：生产 C# 不包含 AIFLOW；没有 G17 禁止的专项端口或命令；本轮没有
新增真实 Token、SecretKey、dlink、短期 URL 或用户内容。Standalone 中的 token、MD5、账号和 URL 均为固定
不可用演示值，不进入正式 Plugin。

## 4. 统一本地门禁结果

执行日期：2026-08-30。

| 门禁 | 结果 |
| --- | --- |
| `dotnet restore BaiduDiskPlugin.slnx --locked-mode` | 通过，锁定依赖无需变更 |
| Debug `--no-restore -warnaserror` | 通过，0 警告、0 错误 |
| Debug 全量离线测试 | 206/206 通过 |
| Release `--no-restore -warnaserror` | 通过，0 警告、0 错误 |
| Release 全量离线测试 | 206/206 通过 |
| 行覆盖率阈值 80% | 通过，最终报告 86.17% |
| 分支覆盖率阈值 65% | 首次 61.78% 失败；补测试后通过，最终 66.08% |

按用户要求未执行 AIFLOW、Windows CI/Smoke、ReleaseAcceptance、ZIP/package、真实 Host、ALC、真实账号、
真实上传下载或发布门禁。

## 5. 已知偏差与实验项

- 文件管理 UI 继续采用单选。批量协议和逐项结果模型已存在，但批量部分成功交互尚未冻结；
- 缩略图仍展示安全 URL 文本，不下载、不缓存；
- ctime/mtime 已进入 listall 端口，当前 UI 没有日期选择器；
- 语义搜索内容预处理没有可稳定冻结的独立 error_no，因此未知错误保持 Unknown，不猜测；
- Standalone 只证明真实 View/Model 能使用离线端口，不证明 Host、真实权限、真实网络或发布包；
- 用户后续调整交互时，应更新相应 G18 测试和本文；最终封板前必须重新审阅第 15 节未勾选项。

## 6. 回滚

可先移除 Standalone 离线演示账号和样例 API，恢复登录空态；再回滚中文分类/空态文案，不影响 G10–G17
协议与应用服务。若需要缩小 V2 功能，按语义搜索 → 会话索引 → 分类/详情 → 文件管理 → 断点续传入口顺序关闭；
RemoteRoot、默认不覆盖、上传主机验证和下载完整性修正不可回退。
