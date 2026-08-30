# BaiduDiskPlugin V2 开放 API 修正与能力扩展计划

> 计划状态：G10–G18 实验性集成已完成；交互仍可修改，最终封板待后续独立执行；始终 `publishable=false`
> 基线日期：2026-08-30
> 前置基线：G0–G8 与 V1-A–V1-F 已完成；G9 按产品决定永久跳过
> 实施原则：先修正现有协议、安全与作用域问题，再补齐基础文件管理能力，最后评审付费和专项能力
> 外部事实源：百度网盘开放平台当前文档中心与 `baidu-netdisk/mcp` 官方仓库

| V2 实施包 | 状态 | 目标 | 完成后记录 |
| --- | --- | --- | --- |
| G10 | 已完成 | 重新冻结协议、权限、配额与产品边界 | `docs/plan-history/baidu-netdisk/g10-v2-protocol-and-safety-baseline.md` |
| G11 | 已完成 | 修正 RemoteRoot、路径作用域与上传冲突策略 | `docs/plan-history/baidu-netdisk/g11-v2-root-scope-and-conflict-policy.md` |
| G12 | 已完成 | 补齐上传路由、大文件分片与下载断点续传 | `docs/plan-history/baidu-netdisk/g12-v2-transfer-protocol-completion.md` |
| G13 | 已完成 | 新建文件夹及复制、移动、重命名、删除 | `docs/plan-history/baidu-netdisk/g13-v2-file-management.md` |
| G14 | 已完成 | 文件详情、缩略图、分类视图与账号信息补全 | `docs/plan-history/baidu-netdisk/g14-v2-metadata-and-category-views.md` |
| G15 | 已完成 | 关键词搜索、递归列表与受控增量索引 | `docs/plan-history/baidu-netdisk/g15-v2-search-and-recursive-index.md` |
| G16 | 已完成 | 语义搜索能力探测与条件接入 | `docs/plan-history/baidu-netdisk/g16-v2-semantic-search.md` |
| G17 | 已完成 | 分享、最近、媒体、图片、特权与 AI 能力决策 | `docs/plan-history/baidu-netdisk/g17-v2-gated-capability-decision.md` |
| G18 | 已完成 | V2 UI、Standalone、测试、文档与实验性集成 | `docs/plan-history/baidu-netdisk/g18-v2-experimental-integration.md` |

本文是 G0–G8 基础能力与 V1 交互改造之后的 V2 总计划。V2 不推翻已完成的账号会话、Document、
Transfer Center、Coordinator、持久化与离线测试架构，而是在现有所有权边界上完成两件事：

1. 修正当前实现与官方协议、原产品决策之间已经确认的偏差；
2. 把“只能浏览和传输”的插件扩展为作用域明确、可搜索、可管理文件的桌面网盘插件。

每个 G 包完成后，必须把实际修改、测试结果、协议核对日期、偏差、遗留风险和回滚方式写入对应的
`docs/plan-history/baidu-netdisk/` 记录。本文只定义目标与门禁，不预填任何完成结论。

## 1. V2 目标与固定顺序

V2 的用户闭环为：

```text
恢复账号与应用 RemoteRoot
        ↓
验证所有远端路径均位于授权作用域
        ↓
稳定浏览、上传、断点下载
        ↓
新建文件夹、重命名、复制、移动、删除
        ↓
查看详情、缩略图和分类文件
        ↓
关键词搜索、递归查询
        ↓
按权限探测结果决定是否显示语义搜索或专项能力
```

V2 固定按以下顺序实施：

1. G10–G12 为修正阶段，在这些包完成前不得开始文件管理 UI；
2. G13–G15 为基础能力补齐阶段，只使用已确认、与当前桌面文件管理场景直接相关的公开 API；
3. G16 为条件能力，不得在没有权限探测、错误降级和配额证据时默认启用语义搜索；
4. G17 只形成商务与产品决策，未获得企业认证、购买或白名单前不得编写伪实现；
5. G18 负责统一 UI、Standalone、测试和文档的实验性集成，不做最终封板；最终交互确认与封板由后续独立任务完成。

## 2. 当前能力基线

### 2.1 已接入的开放平台能力

当前代码已经形成以下实际能力：

| 能力 | 当前实现 | V2 判断 |
| --- | --- | --- |
| OAuth | 设备码申请、轮询、Token 交换、Refresh Token、退出 | 保留设备码作为桌面首选，不为 V2 改成授权码模式 |
| 账号 | 用户 ID、名称、会员类型 | 可补头像与更完整容量信息 |
| 容量 | total、used | 可补 free、容量到期提示 |
| 目录列表 | `file?method=list`，分页、名称/时间/大小排序 | 保留，修正根目录与作用域 |
| 上传 | precreate → slice upload → create、秒传、MD5、create 结果核对 | 修正上传域名、分片规格与冲突策略 |
| 下载 | filemetas → dlink、显式重定向、长度和 MD5 校验、原子发布 | 增加 Range 与可恢复部分文件 |
| 传输中心 | 排队、运行、取消、失败、重试、历史清理 | 扩展断点事实，不改变全局所有权 |
| 浏览交互 | 面包屑、上级、后退、刷新、排序、分页、上传、下载、复制路径 | 增加文件管理、详情、分类与搜索入口 |

### 2.2 当前尚未接入的基础能力

