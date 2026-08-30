# 普通文件上传协议

上传链固定为 precreate → locateupload → slice upload → create：

1. `POST /rest/2.0/xpan/file?method=precreate`，表单包含 path、size、block_list、rtype。
2. `GET https://d.pcs.baidu.com/rest/2.0/pcs/file?method=locateupload`，取得短期可用的 HTTPS 上传主机。
3. `POST https://<locateupload-host>/rest/2.0/pcs/superfile2?method=upload`，multipart 包含固定 uploadid、partseq、path 和分片内容。
4. `POST /rest/2.0/xpan/file?method=create`，表单包含 path、size、uploadid、block_list、rtype。

普通账号采用 4 MiB 顺序分片，单文件上限 4 GiB；普通会员允许 16 MiB 分片和 10 GiB 单文件，
超级会员允许 32 MiB 分片和 20 GiB 单文件。分片总数不得超过 1024；vip_type 映射无法确认时按普通账号
保守计划。上传路径必须是网盘根目录 `/` 下的规范绝对路径。当前应用是否有权写入具体目录，以服务端权限响应为准；
客户端不再把 `/apps/{appname}` 当成固定上传边界。

现行文档中 `rtype=1` 表示路径冲突时自动重命名，`rtype=3` 表示覆盖。插件默认使用自动重命名；覆盖必须
由用户明确选择并确认。precreate 与 create 使用同一策略，并以 create 的实际返回路径作为完成事实。

分片上传可用同一内容有限重试，create 的未知结果不能盲目重试，必须先 reconcile。
