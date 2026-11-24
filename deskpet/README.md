# 知乎娘桌宠

双击 `dist\ZhihuDeskPet.exe` 启动。点击人物身体打开她身边的小输入框。输入会自动换行，框随文字长高，最多五行，继续输入可滚动。Enter 发送，Shift + Enter 换行，Esc 收起。点击输入框中的记录按钮可读完整回答。

把鼠标移到桌宠上，会出现可以点击的功能和键位。L 聊天、D 待办、F 专注、G 下棋、W 天气、Z 睡觉或叫醒、Esc 收起工具条。键位仅在悬停且前台焦点适合时启用。在输入状态、快捷键冲突或 Windows 无法识别前台控件时，可直接点相应按钮。

## 已包含

- 用户提供的透明待机立绘和《知乎娘·初始人格》
- 透明置顶窗口、拖动、呼吸、睡眠、托盘、大小和置顶设置
- 知乎直答兼容聊天。默认配置是 `https://developer.zhihu.com/v1` 与 `zhida-fast-1p5`
- 可切换 API 配置和人物设定。API Key 使用当前 Windows 用户 DPAPI 加密
- 按人物设定隔离的本地聊天记忆。每次发送最多回放最近 12 轮、12,000 字
- 中文语音转文字草稿、聊天回复朗读开关
- 可持久化的学习待办和到期提醒
- 专注计时、离线三子棋、用户主动查询天气和天气缓存

收藏夹读取、知乎内容推荐、OAuth 和社区检索暂未接入。这是本轮明确保留到后续的范围。

## 构建

需要 Windows 自带 .NET Framework 4.x 和 PowerShell。项目不依赖 npm。

```powershell
Set-Location D:\heikesong\deskpet
powershell -ExecutionPolicy Bypass -File .\build.ps1
```

构建会把 `art` 和人设文件嵌入 EXE。运行完整离线测试：

```powershell
powershell -ExecutionPolicy Bypass -File .\build.ps1 -Test
```

数据保存在 `%LOCALAPPDATA%\ZhihuDeskPet`，包括接口配置、加密密钥、记忆、待办、专注进度、桌宠偏好和天气缓存。卸载或清除数据前，请在设置中先清除聊天记忆，再按需要删除该目录。

## 真实聊天

在桌宠菜单打开“模型、人格与记忆”，或点击小窗齿轮。在“接口”页可以填写知乎 Access Secret，也可以选择“＋ 新建 → 从模板填写 → DeepSeek 官方”，输入自己的 DeepSeek API Key 后点“保存并使用”。应用仍允许编辑 Base URL 与模型名。切换到另一家模型服务后，当前人物设定和最近对话会随下一次聊天发送给新选中的服务。

DeepSeek 模板使用 `https://api.deepseek.com`、`deepseek-flash`。在线模型的实际通达性和回复风格需要用自己的账户验证。[DeepSeek 官方文档](https://api-docs.deepseek.com/)

## 参考与原创记录

透明桌宠和最近对话回放的产品思路参考了 [dsh-pet](https://github.com/PC2005-cloud/dsh-pet)。本项目用独立的 C# WPF 实现，没有直接打包 dsh-pet 的代码或素材。实际提交时应继续如实披露参考来源、官方刘看山素材来源和团队独立完成的功能，并保留生成提示词、设计底稿和 Git 记录。