| 能力 | 官方接口或能力 | V2 落点 |
| --- | --- | --- |
| 创建文件夹 | `POST /rest/2.0/xpan/file?method=create`，`isdir=1` | G13 |
| 文件管理 | `method=filemanager`，opera 为 copy/move/rename/delete | G13 |
| 批量文件详情 | `method=filemetas`，支持多个 fsid | G14 |
| 缩略图与媒体元数据 | filemetas 的 thumb/extra/needmedia/detail | G14 |
| 分类文件列表 | `method=categorylist` | G14 |
| 分类文件总数 | `GET /api/categoryinfo` | G14 |
| 关键词搜索 | `method=search` | G15 |
| 递归文件列表 | `method=listall`，cursor、ctime、mtime | G15 |
| 语义搜索 | `POST /xpan/unisearch` | G16，条件启用 |
| 下载断点续传 | dlink 请求携带 `Range` | G12 |
| 上传域名发现 | `method=locateupload` | G12 |

### 2.3 V2 外部事实源矩阵

实施时按以下优先级核对，不使用非官方博客替代协议事实：

| 优先级 | 来源 | V2 用途 |
| --- | --- | --- |
| 1 | `https://pan.baidu.com/union/doc/` | 接口参数、目录限制、会员规格、频控、权限、计费和错误码 |
| 2 | `https://openapi.baidu.com` | OAuth 设备码、Token 与 Refresh Token |
| 3 | `https://github.com/baidu-netdisk/mcp` | 交叉核对当前官方能力清单、语义搜索和企业开发者边界 |
| 4 | 官方 SDK 固定提交 | 交叉核对请求形状、重定向、分页和 DTO，不作为运行时依赖 |
| 5 | 本插件离线契约测试 | 固化已经人工确认的协议，不反向发明官方行为 |

G10 必须把实际页面标题、完整 URL、最后核对日期和官方仓库 commit SHA 写入
`docs/baidu-open-api/source-baseline.md`。若页面、SDK 与 MCP 描述冲突，以当前基础 REST 文档和应用实际
权限响应为准，并把冲突记录为阻断项，不在代码中猜测。

## 3. 已确认问题与修正结论

### 3.1 RemoteRoot 已配置但未成为浏览根

账号快照包含 `AccountSessionSnapshot.Settings.RemoteRoot`，登录窗口也要求用户填写实际授权根目录，
但当前 `BaiduDriveDocument` 初始化为 `/`，账号变化时只投影 `Account`，未使用 Settings 设置
`CurrentPath`。结果是：

- 登录配置与实际目录请求不一致；
- 用户可能导航到应用不可管理的路径；
- 上传目标可能落在 `/apps/{appname}` 之外并收到权限错误；
- 后续 filemanager、listall 等仅限应用目录的接口无法建立统一作用域保证。

V2 固定结论：

1. `AccountSessionSnapshot.Settings.RemoteRoot` 是应用可见根目录的唯一配置事实；
2. 登录成功、账号恢复和配置替换后，Document 从 RemoteRoot 加载；
3. 面包屑显示可以称为“应用根目录”，但内部保留完整绝对路径；
4. 上级、后退、搜索结果跳转、上传和文件管理均不得越过 RemoteRoot；
5. RemoteRoot 改变时清空旧列表、选择、历史和未提交的页面操作；
6. `/` 只有在平台实际授予且用户明确配置时才可作为作用域，不再作为无条件默认业务根。

### 3.2 上传冲突策略与原产品决策不一致

当前 precreate/create 固定传 `rtype=3`。现行官方文档定义 `rtype=3` 为覆盖，而 G0 产品基线要求默认
采用服务端自动重命名。若不修正，用户在没有覆盖确认的情况下上传同名文件，可能替换远端文件。

V2 固定结论：

- 默认上传使用“冲突时自动重命名”，按 G10 核对后的当前官方值实施；
- 覆盖属于显式危险操作，必须由 UI 二次确认，并把目标路径、远端文件信息和影响范围展示给用户；
- precreate 与 create 必须使用同一个冲突策略；
- 不允许 HTTP Adapter 自行写死业务策略；
- 上传任务保存提交时的策略，执行期间不读取变化中的 UI 状态；
- 自动重命名成功后必须使用服务端实际返回路径更新完成信息和目录事件，不能假设目标路径未变化。

### 3.3 上传域名被固定

当前分片上传直接使用固定的 `d.pcs.baidu.com` Client。官方文档要求通过 locateupload 获取可用上传域名。

V2 固定结论：

- 每次上传会话在 precreate 后按当前协议调用 locateupload；
- 只接受 HTTPS 和官方文档允许的主机结果；
- 返回空列表、非 HTTPS、非法 URI 或不允许的主机时安全失败；
- 上传域名仅在短期上传会话内缓存，不永久写入设置；
- HTTP Client 复用仍由插件私有 Client 工厂负责，不为每个分片创建新 HttpClient。

### 3.4 固定 4 MiB 分片未覆盖会员大文件规格

当前上传器固定使用 4 MiB 分片。现行文档显示普通用户、会员和超级会员的分片及单文件上限不同，且
分片数量不得超过 1024。固定 4 MiB 会使会员 10 GB、超级会员 20 GB 能力无法使用。

V2 固定结论：

