# 知乎娘桌宠 v0.3.0

Windows 桌面上的学习伙伴，抱着刘看山陪你聊天、记待办、计时专注、下三子棋，也会偶尔捎来一条知乎小知识。

## 启动与切换版本

本机已有的 v0.3.0 可从 `releases\v0.3.0\ZhihuDeskPet-v0.3.0.exe` 启动。从 Git 新检出项目时，在仓库根目录运行 `.\deskpet\build.ps1`，再打开脚本打印的 EXE。如果旧版还在运行，先右击 Windows 通知区域里的桌宠头像，点「退出桌宠」。

上一个可运行版本已归档为 `releases\v0.2.0\ZhihuDeskPet-v0.2.0.exe`。要回退，退出当前版本，再启动旧版。两个版本各自带有源码压缩包和 SHA-256 校验清单。

## 桌面操作

- 点人物身体打开小聊天窗。输入从一行自动长到五行，Enter 发送，Shift + Enter 换行，Esc 收起。点记录按钮可看完整回答。
- 鼠标移到桌宠上，会出现按钮和快捷键。L 聊天、D 待办、F 专注、G 下棋、W 天气、Z 睡觉或叫醒。键位被占用或正在别处打字时，仍可点按钮。
- 右击人物可以调整大小、置顶、散步和朗读。聊天窗支持一次中文听写，识别结果先放进草稿。

## 接入 DeepSeek

1. 右击人物，打开「模型、人格与记忆 → 接口」，点「＋ 新建」。新建配置会自动填入「DeepSeek 官方」的服务地址 `https://api.deepseek.com` 和模型名 `deepseek-flash`。也可自行编辑，或选知乎直答模板。
2. 填入自己的 API Key，点「试聊一句」。桌宠会用表单中的地址、模型和密钥发送一条固定短消息，按服务商标准计费；收到回复后会显示原文。此步骤不发送人设或聊天记录。
3. 点「保存并使用」，再点人物身体聊天。正式聊天会把当前人设、最近对话和这次输入发给选中的模型服务。记忆按人物隔离，每次最多回放最近 12 轮、12,000 个字符。

已有配置可直接选择。密钥框留空会保留这份配置的原密钥。知乎直答使用自己的 Access Secret，默认模型是 `zhida-fast-1p5`。[DeepSeek 模型文档](https://api-docs.deepseek.com/zh-cn/quick_start/pricing)

## 看山的小知识

桌宠空闲约一分钟后会分享一条带作者的小知识。点卡片右下的蓝色 **↗**，默认浏览器会打开对应的知乎原回答或文章。想立即演示，点她怀里的刘看山，或右击人物选「看山的小知识」。

两次自动分享至少相隔 12 分钟。睡眠、专注、聊天或打开面板期间会暂停推送。卡片停留约 22 秒，把鼠标移到卡片上可以慢慢读。右键菜单里的「待机时分享小知识」可以关闭自动分享。

首包有五条核对过出处的知识卡。应用会从知乎日报公开内容补充卡片，仅展示能对应到原帖的内容。断网可读内置卡和缓存；打开原帖需要联网。当前内容来自公共来源，个人收藏夹尚未接入。[知乎日报](https://daily.zhihu.com/)

## 自动天气

悬停后按 **W**，或点「天气」，打开即查询。桌宠优先读取一次 Windows 位置，把经纬度舍入到小数点后一位后交给 Open-Meteo。设备暂时没有定位结果时，会尝试用 ipwho.is 估算出口网络所在城市；Windows 明确拒绝位置权限时，直接展开手动选城。使用代理时，网络估算有可能落在代理所在城市。

天气卡显示气温、天气状况、位置来源和更新时间。断网时如果有上次成功的结果，会带时间显示。窗口内也可刷新或手动选择城市。[Open-Meteo](https://open-meteo.com/) · [ipwho.is](https://ipwho.is/)

## 本地数据与回退

通常保存在 `%LOCALAPPDATA%\ZhihuDeskPet`。接口、人设和按人物保存的对话共用 `companion.json`。API Key 使用当前 Windows 用户的 DPAPI 加密，对话以明文保存在本机。待办、专注进度、桌宠偏好和天气另存。

如果系统拒绝写入原聊天目录，新版会把当前聊天配置、人设和已有历史一同保存到 `%LOCALAPPDATA%\ZhihuDeskPet-Recovery\companion.json`，并在后续启动时继续读取这份数据。「设置 → 接口」底部会显示实际目录。v0.2.0 只读取原目录，因此回退后看不到仅保存在备用目录里的新对话；再启动 v0.3.0 可以继续使用它们。

## 构建、测试与 Git 版本

Windows 上使用 .NET Framework 4.8、Windows PowerShell 和 Git。从仓库根目录运行以下命令。

```powershell
.\deskpet\build.ps1          # 本地构建，输出 deskpet\dist\v0.3.0\ZhihuDeskPet.exe
.\deskpet\build.ps1 -Test    # 构建并运行回归测试
git log --oneline --decorate -5
git diff v0.2.0 v0.3.0 -- deskpet/src
```

日常修改、相关测试和工作日志一起提交到 Git。用 `git show <提交号>` 查看一次改动，用 `git revert <提交号>` 把撤销也记录成一笔新提交。历史版本可通过 `git tag --list` 查找。

正式出新版时，同步更新 `deskpet/src/ReleaseInfo.cs`、`deskpet/app.manifest` 和说明，通过测试并提交。给这笔提交打与产品版本相同的标签（例如下一个补丁版为 `git tag -a v0.3.1 -m "v0.3.1"`），然后在干净工作树运行 `.\deskpet\build.ps1 -Release`。脚本从标签对应的 Git 源码构建并测试，导出 EXE、源码 ZIP 和校验和到本机的 `releases/`，已有发布目录会保留。

两张选用的原图位于 `meishu/`。导出的立绘、头像、图标也纳入 Git，因此从干净检出构建 EXE 就有完整素材。重新运行 `python deskpet/tools/prepare_art.py` 导出素材需要 Pillow。

交互设计参考了开源桌宠 dsh-pet。本项目独立实现 C# WPF 界面和服务。参赛材料应保留美术底稿并注明素材与交互参考来源。[dsh-pet](https://github.com/PC2005-cloud/dsh-pet)
