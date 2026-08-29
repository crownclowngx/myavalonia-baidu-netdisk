# BaiduDiskPlugin 百度网盘开放 API 基础能力实施计划

> 计划状态：G0–G8 开发期实施完成；始终 `publishable=false`
> 基线日期：2026-08-29
> 插件源码基线：`e1cd514`（仅包含模板示例能力）
> 当前交付基线：.NET 10、Plugin SDK/UI `3.3.0`、manifest schema 2、Windows x64
> HTTP 技术选择：Flurl.Http `4.0.2`，只调用百度网盘开放平台公开 HTTP API

> 开发期门禁约束：G0–G8 不运行 AIFLOW、Windows CI/Smoke、ReleaseAcceptance，
> 不生成发布 ZIP，也不执行真实 Host、ALC 或真实账号发布验收。上述事项统一延后到 G9。

| 实施包 | 状态 | 记录 |
| --- | --- | --- |
| G0 | 已完成 | `docs/plan-history/baidu-netdisk/g0-protocol-product-dependency-baseline.md` |
| G1 | 已完成 | `docs/plan-history/baidu-netdisk/g1-domain-application-http-foundation.md` |
| G2 | 已完成 | `docs/plan-history/baidu-netdisk/g2-oauth-credentials-login.md` |
| G3 | 已完成 | `docs/plan-history/baidu-netdisk/g3-lifecycle-readiness-local-state.md` |
| G4 | 已完成 | `docs/plan-history/baidu-netdisk/g4-drive-browser-document.md` |
| G5 | 已完成 | `docs/plan-history/baidu-netdisk/g5-transfer-coordinator-tool.md` |
| G6 | 已完成 | `docs/plan-history/baidu-netdisk/g6-file-upload-loop.md` |
| G7 | 已完成 | `docs/plan-history/baidu-netdisk/g7-file-download-loop.md` |
| G8 | 已完成 | `docs/plan-history/baidu-netdisk/g8-reliability-security-ui-closure.md` |
| G9 | 延后 | 发布阶段另行执行 |

本文定义 BaiduDiskPlugin 第一阶段登录、目录浏览、文件上传和文件下载的产品形态、边界、依赖、
协议事实、实施顺序和验收门禁。它不以百度 Go SDK 作为运行时依赖；官方 SDK 仅用于交叉核对 HTTP
请求链、字段和错误处理，最终实现由插件内部的 .NET/Flurl 适配器完成。

每个实施包完成后，应把实际修改、测试、制品摘要、偏差和回滚记录写入
`docs/plan-history/baidu-netdisk/`。本文只描述目标和门禁，不预填实施结果。

## 1. 目的与固定结论

当前插件只有一个模板 `MainDocument`、一个简单 View 和一条示例 Workbench Command，没有登录、
HTTP、凭据、远端文件模型或传输任务。第一阶段要形成以下真实用户闭环：

```text
配置百度开放平台应用
        ↓
设备码授权并保存 Token
        ↓
浏览当前账号的远端目录
        ├─ 选择本地文件 → 上传到当前目录
        └─ 选择远端文件 → 下载到本地目录
                              ↓
                        传输中心观察、取消和重试
```

固定结论如下：

1. 产品形态为一个 scoped 网盘浏览 Document、一个 singleton 传输中心 Tool 和一个短期登录窗口；
2. OAuth、文件查询、上传、下载、凭据和任务持久化全部是插件私有 Service，不进入 Host SDK；
3. 后台传输由插件级 Coordinator 和 Lifecycle 持有，不由 Document、Tool 或 View 的可见性控制；
4. HTTP 使用 Flurl.Http，但 Flurl 类型不得穿越 Application 接口、Document 或 Tool 公共边界；
5. 使用插件私有、DI 持有的命名 Flurl Client，不依赖进程全局静态配置；
6. 第一版只支持单账号、普通文件上传和普通文件下载，不支持目录递归、分享、回收站和同步盘；
7. 远端目录内容是服务端事实，不保存到 Host Document envelope；
8. Access Token、Refresh Token、SecretKey、授权码和 dlink 都属于敏感数据，不进入日志、异常展示或
   普通设置文件；
9. 当前正式制品仍为 `win-x64`。代码契约避免无意义的 Windows 耦合，但 Linux 发布不是本计划的
   完成条件；
10. 不复制 BiliDownloader 的业务代码。只复用已经验证的插件生命周期、私有依赖打包和测试原则。

### 1.1 已确认产品决策与剩余假设

产品所有者已经确认采用 **方案 A：个人/内部使用**。这是第一版固定边界：

- 用户提供自己的百度开放平台 AppKey 和 SecretKey；
- 插件在本机直接完成设备码申请、Token 交换和 Refresh Token 刷新；
- 第一版不建设、不依赖 OAuth Broker；
- 第一版制品不得以“可安全公开分发给不受信任用户”进行宣传或发布；
- SecretKey 只进入专用受保护凭据边界，不写入普通 JSON、源码、环境导出、日志或 plan-history。

其余实施采用以下保守假设：

- OAuth 首选设备码模式，授权范围为 `basic,netdisk`；
- 一个插件 Provider 同时只维护一个活动百度账号；
- 默认远端根目录由应用配置明确给出，不从显示名称拼接 `/apps/<name>`；
- 默认上传冲突策略为服务端自动重命名；
- 默认下载冲突策略为本地自动编号，不覆盖已有文件；
- 第一版真实 Host 验收使用 Windows x64。

若未来要公开分发给不受信任用户，必须另立计划，把本地 SecretKey 模式替换为服务端 OAuth Broker，
重新完成威胁模型、隐私、凭据迁移和发布验收。桌面 DLL 无法安全隐藏固定 SecretKey，代码混淆不能
改变这一事实；该变化不属于第一版的兼容小改。

### 1.2 实施范围

本计划覆盖：

- 百度开放平台应用配置及显式有效性检查；
- OAuth 设备码申请、轮询、Token 获取、刷新和退出本地登录；
- 用户信息与容量展示；
- 根目录和子目录浏览、面包屑、上级、刷新、排序和分页；
- 本地文件选择、上传预创建、分片上传和最终创建；
- 远端文件选择、获取 dlink、流式下载、校验和原子落盘；
- 持久化传输任务、进度、取消、失败、重试和中断恢复；
- 插件 Lifecycle、Document Scope、Tool singleton、Standalone 预览和真实 Host 验收；
- Flurl 请求契约测试、错误映射、重试边界和诊断脱敏；
- Release ZIP 中插件私有依赖和共享依赖边界。

### 1.3 明确非目标

第一阶段不实现：

- 文件夹递归上传或下载；
- 搜索、复制、移动、重命名、删除、回收站和分享链接；
- 自动双向同步、增量备份、虚拟文件系统或资源管理器挂载；
- 多账号同时在线或账号间传输；
- 下载断点续传、上传跨进程分片续传和并行分片上传；
- 缩略图缓存、媒体预览和在线播放；
- Workflow Action、AI Tool 或跨插件 API；
- Host SDK、manifest schema、Document envelope 或 layout schema 变更；
- Linux 正式制品、Linux Secret Service 集成和跨 RID 发布；
- 公网 OAuth Broker 的部署、运营和隐私政策。

