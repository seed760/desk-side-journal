每次改动完，都必须创建一个对应的git commit，以便后续的追踪和回滚

每次改动后，都必须编写或更新相关测试，并在交付给用户前，确保所有测试和验证通过

# 知乎娘桌宠 · 开发接续日志

## v0.6.0 · 自主阅读、知乎娘来信与记忆星图

- 右键桌宠可打开「阅读手帐」「记忆星图」或切换「允许她自己看知乎」。阅读默认关闭；关闭后撤下正在显示的分享、取消在途阅读，并保留手帐。原有公开收藏自动同步和用户手动点看山仍各自可用。「现在读一篇 → 收一封来信 → 记忆星图」可立刻演示整个流程。
- 启用后，选题综合人设、近期公开收藏、主人的兴趣记忆，再从已记住的读帖主题里最多补一项。知乎只接收选定的搜索词。后台走官方 `GET /api/v1/content/zhihu_search`，读取标题、作者、摘要和来源链接；无摘要或已读的条目跳过。候选保留三小时。自动和手动「读一篇」共享全局每日 6 次搜索上限，计数跨角色和重启保留。失败消耗一次尝试；普通网络错误退避 12 分钟，限额错误退避 1 小时。读帖、写信、评分和记忆均在本机完成，不请求聊天模型。
- 连续安静至少一分钟后才可自动行动。首次阅读机会在启用或启动后 2–5 分钟，之后约 28–58 分钟检查一次。分享时机另行随机抽取，只有当前来源有尚未分享的摘要才出卡；小知识相对常见，来信首个窗口 35–65 分钟，送达后至少再等 2 小时。休眠、专注、聊天、手记或小窗打开、隐藏桌宠时不触发。每条主动小知识只记展示状态。一篇特别感兴趣的帖子可以独立留下阅读记忆，来信只在实际显示后写一次。手帐保存在项目数据目录的 `zhihu-reading.json`。
- 星图中央是人设，四周是当前角色与来源下的真实记忆。用颜色区分类别、大小表现衰减，实线表示固定。详情可更正、遗忘、取消固定、查看来源。收取来信、手动阅读、普通聊天、无模型密钥的记忆指令都走正常 WPF 入口。界面回归渲染了最窄窗口以及测试用例中的来信与阅读记忆。
- 在本机已有知乎连接的临时副本上，通过新版程序集实际发起一次站内搜索，确认返回摘要、原帖链接及可投递的来信候选。试验未写入主人的实际手帐或长期记忆。回归使用独立数据和模拟知乎，覆盖限额、未完成的请求、重复投递、写入恢复以及关闭开关。完整验证从仓库根目录运行 `powershell -NoProfile -ExecutionPolicy Bypass -File .\deskpet\build.ps1 -Test`。
- 参考 OpenBiliClaw 对候选与实际展示的区分。此版沿用现有待机动画，后续可以在阅读开始和完成时切换到用户提供的看电脑动作。[OpenBiliClaw 推荐模块](https://github.com/whiteguo233/OpenBiliClaw/blob/main/docs/modules/recommendation.md)

## v0.6.0 · 长期记忆

- 每份人设从当前配置取得完整身份，普通对话始终带上这份人设。相处回忆、主人的兴趣、读帖摘记和来信随角色隔离。引用知乎的节点还绑定本次知乎连接与所选收藏源。记忆和聊天一起保存在本机的 `companion.json`，共用原有的原子写入，旧格式可以直接打开。
- 本地支持「记住：我喜欢天文」「更正：天文改成摄影」「忘记：摄影」。普通聊天中，明确的兴趣陈述及共同完成的事也可形成记忆。主动要求记住的内容和已送达的信默认固定。未固定的读帖、兴趣、相处回忆和来信分别在 45、90、120、180 天内逐渐变淡。普通节点每个人设最多保留 120 条。
- 聊天按本轮话题召回最多三条，每条摘取正文最多 140 字符、来源最多 44 字符。明确的本地记忆指令无需聊天模型密钥。更正或遗忘后，引用过旧节点的问答从后续上下文移出，主人仍可查看聊天原记录。回归包含旧版数据、真实回环模型请求、固定与到期、身份切走再切回、账号隔离及无密钥操作。
- 参考养鱼插件的按角色召回与手动修改，以及 Iris 的分层记忆、可见关系和遗忘思路。此版以 C# 本地实现，无需为抽取或检索配置额外模型。[dsh-yangyu](https://github.com/YKY0521/dsh-yangyu/blob/main/lib/store.js) · [Iris Chat Memory](https://github.com/leafliber/astrbot_plugin_iris_chat_memory)

## v0.5.1 · 主动同步收藏并识别自然问法

- 用 v0.5.0 发布程序复现了截图里的五种问法。旧版全部落入普通聊天，发给模型的提示还写着当前没有收藏内容。现在问「现在能看到我收藏夹内容吗」会从公开收藏中列出实际条数、最多三个标题、短摘要及官方链接。未连接、没有可显示的收藏、更新失败分别提示相应状态。询问能否访问知乎时会说明当前配置和可用能力。
- 启动、连接和切换收藏夹后主动读取，之后正常情况下每五分钟更新。「设置 → 知乎」显示时间、条数，并提供「立即同步」。聊天的「刷新我的收藏夹」也可立即检查。只读当前选定来源，最近收藏最多 20 条，指定夹最多三页、每页 50 条。后台读取只保留标题、摘要、作者和原帖链接于进程内存，退出后释放。背景同步不调用聊天模型。临时断网可使用标明状态的上次结果，账号更换或不可用的收藏源会清除相应索引，遇限额时延后自动检查。
- 回归覆盖截图的原话、模型上下文、后台定时读取、新增与移除、分页边界、合并并发读取、立即同步、断开和关机。额外使用本机已有连接，从新版程序集启动后台同步，在独立临时聊天记录中验证截图里的三种收藏问法各自返回了真实原帖。只核对数量和来源，日志不保留账号标识、标题、链接或密钥。

## v0.5.0 · 连接知乎、浏览收藏和推荐原帖

- 使用项目内知乎官方 Skill 0.7.5 的 HTTP 契约，在 WPF 中接入四个只读接口。`GET /api/v1/user/favlists` 列公开收藏夹，`/api/v1/user/favlist_contents` 分页读取夹内帖子，`/api/v1/user/collections` 取近期收藏，`/api/v1/content/zhihu_search` 搜公开帖子。各请求只发给知乎开放平台，带 Bearer Access Secret 和秒级时间戳。每个用户在本机填个人 Access Secret。多人网站登录所需的 OAuth 留待需要时实现。[官方用户接口](../zhihu-cli-skill/zhihu/references/user-api.md) · [官方搜索](../zhihu-cli-skill/zhihu/references/http-api.md)
- 「设置 → 知乎」连接成功后可以选择收藏夹、直接翻页、打开来源或断开。个人密钥复用 DPAPI 和原子文件替换。聊天和待机使用的收藏快照缓存在内存中五分钟，切换账号和文件夹会取消旧读取并清缓存。看收藏界面跟随服务端分页位置。聊天内关键词查找设定了最多三页的预算。保留原帖带溯源参数的地址，按帖子类型和编号去重。客户端及界面在本项目以 C# 实现。参考 [知乎搜索插件](https://github.com/momowsd/web-search-zhihu-insite)、[zhihu-memory](https://github.com/hayshn05-lab/zhihu-memory) 和 [OpenBiliClaw](https://github.com/whiteguo233/OpenBiliClaw)。
- 小窗和完整聊天共用收藏查找、站内搜索、按题推荐入口。需要模型挑选时仅发送关键词及少量候选摘要，模型只选编号。界面从官方结果取真实标题、作者、摘要和链接。当前聊天模型无可用密钥或选帖失败时回退到官方候选。待机推荐用收藏标题发现相近内容，排除本次读到的收藏，优先展示本次启动尚未展示的候选，无结果时复用旧版日报与精选卡。长期记忆留到下一迭代。
- 测试覆盖四种官方请求的 HTTP 形态、分页、业务错误、真实出处、DPAPI 重启和账号隔离，亦覆盖真实 WPF 窗口的连接、看收藏、翻页、聊天来源、待机推荐和断开。已对公网收藏夹接口发出一次无凭证请求，收到 HTTP 200、业务码 20001（鉴权失败）。认证后的数据和聊天选帖在本机以契约模拟及回环服务验证；真实用户收藏以应用内的连接和读取结果为准。

## v0.4.3 · 完整待机动画

- 本版使用固定镜头的洋红底 `video(2).mp4`。导出完整的 124 帧，保留 24 fps 和约 5.17 秒时长。透明 WebM 留作原尺寸的预览和中间素材，桌宠用 Windows 自带的 WPF/WIC 解码内嵌剪辑，在透明窗体上合成。剪辑为 360 × 384 的 JPEG XR 帧（保留 Alpha），统一裁去两侧空白，再整体缩小。首帧用作尚未解码、休眠时的静态立绘。
- 新动作先生成固定画布、固定镜头、前后回到同姿势的无声源视频。人物、刘看山和发梢四周留出余量；只有原视频没有真实 Alpha 时才用洋红纯底抠像。下列命令由仓库根目录执行，需要 Python、NumPy、OpenCV 和带 libvpx 的 FFmpeg/ffprobe。裁切参数是此素材的 `x,y,width,height`，换视频后按所有帧的 Alpha 边界核对再使用。

  ```powershell
  python .\deskpet\tools\key_idle_video.py 'video(2).mp4' .\deskpet\design\idle-video-trial\idle-full.webm
  .\deskpet\tools\pack_idle_video.ps1 -Source .\deskpet\design\idle-video-trial\idle-full.webm -Output .\deskpet\art\idle-motion.zip -Poster .\deskpet\art\idle.png -Width 360 -Crop 56,0,720,768
  ```

- FFmpeg 和 ffprobe 未加入 PATH 时，抠像脚本可用 `--ffmpeg`、`--ffprobe` 指定路径，打包脚本对应参数是 `-Ffmpeg`、`-Ffprobe`。导出后用浅、深两种底色检查发丝和脚部，原速看首尾衔接，再跑 `python -m unittest discover -s deskpet/tests -p test_key_idle_video.py` 与 `powershell -NoProfile -ExecutionPolicy Bypass -File .\deskpet\build.ps1 -Test`。普通 Windows 构建和用户运行使用仓库内已导出的资源。

- WPF 回归核对了每一帧的 Alpha、角色和玩偶的动作、首帧与静态立绘的一致性，以及休眠、托盘隐藏、退出时停止动画。素材打包回归用 `powershell -NoProfile -ExecutionPolicy Bypass -File .\deskpet\tests\test_pack_idle_video.ps1`，覆盖透明 VP9 打包成功，以及拒绝不透明视频时保留已有输出。运行时剪辑约 11.2 MB。需要重做 v0.4.2 的局部帧时，从对应标签检出后运行当时的 `prepare_art.py`。

## 知乎接入与记忆 · 调研记录

- 官方 Skill 0.7.5 的 `me favorites recent`、`me favorites lists` 和 `me favorites items` 以开放平台 Access Secret 读取所属账号公开范围的收藏。收藏夹列表一次最多 50 个且无分页，近期收藏是无分页的快照，收藏夹内容根据 `IsEnd` 与 `NextOffset` 翻页。授权评委自己的账号需要参赛应用 OAuth 和后端，同时传 Access Secret 与该用户的 OAuth token。OAuth 实测曾缺少 `state` 回传，正式集成前需核实平台当前协议。官方搜索和问题回答接口提供摘要及出处。 [官方 Skill](../zhihu-cli-skill/zhihu/SKILL.md) · [用户数据 API](../zhihu-cli-skill/zhihu/references/user-api.md) · [黑客松 OAuth](../zhihu-cli-skill/zhihu/references/hackathon-oauth.md) · [OAuth 协议](../zhihu-cli-skill/zhihu/references/oauth.md)
- 知乎搜索参考 [momowsd 的 DeepSeek Harness 插件](https://github.com/momowsd/web-search-zhihu-insite/blob/main/src/index.ts)。收藏同步参考 [zhihu-memory](https://github.com/hayshn05-lab/zhihu-memory) 的 SQLite 数据结构、URL 去重、多收藏夹归属和同步状态。主动推荐参考 [OpenBiliClaw](https://github.com/whiteguo233/OpenBiliClaw/blob/main/docs/modules/recommendation.md) 的候选评分、反馈和曝光去重。`Zhihu-Collections-MCP` 的私密收藏依赖本地 Cookie 文件，赛事版应以官方授权范围为准。 [私密收藏项目](https://github.com/JasonJarvan/Zhihu-Collections-MCP)
- 长期记忆参考 [dsh-yangyu](https://github.com/YKY0521/dsh-yangyu/blob/main/lib/store.js) 按角色隔离、关键词有限召回和手动改删。首版可保留当前聊天回放，在项目数据目录单独保存少量可查、可改删的偏好。收藏是带出处的兴趣线索，用户主动给的反馈权重更高。后续需要跨长对话摘要或语义检索时再比较 [Iris Chat Memory](https://github.com/leafliber/astrbot_plugin_iris_chat_memory) 和 [Mem0](https://github.com/mem0ai/mem0)。
- 下一迭代建议先用官方接口验证本人公开收藏，再做带来源的主题推荐和记忆，最后用黑客松 OAuth 验证评委账号授权。后端本轮停留在调研阶段。

## 洋红底完整待机视频 · 播放试验

- 输入是仓库根目录的 `video(2).mp4`。按完整画布和原始时序对全部 124 帧抠洋红底、抑制边缘色溢，输出 `deskpet/design/idle-video-trial/idle-full.webm`。832 × 768、24 fps、约 5.17 秒，VP9 带 Alpha，仅含视频轨。桌宠应用版本仍为 v0.4.2。
- 在本机 Chromium 内核浏览器中用两个底色检查桌宠大小的观感，验证 HTML video 原速循环和解码帧透明度。两侧透明，发丝有半透明边缘，刘看山的黑色五官和脚仍可见。鞋底稳定，头顶部分帧触边，末帧回到首帧有轻微姿势差。
- 复现命令为 `python deskpet/tools/key_idle_video.py "video(2).mp4" deskpet/design/idle-video-trial/idle-full.webm`。工具依赖 NumPy、OpenCV、带 libvpx 的 FFmpeg 及 ffprobe；可用 `--ffmpeg` 和 `--ffprobe` 指定路径。色键测试命令为 `python -m unittest discover -s deskpet/tests -p test_key_idle_video.py`。本次交付是独立的完整动作样片；将 WebM 播放器接入 WPF 桌宠另行开发。

## v0.4.2 · Q 版无声待机与切换窗口置顶

- 在仓库根目录找到本次指定的 `Q版.png`（1312 × 1200，RGBA）和 `video.mp4`（832 × 768，24 fps，8 秒，含音轨），对照人物、姿势和独立站在左侧的刘看山确认匹配。原视频为黑底，头发边缘带压缩杂色，个别帧裁到脚。用 PNG 提供透明底图，把视频表情对齐后导出局部帧，EXE 只携带处理好的图像。
- 点击区按 Q 版构图重做。点左侧看山出现爱心并打开知乎知识卡，点右侧人物聊天。窗口收起、休眠及退出会解除待机动画时钟；唤醒后继续使用 Q 版。
- 旧版只在创建窗口和切换菜单选项时写置顶。原生层级改变时，WPF 属性仍可能为真。现在监听前台切换及桌宠自身的原生层级变化，并在需要时用不激活窗口的方式恢复，同时照顾自家小窗的先后次序。取消置顶和隐藏桌宠会解除监听。
- 输出底图 452 × 512；37 帧共用 183 × 123 的表情更新区，12 fps，循环 3.08 秒。按相同配方检查首尾与底图吻合，另从 WPF 程序集重绘全部帧，验证首尾逐像素相同。可以在 `deskpet/design/q-idle-v0.4.2.gif` 查看循环。完整回归含动画状态及两个真实 Windows 进程的原生层级与焦点验证；使用隔离测试桌面，未驱动真实 Codex 窗口。

## v0.4.1 · 小聊天窗图标与简体圆体

- 按用户截图复查，旧版小窗给提示和实际输入指定了正文字体，窗口的幼圆未应用到这两处。本次两处都使用同一款常规字重的圆体，完整对话继续使用正文字体。
- 核对字体字形表后选用寒蝉全圆体，原版覆盖 GB2312 的 6,763 个汉字，包含“说点什么…”和“陪我读一会儿书吧”。试选的 Huninn 缺少“说、读、书”等常用简体。保留寒蝉字体原文件和 OFL 1.1 许可证。上游提交为 `46dda16`。[寒蝉全圆体](https://github.com/Warren2060/ChillRound)
- 小窗底部改为四枚独立矢量图标，分别对应语音、完整记录、设置、收起。右侧纸飞机在发送时切换成停止按钮。WPF 回归覆盖按键顺序、悬停提示、听写状态、取消后恢复草稿、换行增高及窗口导航。
- 对照图位于 `deskpet/design/mini-chat-v0.4.1.png`。以相同的 248 DIP 窗宽、192 DPI 离屏渲染新旧 EXE，分别截取空窗和输入示例。新版初始高 82 DIP。字体随 EXE 嵌入，独立窗口也能解析字体资源；发布目录附作者的许可原文。构建回归结束后清理本次嵌入字体的临时测试 EXE。

## v0.4.0 · 蓝格手帐主窗与桌宠小窗

- 用户选定 A「蓝格手帐」方案。本版将主窗口改成奶油纸、浅蓝方格、装订环和五枚彩色书签的手帐布局，使用幼圆标题和微软雅黑正文，保留聊天、待办、专注、三子棋、设置五页。
- 待办、专注、天气都增加靠近桌宠的紧凑小窗。待办支持快速添加、勾选和草稿保留，专注支持开始、暂停、继续并在收起后继续计时，天气小窗显示地点、气温、天气图标、来源和当地时间。三个小窗都能跟随桌宠移动，按 Esc 收起，点 **↗** 展开完整页面。
- 点击刘看山的抱紧动画继续使用上一版的 GIF 资源。天气小窗复用已有定位、缓存和查询结果，不重复联网。收藏夹读取和推荐功能仍按计划留到后续版本。
- 本版没有调用生图 API，界面图形由 WPF 绘制，用户提供的立绘和 GIF 作为嵌入资源。
- 实际导出的预览位于 `deskpet/dist/grid-ui-preview/` 的 `journal.png`、`agenda.png`、`focus.png`，天气预览位于 `deskpet/dist/weather-pocket-preview.png`。完整 `build.ps1 -Test` 已通过，包括发布回归测试。
- 交付预览按相同逻辑像素比例拼在 `deskpet/design/blue-grid-live.png`，使用示例待办与模拟天气。导出轻窗时纳入整个客户区以保留圆角和阴影。从独立天气详情点 ↙ 会回到当前桌宠旁，收起已经打开的便笺或手记。离线测试覆盖详情切到聊天、待办、专注和手记再收回的四条路径。

## 美术提案 · A 方案已选定

- 三张 1500 × 1000 的 PNG 位于 `deskpet/design/concepts/`，均已解码校验并检查缩略图。A 蓝格手帐用浅色方格、书签和幼圆；B 看山邮局用航空信封、玩偶邮票和暖红标题；C 星夜放映室用夜蓝底、月光线描和华文楷体。样稿直接使用当前人物素材与本机字体，只交付渲染图。
- 各稿保留聊天、待办、专注、三子棋、设置五项主导航，并画出独立的待办、天气和专注小窗。用户已选中 A 方案，本轮已把主窗口和轻窗接入实际功能。点击看山的动画继续沿用上一版实现。

## v0.3.2 · 点击看山抱紧玩偶

- 用户提供 `meishu/baojinwanou.gif`，共 8 帧，原素材以闭眼结束。把 GIF 原样嵌入 EXE，使用 WPF 离散关键帧，以每帧 80 毫秒收拢，在第 8 帧停留 240 毫秒，再反向展开。总时长 1.36 秒，恢复原来的待机立绘。裁框固定，脚底位置和桌面窗口尺寸保持一致。
- 点击玩偶仍触发知乎小知识；点击身体其余区域仍可聊天。连续点击会重播，睡眠、隐藏和退出会停止动画。HoverTests 验证命中范围、实际 WPF 播放、重播、睡眠中断与待机复原；发布测试也会从 Git 取回原 GIF 并嵌入产物。

## 2026-11-24 · v0.3.1 · DeepSeek 路由与项目内数据

- 复现 v0.3.0 截图：在旧「知乎直答」配置只改模型名时，试聊仍会发给 `developer.zhihu.com`；保存失败则发生在两个 AppData 目录的写入阶段。截图中的 401 不能说明 DeepSeek 账户的有效性。
- 新装默认进入「DeepSeek 官方」。旧版内置知乎配置首次升级后会选中独立的 DeepSeek 配置。已实际配置好的 DeepSeek 服务可复用，原知乎账户、人设、历史和自定义服务继续可用。知乎和 DeepSeek 官方地址与模型配错时，保存、试聊和正式发送都会在本地拦截。密钥提示、试聊结果和保存提示显示实际目标服务。
- 项目 `releases/v*/` 和 `deskpet/dist[/v*]/` 下的 EXE 共用仓库根 `data/`；独立 EXE 用身边的 `data/`。首次运行按文件导入旧数据，优先使用 v0.3.0 已采用的恢复聊天文件。项目中已有的数据、原 AppData 文件都保留。Git 忽略整个 `data/`。同一 Windows 用户继续使用 DPAPI 密钥。
- 如果旧源文件不可读或旧聊天库损坏，先导入其它可读项，再列出失败项。使用者可选择从项目目录继续，或退出后重试；无法写入项目目录时单独报告目标错误。
- 新增 ProviderTests、ProjectStorageTests，更新 WPF 接口页与服务回归。覆盖 v0.3.0 升级、独立密钥、自定义接口、聊天记录、跨版本共享目录、迁移中断和重复启动。用编译后的桌宠和独立临时配置，将明确无效的测试凭据发送至官方聊天端点，获得 `api.deepseek.com HTTP 401`，核对了实际发送目标和应用内提示。有效响应解析和历史写入使用本地模拟服务验证；未使用用户的真实密钥或聊天记录。[DeepSeek 官方模型表](https://api-docs.deepseek.com/zh-cn/quick_start/pricing)

## 2026-11-24 · 改用 Git 管理版本

- 仓库根目录为 `D:\heikesong`，主分支为 `main`。历史标签 `v0.2.0` 和 `v0.3.0` 分别从当时发布的、经 SHA-256 核对的源码包导入；这两个提交的日期是导入时间。当前开发树接在 v0.3.0 后面。本次是开发流程变更，沿用应用版本号。
- Git 跟踪源码、测试、构建与美术脚本、人设、两张美术输入图和应用实际嵌入的素材。立绘原图已移入 `meishu/`，导图脚本随之更新。参考项目、候选素材、运行数据、密钥、构建产物和现有本机发布包由 `.gitignore` 排除。
- 一次可验证的改动对应一笔提交。发布时给已测试的 commit 打版本标签；构建脚本从该 commit 导出源码并构建 EXE。新增 `ReleaseTests.ps1` 覆盖在独立 Git 工作树中打包、标签错误、未提交改动、排除本地文件、校验和及重复发布。
- 接续开发先看 `git status --short` 和 `git log -5 --oneline --decorate`。布局、交互选择和用户验收留在主对话；需要独立开发的功能可在短期分支与独立工作树中完成，合回后从主线统一测试。
- 验证结果：两个历史标签的全部 Git 文件内容与对应原始 ZIP 逐项吻合（30 和 37 项）；移动后的源图重新导出的三种素材像素一致；七组应用回归和新增的 Git 发布测试通过。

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
