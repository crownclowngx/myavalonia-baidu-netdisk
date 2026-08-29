# G1：领域、应用端口与 HTTP 基础设施

## 实际修改与设计思路

建立账号、远端路径、文件分页、传输请求和稳定错误分类；OAuth、账号、列表、上传和下载分别通过窄端口
公开。Infrastructure 使用三个命名 Flurl Client，并把 HTTP DTO、errno 解析和敏感数据脱敏封闭在适配器内。

这体现 SRP、ISP 与 DIP：路径只负责路径不变量，API 端口按调用者能力拆分，组合根选择具体 Flurl 适配器。
没有创建通用 API Client、通用 Repository 或统一重试装饰器。

## 门禁与回滚

HttpTest 覆盖设备码 query、中文目录编码、响应映射和认证错误脱敏；Domain/Application 源码不引用 Flurl。
门禁结果为 locked restore、双配置零警告构建和 9 个离线测试全部通过；Domain/Application 的 Flurl 引用扫描为零。
回滚可删除新增 Domain/Application/Infrastructure，
不会改变凭据或用户数据格式。当前仍为 `publishable=false`。