### 1.4 设计纪律

- 按所有权和变化原因拆分，不按接口数量机械建立类；
- ViewModel 表达用户状态和意图，不直接拼 URL、解释 errno 或写文件；
- HTTP DTO 保持 internal，只在 Infrastructure 与 Application 映射边界内存在；
- 所有网络和文件操作接受 `CancellationToken`，不得使用 `async void`；
- 构造函数不访问网络、磁盘或打开窗口；
- 远端事实、任务事实、账号事实各有唯一所有者；
- 自动重试必须先证明幂等性，不因 Flurl 调用简洁而统一重试所有请求；
- 测试默认不访问真实百度账号；真实联网测试必须显式启用并使用专门测试目录；
- 不为测试增加静态服务定位器、Host internal 引用或第二套 Standalone 业务实现。

## 2. 协议与源码事实基线

### 2.1 本地工程事实

当前插件：

- 稳定 Plugin ID 为 `myavalonia.plugin.baidu.netdisk`；
- 当前仅登记 `myavalonia.plugin.baidu.netdisk.document.main`；
- `MainDocument` 是普通 `IPluginDocument`；
- Standalone 直接承载同一 Plugin 项目的 View 和 Model；
- Plugin SDK 与 UI SDK 版本为 `[3.3.0]`；
- Build 包版本为 `[1.1.2]`；
- 当前 `ManagedPluginRuntimeIdentifier` 为 `win-x64`；
- 仓库当前没有任何 HTTP 或持久化第三方包。

### 2.2 外部事实源

实施时按以下优先级核对协议：

| 优先级 | 来源 | 用途 |
| --- | --- | --- |
| 1 | 百度网盘开放平台文档中心 `https://pan.baidu.com/union/doc/` | 参数、权限、限制和错误码的规范事实 |
| 2 | OAuth 官方域名 `https://openapi.baidu.com` | 授权和 Token 端点事实 |
| 3 | `baidu-netdisk/baidu-drive-sdk-go` 固定提交 | 对照官方公开 HTTP 请求链和最小 DTO |
| 4 | `baidu-netdisk/mcp` 的生成客户端 | 交叉核对 Refresh Token 等 SDK main 尚未封装的公开端点 |
| 5 | 本插件协议契约测试 | 固化已经人工确认的请求和响应形状 |

G0 必须记录实际核对日期、官方页面标题、URL 和 SDK commit SHA。网页短链若只返回文档首页或动态
外壳，不得据此猜测字段；应回到文档目录可见内容或官方仓库源码，并把不确定项列为阻断项。

### 2.3 第一阶段协议矩阵

| 能力 | HTTP 事实 | 主要结果 |
| --- | --- | --- |
| 设备码 | `GET https://openapi.baidu.com/oauth/2.0/device/code` | device_code、user_code、verification_url、qrcode_url、expires_in、interval |
| 设备 Token | `GET https://openapi.baidu.com/oauth/2.0/token?grant_type=device_token` | access_token、refresh_token、expires_in、scope |
| 刷新 Token | `GET https://openapi.baidu.com/oauth/2.0/token?grant_type=refresh_token` | 新 access_token、refresh_token 和有效期 |
| 用户信息 | `GET https://pan.baidu.com/rest/2.0/xpan/nas?method=uinfo` | 用户 ID、名称、会员类型 |
| 容量 | `GET https://pan.baidu.com/api/quota` 或文档确认后的当前端点 | total、used、free 派生值 |
| 目录列表 | `GET https://pan.baidu.com/rest/2.0/xpan/file?method=list` | fs_id、path、filename、size、isdir、mtime、md5 |
| 上传预创建 | `POST https://pan.baidu.com/rest/2.0/xpan/file?method=precreate` | uploadid、缺失分片、秒传状态 |
| 上传分片 | `POST https://d.pcs.baidu.com/rest/2.0/pcs/superfile2?method=upload` | 分片 MD5 |
| 上传完成 | `POST https://pan.baidu.com/rest/2.0/xpan/file?method=create` | fs_id、path、size、md5 |
| 下载元信息 | `GET https://pan.baidu.com/rest/2.0/xpan/multimedia?method=filemetas&dlink=1` | dlink、size、md5 |
| 下载内容 | 对 dlink 发起 `GET` | 文件响应流 |

容量接口、应用可见根目录、允许的分片规格、Token 有效期和错误码必须在 G0 以当前官方文档重新确认，
不能仅凭历史经验冻结。

### 2.4 协议文档落点

G0 建立：

```text
docs/baidu-open-api/
  source-baseline.md
  oauth.md
  account-and-quota.md
  file-list.md
  upload.md
  download.md
  errors-and-retry.md
```

每个接口文档至少包含：method、host、path、query、body、content type、scope、最小 DTO、业务错误、
分页或有效期、幂等性、重试政策、脱敏字段、契约测试名称和最后核对日期。

## 3. 产品形态与 UI 所有权

### 3.1 贡献分类

| 产品对象 | SDK 分类 | 生命周期 | 负责 | 不负责 |
| --- | --- | --- | --- | --- |
| `BaiduDriveDocument` | `AddDocument` | 每次打开独立 Scope | 当前目录、列表、导航、选择、页面命令和局部状态 | Token、后台队列、全局任务和 Flurl |
| `TransferCenterToolViewModel` | `AddTool` | 插件级 singleton | 活动任务、历史、进度、取消和重试投影 | 创建任务线程、控制插件生命周期 |
| `LoginWindow` | 插件私有窗口 | 每次登录短期创建 | 展示授权地址、二维码/用户码、轮询状态和取消 | 保存 Token、维护全局账号事实 |
| `BaiduDiskPluginLifecycle` | `UseLifecycle` | 插件级 singleton | 本地恢复、Coordinator 启停、关闭排空 | 展示 UI、主动弹窗、拥有 Document |
| Application/Infrastructure Services | 私有 DI | 见 4.4 | 账号、查询、传输、存储、HTTP | Host Dock 和工作台布局 |

### 3.2 网盘浏览 Document

页面最小区域：

```text
┌────────────────────────────────────────────────────────────┐
│ 账号/容量       登录或退出       刷新                       │
├────────────────────────────────────────────────────────────┤
│ ←  ↑  / apps / app-root / current            [上传文件]    │
├────────────────────────────────────────────────────────────┤
│ 名称             大小          修改时间          类型       │
│ 文件夹 A                                                    │
│ 文件 B.zip       12.4 MB       2026-08-29        文件       │
├────────────────────────────────────────────────────────────┤
│ 选中 1 项                              [下载] [打开目录]     │
└────────────────────────────────────────────────────────────┘
```

Document 状态至少包括：

- `AccountSnapshot` 的只读投影；
- `CurrentPath` 和标准化面包屑；
- 当前页不可变远端项集合；
- `Start`、`Limit`、排序字段和方向；
- 当前选择；
- `Idle/Loading/Ready/Empty/Faulted/AuthenticationRequired`；
- 当前请求 generation，用于丢弃迟到响应；
- 当前 Document 自己的加载取消源。

目录切换必须取消旧请求；即使旧请求晚于新请求返回，也不得覆盖新目录。两个 Document 的
`CurrentPath`、选择和加载状态相互独立，但观察同一个账号会话和远端事实服务。

