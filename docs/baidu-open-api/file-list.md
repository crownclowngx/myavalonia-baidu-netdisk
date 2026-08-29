# 目录列表协议

`GET https://pan.baidu.com/rest/2.0/xpan/file?method=list`，主要参数为 access_token、dir、start、limit、
order 和 desc。最小 DTO 包含 fs_id、path、server_filename、size、isdir、server_mtime 和 md5。

远端路径必须是以 `/` 开头的标准化绝对路径，拒绝空段、`.`、`..` 和反斜杠。query 由 Flurl
编码，不手工拼接。分页结果保留 start/limit 和是否可能存在下一页，不把服务端列表持久化。
