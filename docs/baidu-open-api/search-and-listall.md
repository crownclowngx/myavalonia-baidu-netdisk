# 关键词搜索与递归列表协议

最后核对：2026-08-30。

## 关键词搜索

`GET https://pan.baidu.com/rest/2.0/xpan/file?method=search`，主要参数：key、dir、category、recursion、
page、num 和 web。关键字最大长度、固定 num 与分页行为以当前官方页面为准。

空关键字不发送请求；目录必须位于 RemoteRoot。查询是可取消、可有限重试的 GET，但 RateLimited 不立即循环。

## 递归列表

`GET https://pan.baidu.com/rest/2.0/xpan/multimedia?method=listall`，主要参数：path、recursion、order、desc、
start、limit、ctime、mtime 和 web。下一页使用响应 cursor，不通过 `start += limit` 推导。

listall 只访问应用目录，官方页面建议频率约每分钟 8–10 次。V2 默认限制为每分钟 8 次，并把结果绑定到
账号 ID、账号 generation 与 RemoteRoot；任一事实变化都使会话索引失效。
