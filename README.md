# BaiduDiskPlugin

百度网盘 Managed Plugin 的 G0–G8 开发期实现，提供设备码登录、网盘浏览、单文件上传/下载和后台传输中心。

当前状态为 `publishable=false`。本阶段不生成 ZIP，不运行 AIFLOW、Windows CI/Smoke、
ReleaseAcceptance、ALC、真实 Host 或真实账号发布验收；这些事项全部属于后续 G9。

## 开发验证

```powershell
dotnet restore BaiduDiskPlugin.slnx --locked-mode
dotnet build BaiduDiskPlugin.slnx -c Debug --no-restore -warnaserror
dotnet test BaiduDiskPlugin.slnx -c Debug --no-build --no-restore
dotnet build BaiduDiskPlugin.slnx -c Release --no-restore -warnaserror
dotnet test BaiduDiskPlugin.slnx -c Release --no-build --no-restore
```

Standalone 默认使用离线 API 和取消式窗口交互，不会访问百度或个人文件。仅开发者主动设置
`BAIDU_NETDISK_STANDALONE_REAL_NETWORK=1` 时才保留真实 HTTP Adapter；G0–G8 门禁不使用该开关。

详细边界、测试和设计取舍见 [开发文档](docs/README.md)。
