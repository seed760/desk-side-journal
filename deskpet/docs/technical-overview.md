# 知乎娘桌宠技术文档

适用版本 v0.42.0。这份文档写给第一次接手代码的人。如果只想使用桌宠，可以直接看[使用手册](../README.md)。

## 跑起来

开发机使用 Windows、.NET Framework 4.8、Windows PowerShell 和 Git。内置网页和两个网页版小游戏需要 Microsoft Edge WebView2 Runtime。跑小游戏的脚本测试还需要 Node.js。仓库自带 WebView2 SDK、动作和背景音乐；正常构建直接使用这些成品。OpenFilm 可以用来剪辑宣传片，编译桌宠时无需启动它。

```powershell
powershell -NoProfile -ExecutionPolicy Bypass -File .\deskpet\build.ps1 -Test
```

在仓库根目录运行。脚本调用 .NET Framework 的 C# 编译器，将图标、手记字体和界面音效等资源编入 EXE。版本来自 ReleaseInfo，并核对 Windows 清单。输出目录为 `deskpet/dist/v0.42.0/`。复制给另一台机器时保留整个目录，尤其是 `bgm/`、`motions/`、`minigames/`、WebView2 DLL 和 `runtimes/`。改动看山快跑或它的启动入口时，在命令末尾追加 `-IncludeKanshanRun`。[构建脚本](../build.ps1) · [版本](../src/ReleaseInfo.cs)

## 从窗口到一条回复

1. **启动。** 程序先确定存档位置和本次启动的实例。普通启动使用主档案；带 `--branch` 的启动只进入指定副本。桌面上已经有同一份手记在运行时，再开会唤回它。新用户先看到初识界面，之后才出现人物和手记。[程序入口](../src/App.cs) · [存档定位](../src/ProjectStorage.cs)
2. **收到输入。** 手记聊天页和桌边小窗共用同一个服务。当前人设、允许回看的历史、对话摘要和本轮获准附带的资料会一起组成模型请求。例如问「今天有什么待办」，可用的是当前手记里的任务和北京时间。不同的用量档位会改变模型能看到的材料或可调用的工具。[聊天主流程](../src/CompanionService.cs) · [各档实际行为](model-usage.md)
3. **查资料。** 模型需要打开网页、找图或回忆时，会交回工具名和参数。桌宠执行相应操作，把实际结果交回后，模型再组织回答。模型访问公开网页、经授权访问知乎，以及用户亲手打开外站网页，有各自的浏览环境。手记里点一个普通链接无需请求模型。[工具调用](../src/ChatToolConversation.cs) · [公开网页](../src/PublicWebsiteSession.cs) · [用户手动打开网页](../src/ExternalWebLink.cs)
4. **回复落盘。** 一条回复可以分成多个气泡。消息时间、可见的出处和图片随存档保存。聊天也可以产生心情、口吻和关系判断。桌宠把结果用于状态和表现，下次对话再读取这些状态。主动来信有独立的开口机会，角色可选择沉默。[气泡拆分](../src/ChatReplyBubbles.cs) · [日常亲密度](../src/DialogueBond.cs) · [主动来信](../src/OpportunityConversation.cs)

## 记忆、压缩与约定

聊天原文落在本机。模型每轮实际收到的是本次请求中送出的内容。桌宠可以把较早的对话按话题压成几条短记，给最近的原话留出空间。手动点发送按钮旁的蓝色圆环，可以先预览要整理的范围，再决定是否执行。确认整理会用模型，预览在本机完成。查看旧聊天仍可翻原话。[手动压缩](../src/ManualCompaction.cs) · [窗口与摘要](memory-and-recall.md#current-compaction)

以「以后回这句话时留一个空行」为例，压缩时模型可以从即将移出的原话里挑出双方确实形成的约定。后续聊天可携带约定短句，再按需要展开日记和原话。日记、检索时找到的原消息、长期影响说话方式的约定各有用途。它们如何关联、何时复核、每轮带多少，都列在专项说明里。[约定与压缩](agreement-and-compaction.md) · [日记查询工具](../src/DiaryChatTools.cs)

## 数据放在哪里

| 内容 | 存放位置或读取方式 |
| --- | --- |
| 聊天、人设、日记、约定、接口配置 | 当前存档的 `companion.json`。对话可在本机读取，接口密钥由当前 Windows 用户的 DPAPI 加密。 |
| 图片、个人头像 | 当前存档下的 `chat-pictures/` 和自选头像文件。备份或复制对话要同时保留图片。 |
| 阅读档案、用量回执 | `reading-archive.sqlite3` 和 `model-usage.sqlite3`。通过 Windows 内置 SQLite 读取。用量回执记录服务商实际返回的用量。[阅读档案](../src/ReadingArchive.cs) · [用量账本](../src/ModelUsageLedger.cs) |
| 任务、音量和桌面偏好 | 待办保存在 `agenda.json`，音乐播放、曲目勾选和每曲音量等偏好随 `desktop.json` 保存。 |
| 测试分支 | 在主存档的 `branches/分支名/` 下有独立一份文件。可与主档案同时打开。分支如沿用同一把模型密钥，调用会计入同一服务商账号的账单。 |

从项目的构建目录运行时，主存档在仓库根的 `data/`。搬到其他可写目录时，使用便携程序自己的数据位置。实际路径以「设置 → 接口」显示为准。复测或对外演示可用新存档，只想隔离一次压缩实验则可以使用当前聊天的副本。[路径规则](../src/ProjectStorage.cs)

## 媒体、小游戏与权限

桌宠从本地动作包取帧，等待模型回复时可以独立播放思考循环。MP3 背景音乐由 WPF 的 MediaPlayer 播放，界面音效有自己的音量。曲目随程序构建复制到 `bgm/`。音乐总音量和单曲音量相乘，例如总音量 40%、这首 50%，最终使用 20%。试听时暂停背景声，试听结束后恢复播放状态。[动作播放器](../src/MotionPlayer.cs) · [音乐播放器](../src/NotebookMusic.cs) · [界面音效](../src/InterfaceAudio.cs)

三子棋使用本机逻辑。看山快打和看山快跑由 WebView2 打开项目中的游戏文件，结算结果回到桌宠商店的钱包。小游戏结算、背景音乐、星图渲染和打开设置都在本机完成。需要逐项核对模型用量时，到「设置 → 用量」查看。[小游戏窗口](../src/ArcadeWindow.cs) · [钱包](../src/GameWallet.cs) · [模型用量清单](model-usage.md)

## 维护与发布

修复后从实际入口复现一次，再运行主线回归。涉及联网或模型时，区分本机模拟验证和真实服务回执。更新版本号、Windows 清单、使用手册、功能用量清单及工作日志。对外发布用已测试的 Git 标签构建，再核对下载包中包含运行资源及相应许可。上传命令、账号设置和首次发布的核对项在[发布清单](companion-roadmap.md#github-publish)，资源适用范围见[授权说明](asset-licenses.md)。
