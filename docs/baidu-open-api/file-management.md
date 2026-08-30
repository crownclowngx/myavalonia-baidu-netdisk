# 文件管理协议

最后核对：2026-08-30。

## 创建文件夹

`POST https://pan.baidu.com/rest/2.0/xpan/file?method=create`，表单至少包含：

- `path`：网盘根目录 `/` 内的规范绝对路径；
- `isdir=1`；
- `rtype`：冲突策略。

创建属于非幂等操作。响应未知时先查询父目录核对目标，不自动重复 create。

## 复制、移动、重命名和删除

`POST https://pan.baidu.com/rest/2.0/xpan/file?method=filemanager`，query 的 `opera` 为：

- `copy`；
- `move`；
- `rename`；
- `delete`。

Body 包含 `async`、`filelist` 和除 delete 外可选的 `ondup`。V2 首版优先 `async=0` 获取确定结果；
`async=2` 返回 taskid 只表示任务被接受，不表示完成。没有官方 task query 证据时不得伪报完成。

所有源路径和目标路径都必须位于网盘根目录 `/`。禁止修改或删除 `/` 本身；删除和覆盖必须二次确认；批量结果逐项解释 errno，
部分成功不得提升为全部成功。写操作的未知结果不自动重放。
