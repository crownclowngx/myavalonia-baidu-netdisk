# V1-F：Standalone 与文档封板

## 实际修改与设计思路

Standalone 改为左侧正式 Document、右侧正式 Tool 的双栏预览。默认离线时使用系统临时数据路径和
Standalone 专用演示 Coordinator，展示排队、运行、等待登录、完成、失败和中断；演示类型不进入正式
Plugin，也不复制 worker、账号代际或持久化算法。

G9 已在主计划、根 README 和开发 README 中统一标记为永久跳过。项目保持 `publishable=false`，未生成
ZIP，未运行 AIFLOW、Windows CI/Smoke、ReleaseAcceptance、ALC、真实 Host 或真实账号验收。

## SOLID、门禁与回滚

Standalone 只提供 Composition/Test Double，正式 View/Model 仍只有一份。最终 141 个离线测试通过；
Debug/Release 构建零警告；行覆盖率 84.90%，分支覆盖率 65.25%。回滚演示组合不影响正式插件服务。
