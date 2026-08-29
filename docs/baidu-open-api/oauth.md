# OAuth 设备码与刷新协议

- 设备码：`GET https://openapi.baidu.com/oauth/2.0/device/code`，参数包含 `client_id`、`response_type=device_code`、`scope=basic,netdisk`。
- 设备 Token：`GET /oauth/2.0/token`，`grant_type=device_token`，提交 AppKey、SecretKey 和 device_code。
- 刷新 Token：同一 Token 端点，`grant_type=refresh_token`。
- 最小响应只映射 access_token、refresh_token、expires_in、scope，以及设备码响应的用户码、验证地址、二维码地址、间隔和有效期。

轮询严格服从服务端 interval；pending 继续、slow_down 增加间隔、expired/denied 终止。Access Token
在到期前两分钟视为需要刷新。并发刷新合并为一次，允许重放的请求最多重放一次。

敏感字段：client_secret、access_token、refresh_token、device_code、user_code。任何错误正文进入诊断前必须脱敏。