### 3.3 传输中心 Tool

Tool 最小能力：

- 活动、已完成、失败三个筛选；
- 上传/下载方向和稳定 Task ID；
- 当前状态、已传输字节、总字节、百分比、速度和错误摘要；
- 取消等待或运行中的任务；
- 对 Failed/Interrupted 任务执行显式重试；
- 下载成功后打开所在目录；
- 登录失效时显示“等待重新登录”，不伪报网络失败；
- Tool 被隐藏后任务继续，恢复时从任务事实源重新投影。

### 3.4 登录窗口

登录窗口显示：

- 首次使用时的 AppKey、SecretKey 密码输入、RemoteRoot 和“记住此应用配置”选项；
- 后续只显示应用“已配置”状态及“替换/清除配置”，不把已保存 SecretKey 回填到 UI；
- 应用配置缺失或无效状态；
- 用户码；
- 验证网址和“在浏览器中打开”；
- 可用时显示二维码；
- 剩余有效时间；
- `WaitingForUser/Authorized/Expired/Faulted/Cancelled`；
- 取消按钮。

第一版不强制引入 QRCoder。若服务端 `qrcode_url` 能可靠显示，则使用 Flurl 下载为内存流并由 Avalonia
解码；若 G0 证明需要本地生成二维码，再单独评审 QRCoder 依赖和私有资产闭包。

## 4. 目标架构与依赖方向

### 4.1 依赖方向

```text
Views / Document / Tool
          ↓
Application ports + immutable models
          ↓
Use cases / account state / transfer coordinator
          ↓
Infrastructure adapters
  ├─ Flurl HTTP
  ├─ credential protection
  ├─ atomic JSON task/settings store
  └─ local file system / platform interaction
```

反向依赖通过插件私有接口完成。Infrastructure 可以引用 Flurl；Application、Document 和 Tool 不引用
`IFlurlRequest`、`IFlurlResponse`、`FlurlHttpException` 或 HTTP DTO。

### 4.2 目标目录

```text
src/BaiduDiskPlugin.Plugin/
  Constants/
    PluginIds.cs
  Features/
    DriveBrowser/
      BaiduDriveDocument.cs
      BaiduDriveView.axaml
      BaiduDriveView.axaml.cs
    TransferCenter/
      TransferCenterToolViewModel.cs
      TransferCenterToolView.axaml
      TransferCenterToolView.axaml.cs
      TransferTaskItemViewModel.cs
    Login/
      LoginWindow.axaml
      LoginWindow.axaml.cs
      LoginWindowViewModel.cs
  Application/
    Authentication/
    RemoteFiles/
    Transfers/
  Domain/
    Accounts/
    RemoteFiles/
    Transfers/
  Infrastructure/
    Http/
      BaiduFlurlClientCacheFactory.cs
      BaiduOAuthApi.cs
      BaiduAccountApi.cs
      BaiduFileApi.cs
      BaiduUploadApi.cs
      BaiduDownloadApi.cs
      BaiduApiErrorParser.cs
    Credentials/
    Persistence/
    FileSystem/
  Plugin/
    BaiduDiskPluginModule.cs
    BaiduDiskPluginServices.cs
    BaiduDiskPluginLifecycle.cs
    BaiduDiskPluginReadiness.cs
```

实际文件可以在实施时按代码规模合并；不得重新形成一个同时负责 OAuth、文件列表、上传、下载、存储和
UI 的 `BaiduDiskService`。

### 4.3 稳定身份

保留现有 Plugin ID。G4/G7 前完成以下 ID：

```text
myavalonia.plugin.baidu.netdisk.document.drive-browser
myavalonia.plugin.baidu.netdisk.tool.transfer-center
```

现有 `document.main` 尚未发布真实业务数据。若无外部制品兼容承诺，G4 可一次性改为
`document.drive-browser` 并删除旧 ID；不得长期注册两个同义 Document。若已经有人部署并依赖旧 ID，
则保留 `document.main` 作为正式身份，只改变显示名称和类型名称。G0 必须记录最终选择。

第一版不保留模板示例 Command。局部刷新、上传、下载和登录继续使用 ViewModel 命令。只有完成产品验收
后，才评审是否将“刷新当前目录”提升为 Workbench Command；快捷键不是第一阶段目标。

### 4.4 DI 生命周期

| 类型/端口 | 生命周期 | 理由 |
| --- | --- | --- |
| `BaiduDriveDocument` | Host 最终追加 scoped | 每个浏览页面拥有独立导航和取消状态 |
| `TransferCenterToolViewModel` | Host 最终追加 singleton | 隐藏/恢复保持同一任务投影 |
| `BaiduDiskPluginLifecycle` | Host 最终追加 singleton | 唯一初始化和关闭所有者 |
| `IFlurlClientCache` | singleton | 复用底层 HttpClient，避免 socket 耗尽 |
| OAuth/File/Upload/Download API adapters | singleton | 无页面状态，只依赖命名 Client 和窄状态端口 |
| `IBaiduAccountSession` | singleton | 一个 Provider 只有一个账号事实源 |
| `IBaiduCredentialStore` | singleton | 串行保护凭据读写 |
| `ITransferTaskStore` | singleton | 任务事实唯一持久化所有者 |
| `IBaiduTransferCoordinator` | singleton | 后台队列与并发控制不依赖视图 |
| `ITransferSubmissionService` | singleton | 所有 Document 向同一队列提交 |
| 文件/窗口交互适配器 | singleton | 无用户状态，按调用创建短期交互 |

贡献根只通过 `AddDocument`、`AddTool` 和 `UseLifecycle` 登记，不再手工调用 `AddScoped/AddSingleton`。

## 5. 应用库与 Flurl 使用方案

### 5.1 必需依赖

| 包/程序集 | 计划版本 | 用途 | 是否进入插件 ZIP |
| --- | --- | --- | --- |
| `Flurl.Http` | `[4.0.2]` | URL、query、表单、multipart、命名 Client、流式响应和 `HttpTest` | 是，插件私有 |
| `Flurl` | `4.0.0`，由 Flurl.Http 传递 | URL builder | 是，显式声明私有资产所有权 |
| `CommunityToolkit.Mvvm` | 现有 `[8.4.2]` | ObservableObject、RelayCommand/AsyncRelayCommand | Host 当前共享策略，沿现有模板 |
| `System.Text.Json` | .NET 10 BCL | DTO 和本地 JSON | 否，不新增包 |
| `System.Threading.Channels` | .NET 10 BCL | 传输唤醒/调度 | 否，不新增包 |
| `System.Security.Cryptography` | .NET 10 BCL | MD5、AES-GCM、随机数和清零 | 否，不新增包 |
| Plugin SDK/Core/UI/Build | 现有精确版本 | 插件协议和打包 | Host/开发期边界保持现状 |

项目声明目标：

```xml
<PackageVersion Include="Flurl.Http" Version="[4.0.2]" />

<PackageReference Include="Flurl.Http" />

<ManagedPluginPrivatePackage Include="Flurl;Flurl.Http" />
```

