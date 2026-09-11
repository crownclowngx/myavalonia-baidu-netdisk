# BaiduDiskPlugin 开发快速开始

- [V6.1 图标同步升级](plan-history/v6.1-plugin-icons.md)：入口映射、依赖边界和验证结果。

本解决方案用于开发 `myavalonia.plugin.baidu.netdisk` Managed Plugin。它把真实插件、独立 Avalonia 开发窗口和
自动化测试放在同一个解决方案中，使界面与业务代码既能快速预览，也能由 MyAvaloniaManagement Host
按正式插件协议加载。

## 项目结构

```text
BaiduDiskPlugin/
├─ BaiduDiskPlugin.slnx
├─ src/
│  ├─ BaiduDiskPlugin.Plugin/       # 唯一真实插件程序集和正式交付内容
│  └─ BaiduDiskPlugin.Standalone/   # 只供本地开发的 Avalonia 窗口
├─ tests/
│  └─ BaiduDiskPlugin.Tests/        # 插件业务、状态和注册行为测试
└─ docs/                       # 当前项目随模板生成的开发说明
```

`BaiduDiskPlugin.Plugin` 是唯一正式插件项目。Standalone 和 Tests 都直接引用它，不能各自复制一套 View、
ViewModel、服务或贡献清单。

## 最短开发流程

在解决方案根目录打开 PowerShell：

```powershell
dotnet restore
dotnet build -c Debug -warnaserror
dotnet test -c Debug --no-build
dotnet run --project src/BaiduDiskPlugin.Standalone
```

Standalone 适合快速检查 AXAML、编译绑定、命令和插件自身对象图。G9 已按产品决定永久跳过，因此当前
项目不部署真实 Host、不生成正式 ZIP，也不执行 ALC 或真实账号发布验收。Standalone 能运行只代表开发预览通过。

## 接下来阅读

1. [百度网盘开放 API 基础能力实施计划](design/baidu-open-api-basic-capabilities-plan.md)
2. [百度网盘登录教程](login-tutorial.md)
3. [离线测试与开发门禁](testing.md)
4. [SOLID 与设计模式说明](solid-and-design-patterns.md)
5. [项目、Host 与 Standalone 窗口职责](project-and-window-responsibilities.md)
6. [G8 开发期封板记录](plan-history/baidu-netdisk/g8-reliability-security-ui-closure.md)
7. [V1 版本交互改造计划](design/baidu-netdisk-v1-interaction-refactor-plan.md)
8. [V2 开放 API 修正与能力扩展计划](design/baidu-netdisk-v2-open-api-remediation-and-expansion-plan.md)
9. [付费、企业与专项开放能力决策](design/baidu-netdisk-gated-capability-decisions.md)
10. [G18 V2 实验性集成记录](plan-history/baidu-netdisk/g18-v2-experimental-integration.md)
11. [G19 全部文件根目录恢复记录](plan-history/baidu-netdisk/g19-v2-all-files-root-restoration.md)

## 开发前记住

- `myavalonia.plugin.baidu.netdisk` 是持久身份，发布后不要因为显示名、项目名或文件夹改名而改变它。
- manifest 由 Build 包生成，不要手写或复制一份长期维护。
- 插件只通过公开 Plugin SDK 接入 Host，不引用 Host 内部项目。
- 新增插件运行时 NuGet 包时，要同时更新根目录 `Directory.Packages.props`、Plugin 项目的
  `PackageReference` 和 `ManagedPluginPrivatePackage`；完整示例见部署文档。
- 当前始终 `publishable=false`；G9 已永久跳过，不执行发布、真实 Host、ALC 与 Windows 发布门禁。
- Standalone 默认离线，不得把预览运行当作发布验收。
