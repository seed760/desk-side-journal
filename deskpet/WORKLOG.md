# 知乎娘桌宠 · 开发接续日志

## 2026-11-23 · 首版

- 用户已要求实际制作。首版面向 Windows，使用 `../meishu/daiji.png`（1312 × 1200 RGBA）和 `../知乎娘-初始人格.md`。收藏夹读取、推荐与 OAuth 延后，本轮不接入。
- 使用系统 .NET Framework 4.8 / WPF 和 C# 5。交付目标是自包含素材的单个桌面 EXE，开发机用 Windows 内置 csc 离线构建，不下载 npm 包。
- `src/` 下按窗口、工具面板、本地聊天服务和待办分工。正式包内不带测试数据、配置或密钥。聊天接通与否和无密钥时可用功能分别验证。
- 已核对 `../zhihu-cli-skill/zhihu/references/http-api.md` 的直答契约：`https://developer.zhihu.com/v1/chat/completions`，默认 `zhida-fast-1p5`，Bearer Access Secret 和 Unix 秒级时间戳。勿将产品名称当作模型 ID。
- 当前源码从空目录独立实现。对 `dsh-pet` 的参考是产品交互和记忆设计。最终实现、出处、验证命令及遗留项见下方更新。

## 实现记录

- 桌宠窗口：透明置顶、可拖动、轻微呼吸、点击聊天、玩偶热点、托盘菜单、睡眠、大小/置顶/散步/朗读偏好。天气从托盘和右键菜单进入，只有用户主动搜索时联网。
- 工具面板：聊天、API 配置、人格配置、按人格隔离的本地记忆清除、待办、专注计时、离线三子棋、天气窗口。收藏夹读取与内容推荐没有接入。
- 聊天使用项目内独立 C# 服务，参考 dsh-pet 的“最近完整问答回放”思路，每次最多回放 12 轮/12000 字。密钥使用当前 Windows 用户 DPAPI 加密。本机默认写入 `%LOCALAPPDATA%\ZhihuDeskPet`，不把密钥放入安装目录。
- 语音输入是用户点击后的一次中文听写，结果只进入草稿，不自动发送。无识别器、麦克风或权限问题时给可恢复的中文提示。
- 美术由用户提供的透明 PNG 生成 `art/idle.png`、头像和图标。程序资源通过 csc 嵌入 EXE，不依赖工作区路径。

## 验证

- `powershell -ExecutionPolicy Bypass -File .\deskpet\build.ps1 -Test` 已通过。输出包含桌面应用编译、Agenda、Service、Weather 三套测试。
- 已验证 Open-Meteo 北京查询得到摄氏温度、WMO 天气代码、当地时间和时区。天气窗口启动只读本地缓存，不自动联网。
- 未实连知乎直答线上账户，因为当前没有用户 Access Secret。已用本机 HTTP 服务验证请求体、Bearer、记忆和错误路径。
- 产物资源检查确认 `pet.idle`、`pet.portrait`、`pet.ico`、`pet.persona` 已写入 `dist\\ZhihuDeskPet.exe`。曾尝试从当前受限桌面会话直接启动窗口，命令会保持到窗口消息循环，随后已结束进程；编译和逻辑测试仍以脚本输出为准。

## 交付前仍需

- 在有知乎 Access Secret 的环境填写设置并做一次真实聊天、模型错误与额度错误演示。
- 在目标 Windows 电脑做一次透明窗口、拖动、托盘、语音设备和中文字体验收。没有中文语音组件时，应用仍可打字。
- 后续按赛事接口与授权文档接入知乎 OAuth、收藏夹读取和推荐内容。提交材料应披露参考的 dsh-pet、实际复用文件及许可证，保留生成提示词和设计底稿。

## 2026-11-23 · 工具面板与验证

- `DeskPanel` 现有聊天、待办、专注、三子棋和设置五个页面。聊天沿用用户选中的 `CompanionService` 接口与人设，可发送、取消、保留失败草稿，并支持 Windows 语音转文字。设置页支持多接口、多人物设定、切换、删除和按人物隔离的聊天记忆。
- 专注计时保存在 `focus.xml`，原子写入并能跨启动恢复运行、暂停或已完成状态。完成时通过 `CompanionNotice` 给桌宠气泡和托盘层。三子棋完全离线，支持轻松随机对手和认真搜索，键盘可聚焦棋格。
- 启动时立即构造 `AgendaView` 并订阅到期提醒，待办页实例保持在隐藏面板中。`PetWindow` 将 `CompanionNotice`、`ActivityChanged`、`ReplyReceived` 桥接到气泡与活动状态。
- 统一视觉采用暖白纸张底、知乎蓝、珊瑚错误色和可聚焦按钮状态。输入框设上限，聊天消息以只读控件呈现，来源内容交给后续知乎检索模块。
- 已执行 `powershell -ExecutionPolicy Bypass -File .\\deskpet\\build.ps1 -Test`，当前通过 `AgendaTests`、`ServiceTests`、`WeatherTests`。构建输出 `deskpet/dist/ZhihuDeskPet.exe`。下一步应使用无敏感配置的干净目录手动试跑窗口，重点看不同 DPI、低分辨率和接口错误提示。

## 2026-11-23 · 微型输入窗、悬停操作、演示模型

