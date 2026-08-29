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

当前结果：141 个离线测试，Plugin 行覆盖率 84.90%，分支覆盖率 65.25%。关键安全、状态转换、
认证重放、原子 JSON、上传 create 不确定边界、下载原子发布、Document 导航/排序、传输历史清理、
批量控制和稳定任务行投影均有逐项测试。

G9 已按产品决定永久跳过。测试门禁不包含 AIFLOW、Windows CI/Smoke、ReleaseAcceptance、ZIP/package、
ALC、真实 Host 或真实百度账号；这些项目未执行，也不得被表述为已经通过。
