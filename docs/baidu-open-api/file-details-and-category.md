# 文件详情与分类协议

最后核对：2026-08-30。

## 文件详情

`GET https://pan.baidu.com/rest/2.0/xpan/multimedia?method=filemetas`。`fsids` 为 JSON 数组；现行页面描述的
数组上限为 100，实施时仍以契约测试与实际权限为准。可选参数：

- `dlink=1`：下载地址；
- `thumb=1`：缩略图；
- `extra=1`：图片扩展信息；
- `needmedia=1`：媒体时长等信息；
- `detail=1`：宽高等详情。

通用详情查询不默认请求 dlink。dlink 只由下载执行器短期取得；详情与缩略图失败不改变目录列表状态。

## 分类列表与计数

- `GET /rest/2.0/xpan/multimedia?method=categorylist`：按视频、音频、图片、文档、应用、其他、种子查询；
- `GET /api/categoryinfo`：查询指定目录和递归范围内的分类数量。

categorylist 支持 parent_path、recursion、ext、start、limit、order 和 desc。分类结果是虚拟视图，不是目录；
“打开所在目录”必须从结果 path 计算父目录并再次经过 RemoteRoot 校验。
