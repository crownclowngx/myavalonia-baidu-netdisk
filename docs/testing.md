# 离线测试与开发门禁

G0–G8 的测试不得依赖真实百度账号、外网、浏览器、个人目录或真实 Host。HTTP 使用 HttpTest 或 loopback，
文件使用随机临时目录，UI 使用 Avalonia.Headless，时钟、延迟、窗口交互和 Executor 使用 Fake。

## 必跑命令

```powershell
dotnet restore BaiduDiskPlugin.slnx --locked-mode
dotnet build BaiduDiskPlugin.slnx -c Debug --no-restore -warnaserror
dotnet test BaiduDiskPlugin.slnx -c Debug --no-build --no-restore
dotnet build BaiduDiskPlugin.slnx -c Release --no-restore -warnaserror
dotnet test BaiduDiskPlugin.slnx -c Release --no-build --no-restore
dotnet test tests/BaiduDiskPlugin.Tests/BaiduDiskPlugin.Tests.csproj -c Debug --no-build --no-restore `
  /p:CollectCoverage=true /p:Threshold=80 /p:ThresholdType=line /p:ThresholdStat=total
dotnet test tests/BaiduDiskPlugin.Tests/BaiduDiskPlugin.Tests.csproj -c Debug --no-build --no-restore `
  /p:CollectCoverage=true /p:Threshold=65 /p:ThresholdType=branch /p:ThresholdStat=total
```

当前结果：123 个离线测试，Plugin 行覆盖率 83.48%，分支覆盖率 65.36%。关键安全、状态转换、
认证重放、原子 JSON、上传 create 不确定边界和下载原子发布均有逐项测试。
