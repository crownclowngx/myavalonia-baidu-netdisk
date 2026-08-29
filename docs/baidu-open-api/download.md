# 普通文件下载协议

下载链固定为 filemetas → dlink 流式 GET。filemetas 使用 fsids 和 `dlink=1` 获取大小、MD5 与短期 dlink；
内容请求使用规定 User-Agent、ResponseHeadersRead 和 access_token query。

dlink 只在一次执行的内存中存在，不进入任务记录、日志或异常。下载写入目标同目录 `.part`，
长度和可用 MD5 校验成功后原子发布。失败、取消或校验错误不能留下最终文件；重试前重新获取 dlink。
