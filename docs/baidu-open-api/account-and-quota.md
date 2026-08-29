# 账号与容量协议

- 用户信息：`GET https://pan.baidu.com/rest/2.0/xpan/nas?method=uinfo`。
- 容量：以实施日官方文档确认的 quota 端点为准；当前 SDK 对照为 NAS Quota。
- 最小模型：稳定账号 ID、显示名称、会员类型、总容量和已用容量；可用容量在应用层计算并防止负数。

用户信息和容量都是远端事实，不写入 Document envelope。认证失败进入 AuthenticationRequired，
权限失败与网络失败必须分别映射，原始响应不得直接显示给用户。