1. G10 重新确认 vip_type 与分片规格映射；
2. 上传提交前根据账号事实、文件大小、单文件上限和最大分片数形成不可变 `UploadPlan`；
3. 普通账号保持 4 MiB；会员可按文档上限选择 16 MiB；超级会员可按文档上限选择 32 MiB；
4. 无法确认会员类型时采用普通账号限制，不乐观扩大；
5. 超限在读取文件和计算 MD5 前失败，并给出可理解提示；
6. 测试不得实际分配 10 GB/20 GB 文件，使用稀疏文件事实或可控流验证边界。

### 3.5 下载未使用平台的 Range 能力

当前下载每次创建新的 `.part`，失败、取消和退出都会删除，重试只能从零开始。官方 dlink 支持 Range，
但 dlink 有有效期且远端文件可能变化，不能简单从旧 URL 继续。

V2 固定结论：

- 重试时重新调用 filemetas 获取新 dlink；
- 只有 fsid、size、可用 MD5、账号和任务代际仍匹配时才允许续传；
- 根据可信 `.part` 长度发送 `Range: bytes={length}-`；
- 收到合法 206 且 Content-Range 起点匹配时追加；
- 服务端返回 200、范围不匹配或远端事实变化时，安全地重新开始；
- 完成后仍执行总长度和完整 MD5 校验，再原子发布；
- 取消与可重试失败默认保留受任务管理的部分文件；移除任务或明确“清理部分文件”时才删除；
- dlink、Token 和重定向地址仍不得进入任务 JSON、日志或错误展示。

### 3.6 文件详情消费不足

当前 filemetas 每次只查询一个 fsid，并只映射 size、md5、dlink。官方返回的文件名、分类、创建时间、
修改时间、缩略图、图片信息、媒体时长和尺寸尚未进入产品。

V2 固定结论：

- 下载元信息端口继续保持最小职责；
- 另建文件详情查询端口和不可变 `RemoteItemDetails`，不把所有字段塞入列表行；
- 批量上限、可选参数和 URL 有效期必须在 G10 按当前文档冻结；
- 缩略图和详情失败不影响基本目录浏览；
- 缩略图 URL、图片位置等可能敏感字段不得默认写日志。

## 4. 产品范围

### 4.1 V2 必须完成

- RemoteRoot 真正成为浏览和操作根；
- 安全的上传冲突策略；
- locateupload 与账号规格匹配的大文件分片；
- 下载断点续传；
- 创建文件夹；
- 文件复制、移动、重命名和删除；
- 文件详情、缩略图和分类视图；
- 关键词搜索；
- 递归文件列表和受控的会话级增量索引；
- 与以上能力对应的离线协议、状态、UI、并发和持久化测试。

### 4.2 V2 条件完成

以下能力只有在 G10/G16 探测到正式权限、配额和稳定错误语义时才启用：

- 语义搜索；
- 内容摘要、文档内容、音视频文稿等派生结果展示；
- 需要额外预处理或索引服务的内容搜索。

条件不满足时，G16 可以以“已完成探测与安全降级、功能保持关闭”结束，不能伪造本地语义搜索替代官方能力。

### 4.3 V2 不直接实现

以下能力虽出现在当前开放平台，但属于企业、付费、商务合作、硬件或独立产品线，G17 只做决策：

- 文件分享新服务：创建链接、提取码验证、分享详情、转存、分享下载、音视频流和外链回调；
- 最近服务：最近记录查询和上报；
- 播单与媒体点播；
- 定制化图片相册和智能图片标签；
- 文件云解压、文档处理和音频转文稿；
- 智能 PPT、人像美化、文档扫描、离线音视频转写、AI 纪要和 AI 视频笔记；
- 群组服务、设备管理、专属空间与 NAS；
- 智能小程序、Android/iOS SDK 和 Agent/GenFlow 产品线。

上述能力未获得批准前不得：

- 在正式 UI 中放置永远失败的入口；
- 用网页抓取、私有接口或模拟数据冒充开放 API；
- 在代码中预埋生产密钥、测试 Access Token 或付费服务固定 AppId；
- 把“文档页面存在”等同于当前应用已获得调用权限。

### 4.4 继续保持的非目标

- 双向同步盘、资源管理器挂载或虚拟文件系统；
- 多账号同时在线和账号间传输；
- 文件夹递归上传、文件夹递归下载；
- 上传分片跨进程恢复和并行分片上传，除非 G12 证明它是大文件正确性的必要条件；
- 公网 OAuth Broker、公共发行和不受信任用户分发；
- Host SDK、manifest schema、Document envelope 或 layout schema 变更；
- G9 已永久跳过的 ZIP、真实 Host、ALC、真实账号和发布验收。

## 5. 目标架构与端口边界

### 5.1 依赖方向保持不变

```text
Drive Document / Search UI / Transfer Tool
                    ↓
          Application commands + ports
                    ↓
  account / path scope / file operations / transfer plans
                    ↓
        Infrastructure HTTP and local file adapters
```

Flurl DTO、请求对象、errno 和 dlink 不得进入 Document 或 Tool。Document 只提交用户意图并观察不可变结果。

### 5.2 计划增加或扩展的窄端口

具体命名可在实施时调整，但职责不得合并成一个大型 `BaiduDiskService`：