- 点击身体、托盘聊天或悬停 L 均走 `DeskPanel.OpenMiniChat`。空窗宽 248 DIP，与模型请求、语音、取消和按人物区分的草稿共享状态。编辑区域从一行增到五行，继续输入时可滚动；完整聊天记录和设置按需打开。代码在 `src/MiniChat.cs`、`src/DeskPanel.cs` 和 `src/PetWindow.cs`。
- `HoverShortcuts.cs` 在桌宠悬停期间临时注册七个已知键，用前台焦点元数据判断能否接管。编辑框、无法辨认的控件、占用冲突可退回点击。桌面气泡、按钮与功能页优先使用系统“幼圆”，并带中文字体回退。
- 在“设置 → 接口 → 新建”添加 DeepSeek 官方、自定义、知乎直答模板。保存后才应用用户所选配置。DeepSeek 对应 `https://api.deepseek.com` 和 `deepseek-flash`。模板切换清空待输入的密钥，现有配置及其密钥保持独立。查阅 [DeepSeek 模型表](https://api-docs.deepseek.com/zh-cn/quick_start/pricing)。
- 演示方向仍在讨论：赛事手册资料“赛道”与“评审”章节明确允许自选底层模型；下一项候选是让刘看山带回有作者、出处和可打开链接的知乎搜索结果。接口参考 `../zhihu-cli-skill/zhihu/references/http-api.md` 的“知乎搜索 API”。与收藏夹授权、后台推荐分开。这一迭代没有把外挂记忆服务或知乎搜索接入客户端。
- 记忆调研：[AstrBot Iris Chat Memory](https://github.com/leafliber/astrbot_plugin_iris_chat_memory) 可参考其历史摘要检索，[Mem0](https://github.com/mem0ai/mem0) 可参考按用户隔离、只取相关条目的用法。本版沿用 12 轮/12,000 字符的近期回放，设置页说明了这个上限。判断人设效果前，先用干净人设和相同台词盲测两家服务；本轮没有使用真实云端密钥。
- 回归覆盖微窗换行和删除缩高、边缘定位、角色草稿、缺密钥时保留输入、展开和收起、DeepSeek 模板、独立密钥和重启选择。UI 验收环境为本机 Windows；待评委设备上补测实际中文输入法、不同 DPI 与真实模型时延。
- 最终离线构建和六套测试通过：Agenda、ApiTemplate、Hover、Panel、Service、Weather。已实看 WPF 空窗渲染，长回复带可点击的 ↗。Hover 测试覆盖提示、点击动作、阻止注册及解绑；不同第三方应用里实际悬停按键仍需手测。

## v0.3.0 · 可回退发布、DeepSeek、知乎原帖与自动天气

- **版本基线**。变更前先把上一轮正在使用的 EXE 和当时的源码、美术、人设归档到 `../releases/v0.2.0/`。v0.2.0 是补记的版本名。旧 EXE 的 SHA-256 为 `3C8B2065064FBFB7D2D992FFAE016350016E944893171DFD5C66841B5B071ADA`。日常编译改写入按版本划分的 dist 子目录。正式归档运行七组测试，写入 EXE、源 ZIP 和校验文件，再整体移动到发布目录。目录已存在时拒绝覆盖。切换时请从托盘退出旧进程，以保留用户未处理的草稿和会话控制权。
- **DeepSeek 保存与试聊**。截图里的失败发生在写 companion.json 的临时文件。保留同目录原子替换和 DPAPI，兼容不同的 Windows 文件替换权限。原目录拒绝写入时，完整状态转存至稳定的备用目录，实际目录显示在接口页。新建配置默认 DeepSeek 官方；「试聊一句」用表单当前值发送固定短消息，不带历史。构造真实 NTFS 目录拒写及本机模拟 HTTP，验证重启后配置、密钥、人设、对话仍可读。官方端点的无密钥请求返回 401；真实付费账户回复仍需在应用里填写自己的 Key 验证。[官方文档](https://api-docs.deepseek.com/zh-cn/)
- **知乎小知识**。服务、内置卡和桌面卡片分别在 `ZhihuKnowledge.cs`、`ZhihuKnowledgeSeeds.cs`、`PetKnowledgeView.cs`。先响应内置五条或已有缓存，再后台刷新知乎日报。在线卡的短句、作者和原帖链接取自同一回答区段。核对过日报详情里的原回答链接，含祥昊的章鱼三颗心脏回答和线上抓到的电影胶片回答。手动点玩偶可演示；自动卡在约 1 分钟无桌宠交互后出现，随后间隔至少 12 分钟，避开聊天、睡眠、运行中的专注计时和工具窗口。蓝色 ↗ 只打开通过校验的知乎原帖。个人收藏夹和账号授权仍待后续。[知乎日报最新内容](https://news-at.zhihu.com/api/4/news/latest) · [章鱼原回答](https://www.zhihu.com/question/2050269836757013564/answer/2053615334138160085)
- **天气**。打开窗口触发一次 Windows 定位。允许但暂缺定位数据或设备无数据时，用网络出口所在城市估算；系统明确拒绝则跳过网络定位并展开手动搜索。查询 Open-Meteo 时自动定位坐标只保留一位小数。天气卡显示来源和更新时间，失败可保留上次缓存。已用公共测试坐标和公共 IP 验证外部服务，用户设备的真实位置及权限状态以运行时为准。[Open-Meteo](https://open-meteo.com/) · [网络城市接口](https://ipwho.is/)
- **新立绘**。待机图、头像与托盘图标由用户指定的新 PNG 导出。新图与原画同尺寸、同姿势，新图右侧和脚下有深色背景，导出时取新图颜色并用原透明轮廓裁去背景。浅色和深色背景均检查过，两个输入文件均保留。
- **回归入口**。`build.ps1 -Test` 包含 Agenda、ApiTemplate、Hover、Panel、Service、Weather、ZhihuKnowledge。重点覆盖配置拒写后的恢复、试聊鉴权和失败路径、知乎内容与原帖匹配、离线与取消、WPF 蓝色箭头的可访问名称和链接、自动定位触发及手动选城优先。发布后通过各版 `SHA256SUMS.txt` 检查完整性。二进制与源码按版本配对，正式版路径和切换说明见 README。
