# 错误分类、重试与脱敏

稳定分类为 Authentication、Permission、NotFound、Conflict、Quota、RateLimited、TransientNetwork、
Validation、Integrity、LocalIo 和 Unknown。基础设施负责把 HTTP 状态、OAuth error 与百度 errno
映射为上述分类，ViewModel 不解释协议错误码。

只有 GET、目录查询、账号查询和固定 uploadid/partseq/content 的分片允许有限自动重试。
create、用户确认和本地文件发布不自动重试。401 或 errno -6 可触发 single-flight refresh，
但每次高层操作最多重放一次。

URL、query、表单、响应正文和异常在输出前统一删除 client_secret、Token、device/user code、dlink
以及用户本地绝对路径。脱敏器失败时返回保守摘要，不回退到原文。

语义搜索使用 `error_no` 字段；通用解析器同时识别 `errno`、`error_code` 和 `error_no`。V2 已冻结：
20011 映射 Quota、20012 映射 RateLimited、20013 映射 Permission。能力探测只把稳定分类转换为 UI capability，
认证或暂态网络错误仍保持 Unknown 并允许用户稍后手动重试。