`ManagedPluginPrivatePackage` 必须同时包含 `Flurl` 和 `Flurl.Http`，不能只依赖普通 CopyLocal。最终 ZIP
必须包含 `Flurl.dll`、`Flurl.Http.dll`，不得包含 Host 提供的 SDK、Avalonia、CommunityToolkit 或
`Microsoft.Extensions.*` 重复副本。

### 5.2 暂不引入的包

| 包 | 第一阶段处理 |
| --- | --- |
| Polly | 不引入；重试必须理解百度 errno、请求幂等性和 uploadid，通用装饰器反而容易错误重试 |
| Microsoft.Data.Sqlite | 不引入；第一版任务量小，使用版本化原子 JSON 快照，减少原生 RID 闭包 |
| QRCoder | 暂不引入；优先使用百度返回的 qrcode_url，确有必要再评审 |
| Flurl.Http.Newtonsoft | 不引入；Flurl 4 默认使用 System.Text.Json，与当前目标一致 |
| Refit/RestSharp | 不引入；与已经选定的 Flurl 重复 |
| 第三方百度网盘 SDK | 不引入；本计划明确直接调用官方 HTTP API |

### 5.3 Flurl Client 所有权

禁止在生产代码中使用进程全局 `FlurlHttp.Clients.WithDefaults` 或随处写字符串扩展调用。插件注册一个
私有 `IFlurlClientCache`，至少包含：

| 名称 | Base URL | 用途 | Token 注入 |
| --- | --- | --- | --- |
| `oauth` | `https://openapi.baidu.com` | device code、device token、refresh token | 不注入 access_token |
| `xpan` | `https://pan.baidu.com` | 用户、容量、列表、precreate、create、filemetas | 每个请求显式 query 注入 |
| `pcs` | `https://d.pcs.baidu.com` | multipart 分片上传 | 每个请求显式 query 注入 |
| `download` | 无固定 Base URL | 只消费刚取得的 dlink | 初始请求显式注入 Token 和规定 User-Agent |

不通过共享 mutable client header 保存 Token。Token 在发送请求前从 `IBaiduAccessTokenProvider` 获取并
加入当前请求 query；账号切换后旧 Client 不保留旧 Token。

Flurl 默认不把普通 header 和 Authorization header转发给重定向目标。本插件继续禁止 HTTPS 降级，限制
最大重定向次数，并只在初始 dlink 请求设置所需 User-Agent。不得把 SecretKey 或 Refresh Token放入
`xpan`、`pcs` 或下载 Client。

### 5.4 Flurl 封装边界

每个 API adapter 只负责：

1. 构造官方定义的 URL、query 和 body；
2. 发送请求并读取有上限的 JSON 错误/成功正文；
3. 解析 HTTP 与百度业务错误；
4. 返回 internal HTTP DTO；
5. 保留 cancellation；
6. 产生已经脱敏的诊断上下文。

Application service 负责：

- 参数语义和路径规范；
- DTO 到 Domain 模型的映射；
- Token 刷新后单次重放；
- 上传/下载多步骤编排；
- 任务状态机和重试政策；
- 用户可读错误分类。

### 5.5 JSON 与错误响应

统一错误解析器必须兼容至少四类响应：

- `errno/errmsg/request_id`；
- `error_code/error_msg`；
- `error/error_description`；
- `error_no/error_msg`。

`BaiduApiException` 至少包含：错误分类、errno、HTTP status、request_id、HTTP method、脱敏 endpoint 和
有上限的脱敏响应摘要。它不保存完整 URL，也不把 query 中的 Token 带入 `Message`。

### 5.6 超时与取消

- 元数据 GET：单请求默认 15 秒；
- OAuth 申请/轮询请求：单请求默认 15 秒，整体受登录窗口 expiry/cancellation 控制；
- precreate/create：默认 30 秒；
- 单分片上传：默认 2 分钟；
- 文件下载：不使用固定总超时，以取消令牌和无进展超时控制；
- Plugin shutdown 使用 Host 提供的取消令牌，并有明确排空上限；
- 用户取消与超时要区分，不能统一展示为“网络错误”。

### 5.7 流式传输

下载使用 Flurl 的低层 `SendAsync` 并请求 `HttpCompletionOption.ResponseHeadersRead`，随后从
`IFlurlResponse.ResponseMessage.Content` 获取流；不得使用 `GetBytesAsync` 或先完整缓冲。

上传分片使用受限 `FileStream`/`HttpContent` 和已知 Content-Length。G6 必须用 loopback server 证明
请求不是 chunked transfer，并证明峰值内存与文件总大小无关。Flurl 的 multipart builder 可以使用，但
若无法稳定计算 Content-Length，应实现插件私有的 bounded multipart content，而不是把整个文件读入内存。

### 5.8 Flurl 测试边界

普通 JSON、query、form、HTTP 错误和轮询测试使用 `Flurl.Http.Testing.HttpTest`。流式下载、Content-Length、
multipart 和取消传播使用进程内 loopback HTTP server，因为 `HttpTest` 不能替代真实流和连接行为。

测试不得依赖 Flurl 全局静态状态。若 `HttpTest` 的 ambient 隔离导致并发污染，相关集合串行运行并在每次
测试释放后证明没有残留调用；优先通过注入 `IFlurlClientCache` 进一步隔离。

## 6. OAuth、账号与凭据安全

### 6.1 应用配置

定义不可变 `BaiduOpenApiApplicationOptions`：

- `AppKey`；
- SecretKey 取得方式，不在普通 options 对象中长期保存明文；
- `Scope`，第一版固定并验证为 `basic,netdisk`；
- `RemoteRoot`；
- 可选显示名称。

方案 A 的首次登录窗口就是应用配置入口。AppKey 可以进入普通版本化设置；SecretKey 必须与 Token 一样
进入受保护凭据 Store。用户取消“记住此应用配置”时，AppKey/SecretKey 和 Token 都采用 session-only，
进程结束后失效。替换应用配置必须先停止旧授权轮询、使旧 Token 失效并要求重新授权，不能把旧 Token
带到新 AppKey 下尝试调用。

配置来源由 `IBaiduApplicationCredentialProvider` 抽象：

- 开发/内部模式可从专用受保护配置取得 AppKey/SecretKey；
- 测试模式注入内存值；
- 未来公开模式可替换为 OAuth Broker，不修改 Document、Tool 和传输服务。

环境变量只作为开发和 CI 注入，不在 UI、日志或本地配置导出中回显 SecretKey。

### 6.2 Token 模型

`BaiduTokenSet` 至少包含：

- AccessToken；
- RefreshToken；
- Scope；
- `ExpiresAtUtc`，由接收时的时钟和 `expires_in` 计算；
- Token payload schema version；
- 最近刷新时间。

Token 刷新使用 single-flight：同一时刻只有一个 refresh 请求，其他调用等待同一结果。API 返回认证失效
时最多强制刷新一次并重放一次；再次失败后进入 `AuthenticationRequired`，禁止无限循环。

若刷新响应轮换 Refresh Token，必须以新 TokenSet 原子替换旧值。保存失败时不得只在内存中继续使用新
Refresh Token 并丢失可恢复性；应把账号状态标为持久化故障并提示用户重新登录或改用仅会话模式。

### 6.3 凭据存储

定义：

