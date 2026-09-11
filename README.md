# BaiduDiskPlugin

> V6.1 图标同步升级：插件 `1.0.1`，Core/UI SDK `3.4.0`，Build `1.1.3`。
> 图标映射、兼容边界与验证命令见 [专用说明](docs/plan-history/v6.1-plugin-icons.md)。

百度网盘 Managed Plugin 的 V2 实验性实现，提供设备码登录、全部文件根目录浏览、上传/断点下载、
文件管理、详情与分类、关键词搜索、受控会话索引、条件语义搜索，以及稳定后台传输中心。

当前状态为 `publishable=false`。本阶段不生成 ZIP，不运行 AIFLOW、Windows CI/Smoke、
ReleaseAcceptance、ALC、真实 Host 或真实账号发布验收。G9 已按产品决定永久跳过，这些事项不再纳入
当前项目计划，也不得被视为已经通过。

G10–G18 当前用于功能和交互实验。G18 只执行一次统一本地开发门禁，不做交互冻结或最终封板；最终封板由
后续独立任务在实验完成后执行。

## 开发验证

```powershell
dotnet restore BaiduDiskPlugin.slnx --locked-mode
dotnet build BaiduDiskPlugin.slnx -c Debug --no-restore -warnaserror
dotnet test BaiduDiskPlugin.slnx -c Debug --no-build --no-restore
dotnet build BaiduDiskPlugin.slnx -c Release --no-restore -warnaserror
dotnet test BaiduDiskPlugin.slnx -c Release --no-build --no-restore
```

Standalone 默认使用固定离线演示账号、样例目录/详情/搜索数据、临时数据路径和演示传输任务，不会访问百度或
正式插件用户数据。仅开发者主动设置
`BAIDU_NETDISK_STANDALONE_REAL_NETWORK=1` 时才保留真实 HTTP Adapter；G0–G8 门禁不使用该开关。

详细边界、测试和设计取舍见 [开发文档](docs/README.md)。