| 端口 | 负责 | 不负责 |
| --- | --- | --- |
| `IRemotePathScope` | 规范化路径、判断是否位于 RemoteRoot、生成显示面包屑 | HTTP、账号登录、显示对话框 |
| `IBaiduFileManagementApi` | create directory、copy/move/rename/delete | 用户确认、选择目标目录 |
| `IRemoteFileCommandService` | 作用域、冲突、账号、事件与错误编排 | 拼 URL、操作 Avalonia 控件 |
| `IBaiduFileDetailsApi` | 批量 filemetas 和详情映射 | 下载文件、缓存 ViewModel |
| `IBaiduFileSearchApi` | keyword、listall、category 查询 | 本地 UI 筛选状态 |
| `IUploadRouteApi` | locateupload 和上传主机验证 | 计算 MD5、读取本地文件 |
| `IUploadPlanFactory` | 会员规格、分片大小、数量和上限 | 网络请求 |
| `IPartialDownloadStore` | 部分文件路径和可恢复事实 | dlink、Token、UI 通知 |
| `IBaiduCapabilityProbe` | 可选能力和配额的可缓存探测 | 自动购买、绕过权限 |

### 5.3 远端事实模型

继续保留轻量 `RemoteItem` 用于目录列表；新增详情模型时至少区分：

- 稳定身份：fsid、path、isdir；
- 列表事实：name、size、mtime、md5；
- 可选详情：category、ctime、local times、dimensions、duration、thumbs、media/image extra；
- 短期能力：dlink、缩略图 URL 和派生内容有效性。

dlink 不进入通用详情缓存。缩略图缓存若落盘，必须使用插件私有缓存目录、限制体积并可整体清除。

## 6. 文件管理行为设计

### 6.1 新建文件夹