```text
IBaiduCredentialStore
  LoadAsync
  SaveAsync
  DeleteAsync

ICredentialProtector
  Protect
  Unprotect
```

当前 win-x64 正式基线优先使用 Windows CurrentUser 保护能力。G2 必须先验证 .NET 10 对应实现和包闭包，
再决定是否增加 `System.Security.Cryptography.ProtectedData` 私有包；不得在计划阶段猜版本。

同时提供 `SessionOnlyCredentialStore`：当平台安全存储不可用或用户拒绝持久化时，只在进程内保存 Token。
Linux 持久化必须在后续计划接入 Secret Service 或等价安全存储，不能静默退化为明文，也不能宣称把密钥
和密文放在同一目录即可抵御用户目录整体泄露。

### 6.4 账号状态机

```text
Unconfigured
  → SignedOut
  → Authorizing
  → SignedIn
  → Refreshing
  → SignedIn

任意活动态 → AuthenticationRequired
任意活动态 → Faulted（仅不可恢复的本地存储/配置故障）
SignedIn → SignedOut（本地退出并删除凭据）
```

网络暂时不可用不等于 Token 无效。恢复保存会话时先投影为可离线识别的账号状态，再后台验证，不用 Host
启动等待外网。Document 可以显示最近账号信息和“网络不可用”，但不能用旧列表冒充实时结果。

### 6.5 设备码轮询

- 严格使用服务端 `interval`；
- 整体截止时间由 `expires_in` 决定；
- `authorization_pending` 继续等待；
- 服务端要求减速时增加间隔；
- expired/cancelled/denied 映射为不同终态；
- 用户关闭登录窗口立即取消轮询；
- 成功后先安全持久化 Token，再发布 SignedIn；
- 授权码、device_code 和完整响应不写诊断。

### 6.6 退出

第一版“退出”定义为本地退出：

1. 阻止新任务提交；
2. 将等待或运行任务转为 `WaitingForAuthentication` 或由用户确认取消；
3. 清除内存 Token；
4. 删除持久化凭据；
5. 发布 SignedOut；
6. 清除 Document 的远端列表投影。

若官方提供 Token revoke，后续可增加“撤销授权”，不得把本地退出虚假描述为服务端撤权。

## 7. 远端目录浏览

### 7.1 Domain 模型

`RemoteDriveItem` 至少包含：

- `FsId`；
- `Path`；
- `Name`；
- `IsDirectory`；
- `Size`；
- `ModifiedAt`；
- `Category`；
- 可空 `Md5`；
- 可空缩略图信息，但第一版不加载。

路径是百度远端 POSIX 风格路径。远端路径与本地 `System.IO.Path` 完全分开；不能用 Windows 路径 API
拼接远端路径。建立 `BaiduRemotePath` 值对象，负责根、父级、子项和非法段校验。

### 7.2 查询用例

`IRemoteDirectoryService.ListAsync` 输入：remote path、start、limit、order、desc。输出：不可变页结果和
是否可能还有下一页。服务端没有可靠 total 时，不伪造总页数；以返回数量小于 limit 判断末页，并允许
用户继续加载。

Document 不自动遍历全部目录。进入目录、刷新和翻页均由显式用户意图触发。

### 7.3 列表刷新协作

上传成功后 `ITransferCompletionFeed` 发布最小 `RemotePathChanged` 事件。只有当前目录匹配的 Document 才
重新加载；其他 Document 不被强制导航。事件不携带 Control、ViewModel 或 Flurl DTO。

## 8. 上传设计

### 8.1 提交请求

Document 经文件选择器得到本地绝对路径后，创建 `UploadSubmission`：

- 稳定 Task ID；
- 本地路径；
- 远端目标目录；
- 目标文件名；
- 冲突策略；
- 提交时间；
- 账号代际或账号 ID。

提交阶段只做轻量路径和登录检查，不在 UI 线程扫描完整文件或计算 MD5。

### 8.2 执行阶段

```text
Queued
  → InspectingLocalFile
  → HashingBlocks
  → Precreating
  → UploadingBlocks
  → CreatingRemoteFile
  → Verifying
  → Completed
```

执行规则：

1. 以只读、允许其他读取的 FileStream 打开本地文件；
2. 记录文件长度和最后修改时间；
3. 按 G0 确认的分片大小计算有序 MD5；
4. 文件扫描后再次核对长度/mtime，变化则失败关闭；
5. 调用 precreate；
6. 秒传成功时不上传分片，但仍通过列表或元信息核对最终文件；
7. 只上传服务端要求的分片；
8. create 使用完整且顺序正确的 block list；
9. 返回事实与本地长度/MD5 不一致时进入 IntegrityFailed；
10. 成功后发布目录变化事件。

### 8.3 上传并发与重试

第一版全局只运行一个上传任务，分片串行。这样先验证协议、取消和内存边界；并行分片属于后续性能优化。

允许重试：

- 临时 DNS/连接故障；
- timeout；
- HTTP 408、429、5xx；
- 百度明确的频率限制；
- 相同 uploadid、partseq 和内容的分片上传。

不允许盲目重试：

- 参数、权限、空间不足、非法路径；
- create 在响应未知时直接再次执行；
- 自动重命名策略下可能产生第二个文件的请求。

create 响应未知时先查询目标目录或元信息完成 reconcile；无法证明成功或失败时标记 `NeedsReview`。

## 9. 下载设计

### 9.1 提交请求

下载任务保存：FsId、远端路径、远端文件名、预期 size/MD5、本地目标目录、冲突策略和账号代际。
dlink 不持久化，因为它短期有效且属于敏感 URL。

### 9.2 执行阶段

```text
Queued
  → ResolvingMetadata
  → PreparingDestination
  → DownloadingToPartFile
  → Verifying
  → PublishingAtomically
  → Completed
```

规则：

1. 每次实际执行或重试时重新获取 dlink；
2. 文件写入与最终文件同目录的唯一 `.part` 路径；
3. 使用流式响应和异步 FileStream；
4. 进度按节流间隔发布，不能每个 buffer 都写磁盘状态；
5. 完成后核对长度；有可信 MD5 时计算并核对；
6. 校验通过后原子移动为最终文件；
7. 默认不覆盖现有文件；
8. 取消保留或删除 `.part` 的政策必须稳定，第一版选择删除并在任务事实中记录取消；
9. 失败清理异常不得覆盖主要下载异常。

### 9.3 下载重试

第一版不承诺 Range 续传。重试从新 dlink 和新 `.part` 开始。允许在任务级显式重试网络/服务端临时失败；
权限、目录、磁盘空间、校验失败和路径冲突必须由用户处理或使用明确冲突策略。

## 10. 传输任务事实与持久化

### 10.1 状态模型

公共任务状态：

```text
Queued
Running
WaitingForAuthentication
Cancelling
Completed
Failed
Cancelled
Interrupted
NeedsReview
```

上传/下载内部阶段可以更细，但持久化 schema 必须版本化。状态转换由 Coordinator 单一所有，不允许 Tool
或 Document 直接修改 TaskRecord。

### 10.2 原子 JSON Store

第一版使用插件私有原子 JSON：

```text
<plugin-data>/
  settings-v1.json
  transfers-v1.json
  credentials/       # 与普通设置分离，具体形态由安全存储决定
  temp/
```

