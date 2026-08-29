# G4：网盘浏览 Document

## 实际修改与设计思路

正式 `BaiduDriveDocument` 为 scoped 模型，每个实例独占路径、分页、选择、请求取消源和 generation。
账号会话保持 singleton，只以不可变快照通知多个 Document。旧请求即使忽略取消并迟到，也要同时通过
generation、取消令牌和 Document closing 三重检查后才允许投影。

View 使用插件私有样式、紧凑工具栏、容量状态、面包屑、虚拟化列表以及登录/加载/空/错误状态。
上传和下载入口在本阶段仍禁用。Standalone 为每个预览 Document 创建 Scope 和 Preview lifetime。

## 门禁与回滚

覆盖未登录零网络、迟到响应、多实例隔离、1000 项投影、中文路径和 Headless 真实 View 构造。
门禁结果为 locked restore、双配置零警告构建和 27 个离线测试全部通过；当前 `publishable=false`。回滚删除正式
Document 贡献即可，不保留旧模板 ID。