- 入口位于当前目录工具栏和空目录状态；
- 文件夹名称只接受单个路径段，不允许 `/`、`\`、`.`、`..`；
- 目标路径必须位于 RemoteRoot；
- 默认冲突策略不覆盖已有对象；
- 成功后发布当前目录变化并刷新；
- 请求结果未知时先列表核对，不盲目重复 create。

### 6.2 重命名

- 文件和文件夹均可重命名；
- UI 显示当前名称和新名称，禁止空名称、路径分隔符与非法段；
- 重命名前后路径都必须在 RemoteRoot；
- 默认冲突为 fail；用户选择“保留两者”时才使用 newcopy 类策略；
- 成功后更新选择、详情缓存、搜索缓存和目录事件。

### 6.3 复制与移动

- 目标选择器只能浏览 RemoteRoot 内目录；
- 复制允许原目录和目标目录相同，但必须选择明确冲突策略；
- 移动不得把目录移动到自身或子目录；
- Application 层接受批量模型，V2 UI 至少完成单选操作，并在 G18 决定是否开放多选；
- 首版优先使用可确定结果的同步模式；若官方强制异步，必须新增 taskid 查询和可见状态，不能把收到 taskid 当作完成。

### 6.4 删除

- 删除属于高风险操作，必须二次确认；
- 确认区域显示名称、类型、数量和完整作用域内路径；
- 删除文件夹时明确说明会影响其内部内容；
- 请求发送前重新验证账号、代际、RemoteRoot 和当前 fsid/path 事实；
- 成功后清理选择、详情与搜索缓存并刷新父目录；
- V2 不承诺回收站恢复，除非 G10 找到当前公开且已授权的恢复接口。

### 6.5 批量与异步结果

- API 端口从一开始接受只读操作集合，避免未来重写协议层；
- UI 批量操作必须具有影响数量、作用域和冲突策略确认；
- 每个条目的 errno 单独映射，部分成功不得报告为全部成功；
- taskid 只表示异步任务已接受，不表示文件操作完成；
- 没有可靠 task query 时使用同步模式或把功能限制在已证明的规模，不轮询私有接口。

## 7. 详情、分类与搜索设计

### 7.1 文件详情

详情面板按需加载，不因选择变化阻塞目录列表。至少展示：

- 名称、完整应用内路径、类型、大小；
- 服务端创建时间和修改时间；
- 可用时显示 MD5、图片尺寸、媒体时长；
- 图片缩略图；
- 文件夹不请求 dlink；
- 下载按钮继续走正式下载提交服务，不直接消费详情中的 URL。

快速连续切换选择时取消旧详情请求，并用 generation 丢弃迟到结果。

### 7.2 分类视图

V2 分类至少覆盖：全部、图片、视频、音频、文档、应用、其他和种子。分类 API 支持的扩展名过滤作为
高级筛选，不为每个扩展名单独建立页面。

分类视图规则：

- 默认作用域仍是 RemoteRoot；
- 分类计数失败不阻止进入普通目录；
- 列表与普通目录共用 RemoteItem/详情/下载命令；
- 分类结果不伪装成真实目录层级，面包屑与“打开所在目录”语义分开；
- 缩略图使用异步、受限并发加载。

### 7.3 关键词搜索

- 默认搜索 RemoteRoot，可选择当前目录；
- 支持递归开关和文件分类条件；
- 关键字为空不发送请求；
- 输入采用显式搜索或短 debounce，旧请求必须取消；
- 搜索结果支持打开所在目录、下载、详情和文件管理；
- 对不存在、无权限、频控和 Token 失效显示不同恢复建议。

### 7.4 递归列表与增量索引

`listall` 用于跨目录视图、缓存和后续搜索辅助，不替代实时目录列表：

- 使用服务端 cursor，不用 `start += limit` 猜测；
- limit 不超过 G10 冻结的官方上限；
- 遵守官方频控建议，默认不超过每分钟 8 次；
- ctime/mtime 只作为候选增量条件，删除检测必须有独立策略；
- 索引属于账号 + RemoteRoot + generation，不得跨账号复用；
- 退出登录、RemoteRoot 改变或账号代际变化时立即失效；
- V2 首版允许仅会话内存缓存；若落盘，必须另行定义 schema、容量上限和隐私清理。

### 7.5 语义搜索

G16 先探测再决定 UI：

1. 核对 `/xpan/unisearch` 当前 host、method、scene、参数和错误码；
2. 确认应用是否需要企业认证、白名单、内容预处理或额外配额；
3. 定义 capability 状态：Unknown、Available、Unavailable、QuotaLimited、PermissionRequired；
4. Available 时才显示入口；
5. 不可用时保留关键词搜索，不用客户端猜测替代服务端语义结果；
6. content、abstract、thumbnail 等派生内容按敏感用户数据处理。

## 8. 权限、配额与产品发布边界

当前开放平台的正式注册调用面向企业开发者。未提交或未通过上线审核的应用可能只允许有限测试用户和低频调用；
通过审核后的接口仍可能按白名单逐项分配。G10 必须记录当前账号与应用的实际状态：

| 事实 | 必须记录 |
| --- | --- |
| 开发者类型 | 企业认证状态、认证主体，不记录不必要证件信息 |
| 应用审核 | 未提交、试运行、已通过或被拒绝 |
| 用户上限 | 当前测试用户上限和触发错误码 |
| 接口频控 | 普通列表、listall、search、filemanager、filemetas 的当前限制 |
| 上传权限 | 是否已开通、允许目录、普通/VIP/SVIP 上限 |
| 可选能力 | 语义搜索、分享、媒体等是否实际获得权限 |
| 付费能力 | 服务名称、购买状态、合同或商务结论，不记录密钥 |

Capability 不得由“菜单是否显示”推导；必须由配置、服务端探测和明确产品开关共同决定。

## 9. G10–G18 实施包

### G10：V2 协议、权限与安全基线

目标：在改代码前重新确认 2026-08-30 之后的官方事实，并用测试冻结危险偏差。

实施：

- 更新 `docs/baidu-open-api/` 中账号、列表、上传、下载和错误基线；
- 新增 filemanager、create directory、filemetas details、category、search、listall、semantic search 文档；
- 记录官方页面标题、URL、核对日期、请求结构、目录限制、频控和错误码；
- 确认 rtype、ondup、async、vip_type、分片规格、最大分片数和 filemetas 批量上限；
- 确认正式应用认证、审核、测试用户、配额和专项权限；
- 新增失败测试，证明 RemoteRoot 未使用、rtype=3 覆盖、固定上传域名、无 Range 和单 fsid 详情缺口；
- 建立 V2 capability matrix，不把付费能力标记为默认可用。

门禁：协议事实均有当前官方依据；不依赖搜索摘要或过期博客；测试能够描述旧实现缺口且保持离线。

回滚：只撤销 V2 协议文档和待实现测试，不修改用户设置、凭据或任务数据。

### G11：RemoteRoot、路径作用域与冲突策略

目标：所有浏览和写操作都遵守应用授权根，默认上传不覆盖远端同名文件。

实施：

- 引入集中路径作用域策略；
- 登录、恢复和配置替换后从 RemoteRoot 加载；
- 限制面包屑、上级、后退和外部导航不越界；
- 上传提交前验证目标位于 RemoteRoot；
- 将上传 rtype 从 HTTP 写死值提升为明确业务策略；
- 默认自动重命名，覆盖必须确认；
- 使用服务端实际返回路径完成任务和目录事件；
- 修正相关教程、错误恢复文案和测试。

门禁：路径编码、中文路径、相似前缀、`..`、根目录切换、账号恢复和冲突策略均有测试；未确认覆盖不得发送覆盖请求。

回滚：隐藏覆盖入口并恢复只读浏览；不得回退到无作用域校验的上传。

### G12：传输协议补齐

目标：上传遵循当前路由和账号规格，下载可以安全断点恢复。

实施：

- 增加 locateupload Adapter 和 HTTPS/主机校验；
- 按账号会员类型与文件大小生成 UploadPlan；
- 支持 4/16/32 MiB 计划及 1024 分片边界；
- 在提交前拒绝账号不支持的超大文件；
- 扩展下载请求支持 Range 和 Content-Range 校验；
- 定义部分文件事实、保留、恢复、失效和清理规则；
- dlink 过期时重新取得链接；
- 保留完整长度、MD5 和原子发布；
- 升级任务 schema 时提供向后兼容读取和迁移测试。

门禁：上传路由异常、分片边界、会员降级、206、200 回退、416、远端变化、取消、重试和旧任务恢复均有离线覆盖。

回滚：可关闭续传并回到安全从零下载；上传不得回到不受验证的动态主机或错误覆盖策略。

### G13：基础文件管理

目标：把浏览器升级为可完成日常管理的应用目录文件管理器。

实施：

- 新建文件夹；
- 重命名文件和文件夹；
- 复制与移动到 RemoteRoot 内目录；
- 删除文件和文件夹；
- 统一冲突策略、确认、部分失败和目录事件；
- 目标目录选择器复用正式列表服务但保持独立 Document 状态；
- API 契约接受批量操作，UI 至少完成单选闭环；
- 删除、覆盖、移动文件夹等危险操作二次确认。

门禁：所有源与目标路径二次校验；未知结果不盲重放；每项 errno 正确显示；操作后列表、选择和缓存一致。

回滚：按删除 → 移动 → 复制 → 重命名 → 新建文件夹顺序隐藏入口，底层兼容端口可保留。

### G14：详情、缩略图、分类与账号补全

目标：让用户在下载前理解文件内容和类型，并快速进入常用分类。

实施：

- 批量和单项 filemetas 详情；
- 图片缩略图、尺寸、媒体时长与时间字段；
- 图片、视频、音频、文档、应用、其他、种子分类列表；
- 分类计数与扩展名筛选；
- 用户头像、free 和容量到期提示；
- 详情 generation、取消和缩略图受限并发；
- 详情失败与目录浏览状态分离。

门禁：快速切换选择不显示迟到详情；失效缩略图不阻塞页面；目录和文件详情参数不同；账号退出清除派生内容。

回滚：先关闭缩略图和分类入口，保留基本列表与下载，不迁移远端数据。

### G15：关键词搜索与递归索引

目标：在 RemoteRoot 内可靠查找文件，并建立受频控约束的跨目录事实源。

实施：

- 关键词搜索、分类条件、当前目录/应用根和递归开关；
- 搜索结果打开所在目录、详情、下载和文件管理；
- listall cursor 分页、ctime/mtime 条件与频控；
- 账号/RemoteRoot/generation 绑定的会话索引；
- 搜索与目录变化事件的一致性失效；
- 查询取消、debounce、分页与错误恢复。

门禁：关键词编码、空查询、快速输入、频控、分页、搜索结果越界和账号切换均有测试；listall 默认不超过官方建议频率。

回滚：关闭递归索引后仍可直接使用服务端关键词搜索；关闭搜索不影响目录列表。

### G16：语义搜索条件接入

目标：只在当前应用实际获权时提供语义搜索。

实施：

- 固定 unisearch 当前协议；
- 增加 capability probe 和短期缓存；
- 定义权限、配额、预处理未完成和普通无结果的区别；
- Available 时提供独立语义搜索模式；
- 显示结果的命中内容、摘要和来源时进行长度限制与脱敏；
- 不可用时隐藏入口并保留关键词搜索。

门禁：无权限、限额、无预处理、空结果和成功响应均有契约测试；未获权环境不会持续重试或污染错误日志。

回滚：关闭 capability 开关即可完整移除语义搜索入口，关键词搜索不受影响。

### G17：付费与专项能力决策

目标：明确哪些开放平台能力进入未来版本，避免 V2 盲目扩大范围。

实施：

- 分别评审分享、最近、播单、媒体、图片、云解压、文档、转写、AI、群组、设备和 NAS；
- 对每项记录产品场景、开发者资格、购买方式、接口权限、用户数据、计费、回调、运维和退出成本；
- 给出“拒绝、延后、单独立项、进入 V2.x”四种结论之一；
- 分享与外链能力单独完成隐私、滥用、有效期、提取码和回调威胁分析；
- 不创建生产端口、菜单或测试密钥。

门禁：每项有明确证据和产品结论；没有“以后可能用”但无所有者的半成品代码。

回滚：删除决策草案不影响 V2 基础能力；已经签署的商务或隐私事项按独立流程处理。

### G18：V2 实验性集成

目标：统一文件管理、搜索、详情和传输体验，形成可继续实验和修改交互的 V2 开发基线；本 G 不宣告最终封板。

实施：

- 重排 Document 工具栏、上下文菜单、详情区、分类区和搜索状态；
- 统一危险操作确认、成功通知、部分失败和恢复建议；
- Standalone 离线展示目录、详情、分类、搜索、文件管理确认和断点任务；
- 补齐 Headless UI、契约、Application、状态机、持久化、并发和安全测试；
- 更新 README、登录教程、API 基线、测试说明和 plan-history；
- 审计 Token、SecretKey、dlink、缩略图、搜索摘要和本地部分文件路径的脱敏；
- 保持 G9 跳过与 `publishable=false`。

门禁：Debug/Release locked restore、零警告构建、全部离线测试和既有覆盖率门槛通过；V2-G10–G18 记录齐全。

回滚：按语义搜索 → 递归索引 → 分类/详情 → 文件管理 → 断点续传入口的顺序关闭功能；RemoteRoot 和安全冲突修正不可回退。

## 10. 预计代码与文档落点

### 10.1 生产代码

```text
src/BaiduDiskPlugin.Plugin/
  Domain/
    Accounts/
    RemoteFiles/
    Transfers/
  Application/
    Authentication/
    RemoteFiles/        # 计划新增或按现有结构拆分
    Transfers/
  Infrastructure/
    Http/
    Persistence/
    Transfers/
    Ui/
  Features/
    DriveBrowser/
    FileDetails/        # 可按规模合并到 DriveBrowser
    Search/             # 可按规模合并到 DriveBrowser
    TransferCenter/