`transfers-v1.json` 只在任务创建、阶段变化、终态和节流进度点写入。写入采用同目录临时文件、flush、原子
替换和坏文件隔离。不得在每个数据块写入完整快照。

应用数据根：

- Windows：LocalApplicationData 下使用稳定插件目录；
- Linux 后续：XDG data/state/cache 分离；
- 不使用当前工作目录、插件安装目录或 Standalone 输出目录；
- 路径决策集中在 `IBaiduDiskDataPaths`。

### 10.3 崩溃恢复

Lifecycle 恢复时：

- `Running/Cancelling` 转为 `Interrupted`；
- `Queued` 保留但不自动开始，等待插件 Ready 后由政策决定；第一版要求用户显式恢复；
- `WaitingForAuthentication` 在重新登录后仍需用户确认恢复；
- 下载残留 `.part` 按第一版无续传政策清理；
- 上传 uploadid 不跨进程恢复；
- Completed/Failed 历史保留有界数量，默认 200 条，超出按完成时间淘汰。

## 11. 生命周期、线程与关闭

### 11.1 初始化

`BaiduDiskPluginLifecycle.InitializeAsync` 顺序：

1. 标记 Initializing；
2. 建立数据目录；
3. 读取和迁移版本化设置；
4. 初始化任务 Store 并执行中断恢复；
5. 尝试恢复凭据；
6. 初始化账号本地快照；
7. 启动 Coordinator 的空闲循环；
8. 标记 Ready；
9. 若存在凭据，在后台执行非阻塞账号/Token 验证。

初始化不得自动弹登录窗、自动上传、自动下载或递归扫描本地目录。

### 11.2 关闭

关闭顺序：

1. readiness 进入 Stopping；
2. 拒绝新任务提交；
3. 取消登录轮询和后台账号验证；
4. 请求 Coordinator 停止；
5. 等待活动 Flurl 请求观察取消；
6. Flush 最终任务快照；
7. 释放 Flurl Client cache 和文件句柄；
8. 标记 Stopped。

账号验证失败和 Coordinator 停止失败都不能阻止另一方收尾。多个异常应保留主要失败并写入脱敏诊断。

### 11.3 UI 线程

Application 和 Infrastructure 不依赖 Avalonia Dispatcher。Document/Tool 通过插件私有 `IUiDispatcher`
将账号/任务事件投影到 UI 线程，并在 Dispose 时成对退订。不得从网络回调直接修改
`ObservableCollection`。

## 12. Workbench Command 与 Workflow Action 边界

模板示例 `ApplyWorkbenchMessage` 和对应菜单贡献在 G0 删除。第一版不注册新的 Workbench Command，原因：

- 登录、路径导航、文件选择和上传下载都包含当前视图参数；
- 这些交互先作为 Document 局部命令更清晰；
- 尚未形成稳定的跨工作台用户意图；
- 默认占用全局菜单或快捷键没有收益。

上传和下载也不在第一版暴露为 Workflow Action。两者有本地文件和远端写入副作用，未来若开放，必须
单独定义 JSON schema、路径授权、风险标志、确认政策、调用者身份和取消/进度边界。

## 13. Standalone、测试与真实 Host 边界

### 13.1 Standalone

Standalone 应逐步改为最小贡献预览器，调用真实 `BaiduDiskPluginModule.Configure`，并提供：

- Preview `IPluginRegistration`；
- 每个 Document Scope 一份 `IDocumentLifetime`；
- Tool singleton；
- 文件/窗口交互 Preview adapter；
- 可选择的内存凭据和 Fake API 组合；
- 显式“真实联网开发模式”，默认关闭。

Standalone 不模拟 manifest、ALC、真实 Dock、Host lifecycle 或发布包加载。

### 13.2 自动测试层次

| 层 | 主要证明 |
| --- | --- |
| 纯单元测试 | 路径、状态机、分页、错误分类、冲突策略、Token 时间计算 |
| Flurl HttpTest | URL/query/form、响应 DTO、OAuth 轮询、errno、脱敏和单次重放 |
| Loopback HTTP | multipart Content-Length、流式下载、取消、慢响应、重定向和内存边界 |
| 文件系统集成 | 原子 JSON、坏文件隔离、`.part`、冲突和校验 |
| Headless Avalonia | Document 多实例、Tool singleton、登录/空/错误/进度视图 |
| Standalone | 真实 View、绑定、插件私有 DI 和交互闭环 |
| 正式 ZIP + Host | manifest、私有 Flurl、ALC、Dock、Scope、Lifecycle 和关闭排空 |
| 显式真实联网 | 真实账号授权、上传、列表可见、下载和 Hash 闭环 |

默认测试必须阻止外网。真实联网测试通过环境变量和显式分类启用，不使用个人根目录作为测试目标，不在
日志中输出凭据。

## 14. G0–G9 独立实施包

### G0：冻结协议、产品与依赖基线

目标：把实现前必须知道的事实写实，删除模板占位语义。

实施：

- 建立 `docs/baidu-open-api/` 七份协议文档；
- 固定官方文档 URL、核对日期和 SDK commit；
- 确认容量端点、RemoteRoot 权限、分片大小、Token 有效期和错误码；
- 决定 `document.main` 是否改为 `document.drive-browser`；
- 删除模板 Workbench Command、菜单贡献和示例消息；
- 在 `Directory.Packages.props` 增加 Flurl.Http `[4.0.2]`；
- Plugin 项目增加 PackageReference 和 `Flurl;Flurl.Http` 私有资产；
- 生成 lock file；私有依赖 ZIP 闭包验证延后到 G9；
- 在协议基线中记录已确认的方案 A、内部发行边界和禁止公开分发声明；
- 固定 AppKey/SecretKey 的首次配置入口、保护方式和删除语义。

门禁：

- Debug/Release locked restore 和零警告构建；
- 模板示例身份、文本和测试零残留；
- 不生成 ZIP；仅验证锁文件和项目私有资产声明，闭包验收延后到 G9；
- 所有未确认协议事实有明确阻断状态，不以 TODO 进入生产实现。

回滚：只移除新文档、Flurl 声明和模板清理，不改变 Host 或 SDK。

### G1：建立 Domain、Application 端口和 HTTP 基础设施

目标：在没有 UI 和真实网络的情况下固定内部边界。

实施：

- 建立账号、远端项、远端路径、传输请求、任务状态和错误分类模型；
- 定义 OAuth、账号、目录、上传、下载的窄 API 端口；
- 注册私有 `IFlurlClientCache` 和四类命名 Client；
- 实现 Token query 注入、请求构造和统一错误解析；
- 实现诊断 URL/正文脱敏；
- 实现手动时钟、延迟和随机抖动端口，避免测试真实等待；
- 不实现多步骤上传下载编排。

门禁：

- Application/Domain 项目命名空间不引用 Flurl；
- HttpTest 证明每个端点 method、path、query、body 和 content type；
- 四类错误响应与 HTTP 非 2xx 都映射稳定；
- Token、Secret、code、dlink 不出现在异常文本和测试诊断；
- Client 被复用且释放边界明确。

回滚：删除 Infrastructure/Http 和新增端口，不影响贡献注册。

