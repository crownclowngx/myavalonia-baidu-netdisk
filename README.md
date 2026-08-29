# BaiduDiskPlugin

百度网盘 Managed Plugin 的 G0–G8 与 V1 交互改造开发期实现，提供设备码登录、自然目录导航、
单文件上传/下载、稳定后台传输中心以及可确认的批量控制和历史清理。

当前状态为 `publishable=false`。本阶段不生成 ZIP，不运行 AIFLOW、Windows CI/Smoke、
ReleaseAcceptance、ALC、真实 Host 或真实账号发布验收。G9 已按产品决定永久跳过，这些事项不再纳入
当前项目计划，也不得被视为已经通过。

## 开发验证

```powershell
dotnet restore BaiduDiskPlugin.slnx --locked-mode
dotnet build BaiduDiskPlugin.slnx -c Debug --no-restore -warnaserror
dotnet test BaiduDiskPlugin.slnx -c Debug --no-build --no-restore
dotnet build BaiduDiskPlugin.slnx -c Release --no-restore -warnaserror
dotnet test BaiduDiskPlugin.slnx -c Release --no-build --no-restore
```

Standalone 默认使用离线 API、临时数据路径和演示传输任务，不会访问百度或正式插件用户数据。仅开发者主动设置
`BAIDU_NETDISK_STANDALONE_REAL_NETWORK=1` 时才保留真实 HTTP Adapter；G0–G8 门禁不使用该开关。

详细边界、测试和设计取舍见 [开发文档](docs/README.md)。