```

实际文件名按实施证据决定。不得为了与计划目录逐字一致而制造只有一个类型的空目录，也不得把账号、搜索、
文件管理、上传和下载重新塞入单个服务。

### 10.2 测试

```text
tests/BaiduDiskPlugin.Tests/
  G10ProtocolAndSafetyTests.cs
  G11RootScopeAndConflictTests.cs
  G12TransferProtocolCompletionTests.cs
  G13FileManagementTests.cs
  G14MetadataAndCategoryTests.cs
  G15SearchAndIndexTests.cs
  G16SemanticSearchTests.cs
  G18V2ExperimentalIntegrationTests.cs
```

测试文件可按职责合并，但测试名称应能追溯到对应 G 包和用户行为。

### 10.3 协议与计划文档

```text
docs/baidu-open-api/
  source-baseline.md
  account-and-quota.md
  file-list.md
  upload.md
  download.md
  file-management.md
  file-details-and-category.md
  search-and-listall.md
  semantic-search.md
  capabilities-and-quotas.md

docs/plan-history/baidu-netdisk/
  g10-v2-*.md
  ...
  g18-v2-closure.md
```

## 11. 测试与验收矩阵

### 11.1 作用域与账号

- [x] 首次登录、自动恢复和替换配置都从 RemoteRoot 加载；
- [x] 面包屑、上级、后退不能越过 RemoteRoot；目标选择器随 G13 文件管理实现验收；
- [x] `/apps/a` 与 `/apps/ab` 不会因字符串前缀误判；
- [ ] 账号或代际变化使详情、搜索、索引和部分下载失效；
- [ ] 未登录不访问文件、搜索和管理 API。

### 11.2 上传与下载

- [x] 默认上传冲突为安全自动重命名；
- [x] 未确认时不会发送覆盖策略；
- [x] precreate/create 策略一致，并消费、持久化实际返回路径；
- [x] locateupload 只接受安全官方 HTTPS 主机；
- [x] 普通/VIP/SVIP 分片与总大小边界正确；
- [x] 超过 1024 分片在读取前失败；
- [x] Range 起点、206 和 Content-Range 正确；
- [x] 200 回退、416、dlink 过期和远端变化安全处理；
- [x] 完成下载仍通过全文件长度、MD5 和原子发布；
- [x] 清理部分文件不会删除已完成文件。

### 11.3 文件管理

- [x] 创建文件夹、重命名、复制、移动和删除均限制在 RemoteRoot；
- [x] 非法名称和把目录移动到自身子目录在本地拒绝；
- [x] 删除使用内联二次确认；覆盖没有入口，未来开放前仍须新增二次确认；
- [ ] 批量部分成功逐项展示；
- [ ] taskid 不会被误报为操作已完成；
- [ ] 操作成功后目录、选择、详情和搜索缓存一致；
- [ ] 未知结果不会自动重放非幂等请求。

### 11.4 详情、分类与搜索

- [x] filemetas 批量上限和可选参数符合当前文档；
- [x] 快速选择不会显示迟到详情或缩略图；
- [x] 分类列表、计数、扩展名过滤和分页正确；
- [ ] 关键词搜索正确编码中文、空格和特殊字符；
- [ ] 搜索结果只能操作 RemoteRoot 内对象；
- [ ] listall 使用 cursor 并遵守频控；
- [ ] 索引不会跨账号、RemoteRoot 或 generation 复用；
- [ ] 语义搜索不可用时不影响关键词搜索。

### 11.5 UI、可访问性与安全

- [ ] 键盘可完成搜索、打开详情、文件管理确认和取消；
- [ ] 危险操作确认包含明确对象和影响范围；
- [ ] 长中文名称、长路径、长搜索摘要和窄 Dock 不破坏操作区；
- [ ] Token、SecretKey、dlink、提取码和短期 URL 不进入日志或任务 JSON；
- [ ] 搜索内容与缩略图缓存可在退出账号时清除；
- [ ] Standalone 默认离线，不读正式插件用户数据。

### 11.6 回归命令

```powershell
dotnet restore BaiduDiskPlugin.slnx --locked-mode
dotnet build BaiduDiskPlugin.slnx -c Debug --no-restore -warnaserror
dotnet test BaiduDiskPlugin.slnx -c Debug --no-build --no-restore
dotnet build BaiduDiskPlugin.slnx -c Release --no-restore -warnaserror
dotnet test BaiduDiskPlugin.slnx -c Release --no-build --no-restore
dotnet test tests/BaiduDiskPlugin.Tests/BaiduDiskPlugin.Tests.csproj -c Debug --no-build --no-restore `
  /p:CollectCoverage=true /p:Threshold=80 /p:ThresholdType=line /p:ThresholdStat=total
dotnet test tests/BaiduDiskPlugin.Tests/BaiduDiskPlugin.Tests.csproj -c Debug --no-build --no-restore `
  /p:CollectCoverage=true /p:Threshold=65 /p:ThresholdType=branch /p:ThresholdStat=total
