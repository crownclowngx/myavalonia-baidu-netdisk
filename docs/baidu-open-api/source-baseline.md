# 协议事实源基线

最后核对：2026-08-30。第一事实源是百度网盘开放平台文档中心，交叉事实源为官方
`baidu-netdisk/baidu-drive-sdk-go` 的 `e975a2c2b0bd123b5a7c9aca4f59fe7a6e02de4e` 与
`https://github.com/baidu-netdisk/mcp` 当前 main 文档。

实现只使用公开 HTTP API；官方 Go SDK 仅用于核对请求链、字段、错误码和重试语义，不进入运行时。
G10 重新核对了设备码、账号、目录列表、三步上传、下载、文件管理、详情、分类、关键词搜索、递归列表与
语义搜索能力。容量端点、应用可见根目录、分片限制、接口配额和错误码若与官方页面不一致，必须先更新
本目录和 V2 计划，不能在代码中猜测。

本阶段为个人/内部使用。AppKey 和 SecretKey 由用户提供，SecretKey、Token、授权码和 dlink
不得写入日志、普通设置、测试输出或实施记录。

## V2 官方页面

| 能力 | 官方页面 |
| --- | --- |
| 权限与配额 | `https://pan.baidu.com/union/doc/使用入门/权限与配额/` |
| 上传能力说明 | `https://pan.baidu.com/union/doc/基础网盘服务/上传/能力说明/` |
| 获取上传域名 | `https://pan.baidu.com/union/doc/基础网盘服务/上传/获取上传域名/` |
| 下载 | `https://pan.baidu.com/union/doc/基础网盘服务/下载/` |
| 创建文件夹 | `https://pan.baidu.com/union/doc/基础网盘服务/创建文件夹/` |
| 管理文件 | `https://pan.baidu.com/union/doc/基础网盘服务/管理文件/` |
| 查询文件信息 | `https://pan.baidu.com/union/doc/基础网盘服务/获取文件信息/查询文件信息/` |
| 分类文件列表 | `https://pan.baidu.com/union/doc/基础网盘服务/获取文件信息/获取分类文件列表/` |
| 关键词搜索 | `https://pan.baidu.com/union/doc/基础网盘服务/获取文件信息/搜索文件关键词搜索/` |
| 递归列表 | `https://pan.baidu.com/union/doc/基础网盘服务/获取文件信息/递归获取文件列表/` |
| 语义搜索 | `https://pan.baidu.com/union/doc/基础网盘服务/获取文件信息/搜索文件语义搜索/` |

页面存在只证明平台描述了能力，不证明当前应用已经获得调用权限。正式实现还必须处理 20011 用户数限制、
20012 频率/次数限制和 20013 接口无权限，并通过应用实际响应确认 capability。
