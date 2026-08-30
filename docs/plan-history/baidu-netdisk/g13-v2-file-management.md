# G13 V2 文件管理实施记录

> 后续修订：文件管理作用域已由 G19 扩展到“全部文件” `/`；仍禁止修改或删除 `/` 本身。

> 完成日期：2026-08-30
> 状态：已完成（单选交互）
> 发布属性：`publishable=false`

## 1. 本步目标

在 RemoteRoot 内完成新建文件夹、复制、移动、重命名和删除的公开 API、应用用例与可实验交互闭环。

## 2. 实施结果

- 增加文件操作领域模型与明确的 fail、自动重命名、覆盖冲突策略；
- `IBaiduFileManagementApi` 分离 create directory 与 filemanager，不并入大型网盘服务；
- HTTP Adapter 使用公开 `method=create`；filemanager 的 query 携带 method/opera，表单携带 `async=0` 与 filelist；
- copy/move/rename/delete 请求形状集中映射，复制默认 `newcopy`，移动与重命名默认 fail；
- `IRemoteFileCommandService` 统一认证、RemoteRoot、名称、根目录保护、移动到自身子目录和目录失效事件；
- 非幂等请求不允许 Token 刷新后盲目重放；
- Document 增加新建文件夹及所选项目的重命名、复制、移动、删除命令；
- View 使用可取消的内联确认区。删除明确展示完整路径和文件夹影响；复制/移动要求输入 RemoteRoot 内目标目录；
- 覆盖协议能力没有暴露给 UI，当前不存在未经确认的覆盖路径；
- Standalone 离线替身与 DI 组合入口同步更新。

## 3. SOLID 与交互设计

- Document 只维护交互状态并提交意图，不拼 URL、opera、filelist 或 ondup；
- Application 服务只编排规则与事件，不依赖 Flurl/Avalonia；
- Adapter 只翻译百度协议，不决定是否允许删除；
- 使用一个小型内联确认状态代替通用对话框框架，便于后续实验修改交互；
- 当前 UI 明确保持单选，批量协议端口保留只读集合形状，但不提前开放多选复杂度。

## 4. 测试与验证

- Debug `--no-restore -warnaserror` 构建通过，0 警告、0 错误；
- G4/G13 相关离线测试通过；
- 覆盖 create rtype、四种 opera、同步模式、请求体、RemoteRoot 越界、根目录保护、移动子目录、
  来源/目标目录失效事件和 Document 内联重命名交互。

按用户要求，本步未运行 G18 全量门禁，也未运行 AIFLOW、Windows CI、ZIP、真实 Host、ALC 或发布门禁。

## 5. 已知边界

- UI 仅开放单选操作；是否开放多选留到 G18 实验评审；
- 接口返回条目错误时当前整体失败关闭，不把部分成功显示为全部成功；批量逐项展示仍保留在验收清单；
- 没有回收站恢复承诺，也没有覆盖入口。

## 6. 回滚

可隐藏新建与上下文菜单入口并整体回滚 G13。回滚不执行远端补偿，不修改用户凭据、设置或历史任务；
G11 RemoteRoot 与安全上传冲突策略必须保留。
