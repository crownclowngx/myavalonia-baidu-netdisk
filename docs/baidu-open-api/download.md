# 普通文件下载协议

下载链固定为 filemetas → dlink 流式 GET。filemetas 使用 fsids 和 `dlink=1` 获取大小、MD5 与短期 dlink；
内容请求使用规定 User-Agent、ResponseHeadersRead 和 access_token query。

dlink 只在一次执行的内存中存在，不进入任务记录、日志或异常。下载写入目标同目录 `.part`，
长度和可用 MD5 校验成功后原子发布。重试前重新获取 dlink并重新核对 fsid、size、MD5、账号和代际。

dlink 支持 `Range`。可信部分文件存在时发送 `Range: bytes=<length>-`；只有 206 和匹配的
Content-Range 才允许追加。200 表示服务端未接受 Range，应安全地从零开始；416、范围错位或远端事实变化
使部分文件失效。取消和可重试失败可以保留受任务管理的 `.part`，但校验错误不能发布最终文件。
