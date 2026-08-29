# V1-C：网盘 Document 视觉与手势

## 实际修改与设计思路

界面重排为紧凑账号区、导航工具栏、面包屑、可排序表头、虚拟化列表和页脚。使用主题 Path 图标、
Tooltip、上下文菜单、AutomationProperties，并增加双击、Enter、Esc、F5、Alt+Up 与 Alt+Left。
code-behind 只把手势转发给命令，不判断账号、路径或文件类型。

## SOLID 与朴素模式

View 负责手势和展示，Document 负责业务合法性与 CanExecute。复用现有 AXAML/Styles，没有引入 Behavior
框架或第三方控件。

## 门禁、偏差与回滚

Plugin Headless 环境可构造真实 View，Debug/Release 编译绑定零警告。回滚仅涉及 View、Styles 和手势
转发，不影响 Document 数据与后台任务。
