# 普通文件上传协议

上传链固定为 precreate → slice upload → create：

1. `POST /rest/2.0/xpan/file?method=precreate`，表单包含 path、size、block_list、rtype。
2. `POST https://d.pcs.baidu.com/rest/2.0/pcs/superfile2?method=upload`，multipart 包含固定 uploadid、partseq、path 和分片内容。
3. `POST /rest/2.0/xpan/file?method=create`，表单包含 path、size、uploadid、block_list、rtype。

开发基线采用 4 MiB 顺序分片；若实施日官方文档给出不同限制，以更新后的冻结事实为准。
分片上传可用同一内容有限重试，create 的未知结果不能盲目重试，必须先 reconcile。