### G2：完成应用配置、设备码授权和安全凭据

目标：形成可取消、可过期、可刷新、可安全退出的登录闭环。

实施：

- 实现应用配置验证和 SecretKey provider；
- 实现 DeviceCode、DeviceToken、RefreshToken adapter；
- 实现 `IBaiduCredentialStore`、session-only store 和 Windows 持久化保护；
- 实现账号状态机、single-flight refresh 和一次重放；
- 实现 LoginWindow/ViewModel 和浏览器打开适配器；
- 登录成功后获取用户信息与容量；
- 实现本地退出和凭据删除；
- 对安全存储不可用提供显式 session-only 选择。

门禁：

- pending、success、expired、denied、slow-down、timeout、cancel 全覆盖；
- 多个并发 API 认证失败只触发一次 refresh；
- refresh 轮换 Token 后原子替换；
- 损坏凭据失败关闭且不泄露明文；
- 登录窗口关闭后无迟到状态更新；
- 默认测试不打开真实浏览器、不访问网络。

回滚：保留 HTTP 基础设施，移除登录 UI 和凭据实现；插件回到未登录能力不可用状态。

### G3：建立插件 Lifecycle、Readiness 和本地状态

目标：让登录和后台组件拥有稳定的 Host 生命周期。

实施：

- 建立 `IBaiduDiskDataPaths`；
- 建立设置和任务原子 JSON Store；
- 建立 `BaiduDiskPluginReadiness`；
- 实现 Lifecycle 初始化、后台凭据验证和关闭排空；
- 注册账号会话、Client cache、Store 和 Lifecycle；
- 建立 UI dispatcher 窄端口；
- Standalone 提供对应 Preview 组合。

门禁：

- 初始化不访问网络即可 Ready；
- 有凭据时后台验证不阻塞 Host；
- 部分初始化失败执行补偿；
- Shutdown 可取消并等待验证/轮询；
- 坏设置和坏任务文件隔离后有稳定诊断；
- 数据路径不依赖工作目录和安装目录。

回滚：移除 Lifecycle 注册和本地 Store，不改 Host 生命周期协议。

### G4：交付网盘浏览 Document

目标：用户登录后能够稳定浏览远端目录。

实施：

- 将 `MainDocument/MainView` 迁移为 DriveBrowser Feature；
- 注册正式 Document Descriptor；
- 实现远端路径值对象、列表查询和 DTO 映射；
- 实现账号栏、容量、面包屑、上级、刷新、分页、排序和列表；
- 实现加载 generation 和取消；
- 支持多 Document 独立目录；
- 未登录时提供登录入口，不自动弹窗；
- 本阶段上传/下载按钮可以显示为禁用或隐藏。

门禁：

- 两个同类型 Document 状态隔离；
- 同一账号变化能同时更新两者账号投影；
- 迟到响应不能覆盖新目录；
- 路径编码、中文、空格、根目录和非法段覆盖；
- 1000 项列表不阻塞 UI；
- Headless UI 覆盖未配置、未登录、加载、空、成功、失败。

回滚：恢复模板 Document 仅用于开发，不保留双正式 Document ID。

### G5：建立传输任务 Store、Coordinator 和 Tool 骨架

目标：先固定任务事实和生命周期，再接真实上传下载。

实施：

- 实现 TaskRecord、状态转换和版本化序列化；
- 实现原子 Store、历史上限和中断恢复；
- 实现 Channel 唤醒和单上传/单下载 worker 骨架；
- 实现 Submission Service、取消和显式重试；
- 登记 TransferCenter Tool；
- 使用 Fake executor 完成进度、失败和恢复 UI；
- Tool Dispose 成对退订，但不停止 Coordinator。

门禁：

- Tool 隐藏/显示复用同一模型；
- Document 关闭不影响已经提交的任务；
- 重启恢复 Running 为 Interrupted；
- 非法状态转换失败关闭；
- 高频进度被节流，Store 不按 buffer 写入；
- Plugin shutdown 无悬挂 worker。

回滚：移除 Tool 和 Coordinator，保留账号/浏览能力。

### G6：交付文件上传闭环

目标：从 Document 选择本地文件，经过 Coordinator 上传并在当前目录可见。

实施：

- 实现文件选择适配器和 UploadSubmission；
- 实现本地文件检查、分片 MD5 和变化检测；
- 实现 precreate、multipart slice upload、create；
- 实现秒传和缺失分片；
- 实现冲突策略、进度、取消、错误映射和 reconcile；
- 上传成功发布最小目录变化事件；
- Document 当前目录匹配时刷新。

门禁：

- 0 字节、单分片、多分片、中文文件名和边界大小测试；
- multipart 有 Content-Length 且非 chunked；
- 大文件测试证明不整文件入内存；
- 中途修改本地文件失败关闭；
- 分片重试不改变 partseq/content；
- create 未知结果不会自动制造重复文件；
- 取消后 Stream、响应和文件句柄全部释放。

回滚：禁用上传 Submission，保留浏览和传输 Tool。

### G7：交付文件下载闭环

目标：从远端列表选择文件，经过 Coordinator 安全下载到用户目录。

实施：

- 实现下载目录选择和 DownloadSubmission；
- 实现 filemetas/dlink adapter；
- 实现规定 User-Agent、Token query 和安全重定向设置；
- 实现 ResponseHeadersRead 流式复制、节流进度和 `.part`；
- 实现长度/MD5 校验、原子发布和冲突策略；
- 实现取消、显式重试和打开所在目录；
- dlink 只在执行期内存中存在。

门禁：

- 响应在完整 body 到达前即可开始写入；
- 大文件内存有界；
- 过期 dlink 重试前重新获取；
- 取消/失败不会留下最终文件；
- 校验失败不发布最终文件；
- 本地已有文件默认不被覆盖；
- 日志、任务 Store 和异常不含 dlink。

回滚：禁用下载 Submission，保留浏览、上传和 Tool。

### G8：跨功能可靠性、安全和交互收口

目标：验证账号、浏览、上传和下载作为一个产品运行，而不是四组孤立功能。

实施：

- 统一用户可读错误和恢复动作；
- 处理传输期间 Token 刷新、退出、网络断开和 Host 关闭；
- 完成账号代际隔离，旧账号任务不能在新账号下继续；
- 完成磁盘空间预检、路径冲突和文件系统异常；
- 完成任务完成后的精准目录刷新；
- 完成可访问性、键盘导航、加载/空/错误/进度视觉状态；
- 完成 Standalone Fake/real-network 开关；
- 审核所有日志和异常脱敏。

门禁：

- 传输中 refresh 成功只重放允许重放的步骤；
- 退出/切换账号不会泄漏或错用旧 Token；
- Host 关闭能在门限内排空并保存稳定终态；
- 多 Document、隐藏 Tool、登录窗口同时存在时无交叉生命周期泄漏；
- 故障注入覆盖网络、磁盘、凭据、JSON 和 API errno；
- UI 测试无真实账号依赖。

回滚：按功能开关禁用 Submission 或真实网络入口，不回退凭据格式或注册协议。

### G9：正式 ZIP、真实 Host 和文档封板

目标：以发布形态证明插件，而不是以 Standalone 或源码引用宣告完成。