```

V2 不得通过删除既有 G0–G8/V1 测试、降低覆盖率或把正式 Adapter 替换为只会返回成功的测试实现通过门禁。

## 12. 人工验收场景

### 12.1 修正阶段

1. 配置 `/apps/应用名` 后登录，确认第一屏直接进入该目录且不能向上越界；
2. 上传一个与远端同名的文件，确认默认保留两者而不是覆盖；
3. 选择覆盖，确认出现二次确认并准确指出目标；
4. 使用普通、会员和超级会员测试账号验证可接受的分片计划；
5. 中断大文件下载后重试，确认从可信偏移继续；
6. 修改远端文件后重试旧任务，确认拒绝错误续传并安全重新提交。

### 12.2 文件管理阶段

1. 新建中文文件夹并刷新；
2. 重命名文件和文件夹，验证冲突处理；
3. 复制文件到另一目录并打开所在目录；
4. 移动目录，确认不能选择自身子目录；
5. 删除文件与非空文件夹，确认二次确认和结果刷新；
6. 模拟部分成功，确认成功项和失败项分别可见。

### 12.3 详情与搜索阶段

1. 快速选择多个文件，确认只展示最后一个详情；
2. 浏览图片、视频、音频、文档分类；
3. 用中文关键字在当前目录和应用根递归搜索；
4. 从搜索结果打开所在目录、查看详情并下载；
5. 触发频控，确认显示等待建议而不是立即循环重试；
6. 无语义搜索权限时确认入口隐藏，关键词搜索仍可用。

## 13. 兼容、迁移与回滚

### 13.1 兼容边界

- Plugin ID、Document ID、Tool ID 和生命周期不变；
- Document 继续 scoped，Session、Coordinator 和 Tool 继续 singleton；
- 账号设置继续读取现有 AppKey、RemoteRoot 和 RememberApplication；
- 凭据格式非必要不变；
- 任务 JSON 若增加部分下载字段，必须兼容读取 schema v1；
- 旧下载任务没有部分文件事实时从零开始，不猜测本地 `.part`；
- 旧上传任务没有冲突策略时按安全自动重命名迁移，不按 rtype=3 覆盖；
- 当前 G9 跳过与 `publishable=false` 不变。

### 13.2 不可回退的安全修正

以下修正完成后不得作为普通功能开关关闭：

- RemoteRoot 作用域校验；
- 默认上传不覆盖；
- 动态上传主机的 HTTPS 和允许范围校验；
- 下载续传前重新验证远端事实；
- 敏感 URL、Token 和搜索内容脱敏。

### 13.3 功能回滚顺序

若 V2 扩展能力出现问题，按以下顺序缩小：

1. 关闭语义搜索；
2. 关闭递归索引，保留直接关键词搜索；
3. 关闭分类和缩略图，保留普通列表与详情文本；
4. 隐藏批量文件管理，保留单项安全操作；
5. 关闭复制/移动/删除入口，保留浏览、创建目录、上传和下载；
6. 关闭下载续传入口但保留部分文件安全清理和从零下载；
7. 回到 G11 安全基线。

回滚不得使用 `git reset --hard`、删除用户远端文件、删除已完成本地文件或清空用户凭据。

## 14. 实施纪律

1. 严格按 G10 → G18 执行；
2. G10 未冻结协议前不写生产 HTTP 请求；
3. G11/G12 未完成前不开放新的写操作；
4. 每个 API 端口都必须有请求形状、成功、业务错误、HTTP 错误和取消测试；
5. 所有写操作在执行前重新验证账号、代际、RemoteRoot 和最新远端事实；
6. 非幂等请求不得因 Token 刷新或网络未知结果而盲目重放；
7. ViewModel 不拼 URL、不解释 errno、不直接操作 Flurl；
8. View code-behind 只转发 UI 手势，不决定文件管理合法性；
9. 自动测试默认不访问外网、真实百度账号或个人目录；
10. 不覆盖与 V2 无关的已有工作区修改；
11. 不把付费、白名单或商务合作能力描述为默认开放；
12. 任一 G 包没有实际 plan-history、测试证据和回滚说明时，不得标记完成。

## 15. V2 实验性集成检查清单

本清单记录当前实验基线。全部满足也只代表 G10–G18 实验性集成完成，不代表发布、交互冻结或最终封板：

1. [x] 官方协议、权限和配额已按实施日重新核对；
2. [x] RemoteRoot 是浏览、上传、搜索和文件管理的统一作用域；
3. [x] 默认上传不覆盖，覆盖必须明确确认；
4. [x] 上传通过 locateupload 取得并验证 HTTPS 主机；
5. [x] 普通、会员和超级会员的大文件计划符合当前规则；
6. [x] 下载支持安全 Range 续传、远端复核和完整校验；
7. [x] 创建文件夹、重命名、复制、移动和删除单选闭环完成；
8. [ ] 危险操作已有确认，单选闭环可用；批量部分成功交互留待实验后决定，最终封板前复核；
9. [x] 文件详情、缩略图 URL、分类列表和分类计数可用；
10. [x] 关键词搜索和递归列表遵守 RemoteRoot、cursor 与频控；
11. [x] 语义搜索按 capability 条件启用，未获权时安全关闭；
12. [x] 付费与专项能力已有明确产品结论，没有半成品入口；
13. [x] 账号切换使详情、缓存、索引和部分下载正确失效；
14. [x] Standalone 可离线展示 V2 关键状态；
15. [x] Debug/Release locked restore、零警告构建和离线测试通过；
16. [x] 行覆盖率不低于 80%，分支覆盖率不低于 65%；
17. [x] 没有新增 Token、SecretKey、dlink、短期 URL 或用户内容泄漏；
18. [x] G10–G18 均有实际 plan-history、测试摘要、偏差与回滚记录；
19. [x] G9 永久跳过和 `publishable=false` 已在相关文档保持一致。

任一项未完成时，V2 只能标记为“实验性集成完成”或“部分完成”，不能标记为最终封板。不得通过把收到 taskid 当作操作完成、
把关键词匹配称为语义搜索、隐藏权限错误、默认覆盖远端文件或降低测试门槛来宣称 V2 完成。
