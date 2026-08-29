# G0：协议、产品与依赖基线

## 实际修改

- 建立七份公开 HTTP 协议基线，固定内部发行、单账号、设备码和普通文件传输边界。
- 删除模板 Document、Workbench Command、菜单和示例测试，冻结正式 Document/Tool 身份。
- 引入 Flurl.Http、Windows DPAPI 和开发期 Avalonia.Headless/Coverlet 测试依赖并更新锁文件。
- 清除被 Git 跟踪的构建产物；G0–G8 明确为 `publishable=false`。

## SOLID 与朴素模式

后续实现按变化原因拆分 Domain、Application 和 Infrastructure。HTTP 与安全存储使用 Adapter，
后台传输使用一个 Coordinator，错误和冲突用小型策略对象，不建立通用框架或空接口。

## 门禁、偏差与回滚

门禁结果：locked restore 通过，Debug/Release 均零警告构建，1 个离线基线测试通过。本阶段按产品决定不生成 ZIP，
不运行 AIFLOW、Windows CI/Smoke、ReleaseAcceptance、真实 Host 或真实账号。

回滚时恢复模板只会恢复开发占位，不涉及用户数据迁移；新增依赖和协议文档可随本提交整体撤销。