实施：

- Release locked restore、build、test、package；
- 检查 manifest、deps、Flurl 私有资产和共享程序集排除；
- 使用正式 ZIP 在真实 Host 独立 ALC 加载；
- 验证 Document Scope、Tool singleton、Lifecycle、Dock hide/restore；
- 在显式测试账号和独立远端测试目录执行登录→上传→列表→下载→Hash 闭环；
- 人工清理测试远端文件，不为自动清理偷加删除产品能力；
- 更新 README、开发说明、协议文档、测试说明和发布说明；
- 为 G0–G9 写实际 plan-history 记录。

门禁：

- Plugin、Standalone、Tests 零警告；
- 正式 ZIP 可重复生成且资产闭包确定；
- Host Default ALC 继续提供 SDK/Avalonia，插件私有 ALC 加载 Flurl；
- 无 Host ProjectReference、Host internal 类型或绝对开发机路径；
- 真实闭环文件 Hash 一致；
- 所有敏感值在终端、测试输出、Host 诊断和计划记录中均已脱敏；
- 当前 `publishable` 状态和 Linux/公开分发边界被明确记录。

回滚：撤下候选 ZIP，保留源码和 plan-history 证据；公开版本不可覆盖同版本制品。

## 15. 执行与合并纪律

1. 严格按 G0→G9 执行；后续 G 不得用临时代码绕过前一 G 的失败门禁；
2. 每个 G 独立提交，提交只包含本 G 的生产、测试和文档；
3. 不在同一提交中修改 Host SDK、BiliDownloader 或其他插件；
4. Flurl、凭据格式、Task schema 和稳定 ID 变化必须在对应 G 记录兼容影响；
5. 不为追求绿色测试跳过真实 ZIP、ALC 或 Host 验收；
6. 默认测试不访问外网，真实联网只能通过明确命令和凭据环境启用；
7. 计划中的类型名可因实现证据调整，但职责、所有权和依赖方向不得退化；
8. 若官方 API 与本计划矩阵冲突，先更新 G0 协议事实和本文，再改实现；
9. 不提交 AppKey、SecretKey、Token、dlink、真实用户名或真实远端路径；
10. 每个 G 记录回滚路径、实际测试命令、测试数量、制品 SHA-256 和未完成项。

## 16. 最终验收矩阵

### 16.1 架构与生命周期

- [x] 一个正式网盘 Document、一个传输 Tool、一个 Lifecycle；
- [x] Document scoped、Tool/Lifecycle/Coordinator singleton；
- [x] View/Document/Tool 不引用 Flurl 类型；
- [x] Document 关闭不取消插件级传输；
- [x] Tool Hide 不停止后台任务；
- [x] Host 关闭取消并等待所有后台操作。

### 16.2 OAuth 与安全

- [x] 设备码登录、超时、取消、拒绝和成功全部可区分；
- [x] Token 自动刷新 single-flight 且最多重放一次；
- [x] 登录恢复不阻塞 Host 启动；
- [x] 安全存储不可用时显式使用 session-only；
- [x] SecretKey/Token/code/dlink 不进入日志、异常和普通设置；
- [x] 本地退出删除持久化凭据并使远端 UI 失效。

### 16.3 文件浏览

- [x] 根目录、子目录、上级、面包屑、刷新、排序和分页正确；
- [x] 中文、空格和特殊字符正确编码；
- [x] 多 Document 状态隔离；
- [x] 迟到响应不覆盖新目录；
- [x] 未登录、空目录、网络失败和权限失败有稳定 UI。

### 16.4 上传

- [x] precreate→slice→create 请求符合协议；
- [x] 秒传和缺失分片处理正确；
- [x] 大文件内存有界，multipart 非 chunked；
- [x] 本地文件变化、空间不足、冲突、取消和失败可诊断；
- [x] create 未知结果有 reconcile，不盲重试；
- [x] 成功后当前目录精准刷新。

### 16.5 下载

- [x] 每次执行重新获取 dlink；
- [x] 使用规定 User-Agent 和流式响应；
- [x] `.part`、长度/MD5 校验和原子发布正确；
- [x] 默认不覆盖本地文件；
- [x] 取消、失败和校验错误不产生伪成功最终文件；
- [x] dlink 不持久化、不记录。

### 16.6 任务与恢复

- [x] 状态转换唯一、版本化且可测试；
- [x] 原子 JSON 不产生半写文件；
- [x] 崩溃后 Running 恢复为 Interrupted；
- [x] 高频进度节流；
- [x] 历史有界；
- [x] 旧账号任务不能在新账号下执行。

### 16.7 依赖与发布

- [x] Flurl.Http `[4.0.2]` 与锁文件一致；
- [ ] ZIP 包含 Flurl.dll 和 Flurl.Http.dll；
- [ ] ZIP 不重复打包 Host 共享程序集；
- [ ] Standalone 不进入正式 ZIP；
- [ ] 正式 ZIP 在真实 Host 独立 ALC 加载；
- [ ] manifest、SDK 区间、RID 和稳定 ID 与计划一致。

## 17. 明确延后

- Linux 正式 RID、Secret Service、安全存储兼容矩阵；
- 公网 OAuth Broker 和公共发行；
- 多账号；
- 文件夹递归上传/下载；
- Range 下载续传和跨进程上传续传；
- 并行分片和全局带宽限制；
- 搜索、文件管理、分享、回收站和同步；
- 缩略图、媒体预览和缓存；
- Workbench Command、Workflow Action 和 AI 暴露；
- SQLite 任务数据库；
- 自动远端测试清理和删除能力。

延后项不能以隐藏开关、未测试 public API 或临时入口预埋进第一阶段。

## 18. 最终签署清单

全部满足后才能把“百度网盘基础能力”标记为完成：

1. [x] G0 协议事实已按实施日期重新核对；
2. [x] 登录、刷新、退出和凭据安全闭环完成；
3. [x] 文件浏览 Document 完成且多实例隔离；
4. [x] 传输 Tool 为 singleton，隐藏不影响任务；
5. [ ] 文件上传和下载均通过真实 HTTP 链路；
6. [x] 传输取消、重试、故障和崩溃恢复符合状态机；
7. [ ] Flurl 只存在于 Infrastructure，并作为插件私有依赖正确打包；
8. [x] 无 Token、Secret、code、dlink 或个人路径泄露；
9. [x] 默认自动测试完全离线；
10. [ ] 真实账号闭环在独立测试目录通过且 Hash 一致；
11. [ ] 正式 ZIP 在真实 Host 的 Document/Tool/Lifecycle/ALC 链通过；
12. [x] Standalone 只作为预览，不冒充 Host 验收；
13. [x] Plugin SDK、manifest、Document envelope 和 layout 没有被扩张；
14. [x] G0–G8 都有实际 plan-history、测试命令、制品和回滚记录；
15. [x] Windows x64、Linux、公开分发和 publishable 状态均被如实声明。

任一项未完成时，插件只能保持开发或候选状态。不得通过保存明文 Token、把 SecretKey 打进公开 DLL、
让 ViewModel 直接调用 Flurl、把任务绑到 Tool 可见性、跳过正式 ZIP/Host 验收或降低测试门槛来宣称完成。
