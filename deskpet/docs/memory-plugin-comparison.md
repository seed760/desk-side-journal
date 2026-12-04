# 一段聊天怎样一直聊下去：六个记忆项目的源码对照

核对日期为 2026 年 12 月 4 日，桌宠基线为 v0.28.2。本文核对上游源码、默认设置和实际入口，链接固定到阅读时的提交。没有在桌宠中安装或运行这些插件。文中的书签对话是用来比较设计的例子。

## 先澄清“单会话”

我赞成每份人设维持一段可持续的对话，上次聊了一半，今天打开还能接着说。前面如果让你觉得“每发一条都开了一个新的用户会话”，那句话说错了。**桌宠已经把同一人设的问答写在同一份历史里。缺的是历史变长以后，仍能接住老话题的能力。** 目前每次回答重新挑最近最多 12 轮、合计 12,000 字符的前文，再从星图选最多 3 颗星。旧话挪出这段范围时，不保证已经整理成摘要，模型也没有一个能搜索全部聊天原文的工具。[当前聊天入口](../src/CompanionService.cs) · [当前上下文与缓存实测](memory-and-recall.md)

**持续一段会话，仍然可以一条消息发一次 API 请求。** 当前使用的 DeepSeek 聊天接口要求应用带上这次要延续的内容。维持同一个网络连接、给本地记录起一个会话编号，都不能让服务端自动补齐昨天的话。我们可以让桌宠保存“聊到哪儿”的状态，近期原话多留一些，等逼近所用模型的可用输入预算再整理较早部分。这样你说第 13 轮时，程序不会仅仅因为轮数到了就丢掉第 1 轮的线索。缓存可以省重复计算；缺了的线索，要靠续谈摘要或查原话来补。[DeepSeek 官方多轮接口](https://api-docs.deepseek.com/zh-cn/guides/multi_round_chat) · [官方前缀缓存](https://api-docs.deepseek.com/zh-cn/guides/kv_cache)

下面把**蒸馏**理解为“从一段原话里整理出值得留下的东西”，把**召回**理解为“现在需要什么，从已经存下来的资料里找回来”。两件事可以独立：哪怕一段话当时没被认定重要，以后仍有理由回去找原句。

## 1　插件 3 · AstrBot Private Companion：记住两个人之间还悬着什么

**它确实有记忆，而且跟桌宠的陪伴目标最接近。** 这次读到的 7.5.2 有私聊事实、共同经历、习惯和整理流程。作者也明确区分内置能力与深度长期回忆：主插件提供基础事实与近期经历，推荐配套安装独立的「我会牢牢记住你」。配套插件接手模型侧的记忆表达后，主插件自己的事实和经历仍可继续记录。把两者都算作主插件开箱自带，会高估它。[作者说明](https://github.com/menglimi/astrbot_plugin_private_companion/blob/bf3fe08ef455234c4b1445298a18b240691260f2/README.md#L61-L74) · [记忆交接](https://github.com/menglimi/astrbot_plugin_private_companion/blob/bf3fe08ef455234c4b1445298a18b240691260f2/companion_v2/memory/context.py#L122-L156)

整理一段共同经历时，它从上次整理到的位置往后取，保留谁说的、什么时候说的。在符合条件的反思任务中，默认可按新增 8 条消息或经过 90 分钟来判断要不要处理，还会检查新材料够不够。它专门提醒整理模型：用户说过的话可以支持用户事实；角色的回复可以说明她当时的想法；发送调用返回只能证明程序发过。例如她说「明天把蓝签夹进去看看？」只能记作她自己的提议。用户回答「好，明天试试」才多了一层双方约定。普通私聊开始前，可把固定事实、与这句话相关的共同经历或其他事实挑出来。[整理片段与新消息门槛](https://github.com/menglimi/astrbot_plugin_private_companion/blob/bf3fe08ef455234c4b1445298a18b240691260f2/companion_v2/memory/episodes.py#L39-L64) · [覆盖到哪里才继续](https://github.com/menglimi/astrbot_plugin_private_companion/blob/bf3fe08ef455234c4b1445298a18b240691260f2/companion_v2/memory/episodes.py#L202-L258) · [普通聊天如何取资料](https://github.com/menglimi/astrbot_plugin_private_companion/blob/bf3fe08ef455234c4b1445298a18b240691260f2/astrbot_host/core_reply_context.py#L380-L436)

**最适合抄作业的是“还有没有下文”这个问题。** 插件把未完话头留作可选材料，记录上次何时追问。用户后来回复时，模型可以把它结束、更新或保留。举例说，知乎娘昨晚问书签夹进去好不好看，今天用户只问天气，两件事可以同时成立：她仍有点期待，也自然地先回答天气。配套插件甚至有单独的情绪状态，把愉快程度、激动程度和心里还挂着的事按不同速度平复。值得学的是区分“谁说了什么”“有没有得到回应”；桌宠已经有五项心情，没必要再叠一套分数。[未完话头和第一次后续回应](https://github.com/menglimi/astrbot_plugin_private_companion/blob/bf3fe08ef455234c4b1445298a18b240691260f2/companion_v2/conversation/open_items_context.py#L13-L63) · [配套记忆插件](https://github.com/menglimi/astrbot_plugin_memory_companion/blob/65b63ef9c67972ce101aef362a4d5509476a7114/README.md) · [配套的情绪计算](https://github.com/menglimi/astrbot_plugin_memory_companion/blob/65b63ef9c67972ce101aef362a4d5509476a7114/core/emotion_state.py#L39-L52)

## 2　星汐 · dsh-xingxi：让日记能翻回当时的聊天

它有三种可以读的材料：按日期组织的原始对话、模型写的日记、按主题分章的记忆卡。用户手动“拾星”或启用定时整理后，它记下处理到哪一天、哪一段，下次继续。模型也有 `xingxi_read` 工具，可以先翻目录，按日期、文件或关键词找，再看命中位置附近的原话。打开星图本身不会让模型自动通读这些资料。[整理入口和工具](https://github.com/Yuuyuko-uu/dsh-xingxi/blob/e404444a5cf7e6e2862d42bd44d4b69c2c509cdc/index.js#L3730-L3753) · [怎样读目录和文件](https://github.com/Yuuyuko-uu/dsh-xingxi/blob/e404444a5cf7e6e2862d42bd44d4b69c2c509cdc/index.js#L3863-L3899)

星图、档案和时间线是同一批资料的不同看法。用户点星可以读内容、改文，记忆卡还可以删除。视觉上的连线与亮度有展示规则，不能直接解释成模型认为两件事因果相关，或她多珍惜你。它找词主要靠字面匹配：你问「蓝签」，原话只写「那张歪角的纸」，有可能搜不到。**桌宠最该借的是能从漂亮的星一路翻回日记和原话**；然后给模型一次换词或按日期再找的机会。[图的绘制](https://github.com/Yuuyuko-uu/dsh-xingxi/blob/e404444a5cf7e6e2862d42bd44d4b69c2c509cdc/client.js#L144-L232) · [点星查看和修改](https://github.com/Yuuyuko-uu/dsh-xingxi/blob/e404444a5cf7e6e2862d42bd44d4b69c2c509cdc/client.js#L2301-L2409) · [原话检索](https://github.com/Yuuyuko-uu/dsh-xingxi/blob/e404444a5cf7e6e2862d42bd44d4b69c2c509cdc/index.js#L930-L975)

## 3　鱼的记忆 · dsh-fish-memory：让她自己记，也让人查得清

主聊天模型觉得一句话值得记，可以调用 `remember`，一条只写一件事，附标签、重要度，也可指出它替代哪条旧记忆。比如用户把“夹第 73 页”改成“换到第 79 页”，新值可以接替旧值，保留改过的痕迹。新条目还可以后台扩充检索词。这个设计保留了**当下觉得值得记**的主动性。局限同样具体：模型如果一直没调用写入工具，回合结束的钩子不会替它兜底提炼整段聊天。[模型怎样写入和更正](https://github.com/Yuuyuko-uu/dsh-fish-memory/blob/4ec4855d8733f34f1847356bdb225bc26ceaca0a/lib/index.js#L3929-L3990) · [每轮前后实际做的事](https://github.com/Yuuyuko-uu/dsh-fish-memory/blob/4ec4855d8733f34f1847356bdb225bc26ceaca0a/lib/index.js#L4611-L4651)

回忆由本机结合中文字词、专名、线索是否少见、鲜活度等挑少量材料。若干次跨天重复和重要度会影响一件事能鲜活多久。它可以让不常提的记忆逐渐靠后，也有避免反复往 DSH 中添加相同材料的处理。用户界面有可搜索列表、鲜活度和“最近一次召回”的诊断。它能解释一件事有没有入选、为什么落选；“回复似乎用到了”只是词面近似的估计。**知乎娘的星图值得借这层解释**：点一颗星就能分辨“记下了但这次没找到”“找到了但没放进请求”“已经交给了模型”。星汐适合当展示入口，鱼的这套信息适合放在星星详情里。[筛选及发送](https://github.com/Yuuyuko-uu/dsh-fish-memory/blob/4ec4855d8733f34f1847356bdb225bc26ceaca0a/lib/index.js#L3808-L3843) · [可视化诊断](https://github.com/Yuuyuko-uu/dsh-fish-memory/blob/4ec4855d8733f34f1847356bdb225bc26ceaca0a/lib/client.js#L3947-L4008)

## 4　Prime Memory：事实、经历和对一个人的认识分开整理

一轮结束后，它收取真正的用户和助手消息，排除自己先前塞进去的参考资料。之后分批整理新增内容。第一层抽取单条事实，遇到相似或冲突的旧事实时考虑合并或替代。第二层把有关事实组织为同一件经历。第三层在条件满足时，根据发生变化的经历、上一版用户画像，再更新对用户的认识。这里的画像描述主人；桌宠自己的角色设定另有来源。[收集对话](https://github.com/drscrewdriver/dsh-prime-memory/blob/f3b4cb83b3efcc88b6d424f57e7ed0e8b3aa1182/src/hooks/capture.ts#L329) · [整理经历](https://github.com/drscrewdriver/dsh-prime-memory/blob/f3b4cb83b3efcc88b6d424f57e7ed0e8b3aa1182/src/pipeline/l2.ts#L33-L96) · [更新画像](https://github.com/drscrewdriver/dsh-prime-memory/blob/f3b4cb83b3efcc88b6d424f57e7ed0e8b3aa1182/src/pipeline/l3.ts#L28-L86)

这三层适合回答三种不同的问题。「最后夹在哪页？」要查最新事实和原话；「那天咱俩做书签时发生了什么？」可以看整段经历；「我平时喜欢做什么？」才需要跨多次相处找出偏好。用户只剪过一次纸，直接写成“热爱手作”就跳得太远。Prime 还能自动挑少数相关事实，也给模型查事实、查原话、展开场景的入口。压缩发生后，先前给过的材料可以重新进入候选，解决“程序记得它给过，模型现在却看不见了”的问题。[不同检索入口](https://github.com/drscrewdriver/dsh-prime-memory/blob/f3b4cb83b3efcc88b6d424f57e7ed0e8b3aa1182/src/tools/index.ts#L574) · [压缩后重置已给过的记录](https://github.com/drscrewdriver/dsh-prime-memory/blob/f3b4cb83b3efcc88b6d424f57e7ed0e8b3aa1182/src/hooks/recall.ts#L384)

**先借取回原话和更正事实，再考虑做人物画像。** 这个版本查原始对话依赖 DSH 的独立对话收集器，缺少它会明确报不可用；旧的本地原文检索已停用。桌宠恰好已有长期聊天手记，可以直接给自己的手记做索引。遇到「你当时真说过吗？」就能返回是谁说的、时间和附近几句，也不必为这项能力装一个 DSH。[依赖与失败行为](https://github.com/drscrewdriver/dsh-prime-memory/blob/f3b4cb83b3efcc88b6d424f57e7ed0e8b3aa1182/src/tools/index.ts#L611-L635)

## 5　Mnemon：怎样让一段对话变长，又不把临时资料记成真实经历

**这是六个里面，与这轮“先改连续会话”最直接相干的参考。** 它的默认策略区分了三种材料：每次值得带的少量用户资料和工作记忆、要用时才打开的主题文档、更深的历史证据。查长期材料时，默认第一批最多 4 条；不够的话，模型可以换线索再查，两次合计最多 6 条、4,800 个字符。这样的限制属于它的默认策略，桌宠可以按中文陪伴对话的长度另定。日常聊天不必逢句搜索向量库。[默认分层策略](https://github.com/omdsh-dev/dsh-mnemon/blob/458ca88298e7a2c876c3d124810a56e7426feade/plugins/dsh-mnemon-strategy-default-three-tier/src/strategy.ts#L78) · [首轮与再次查询的预算](https://github.com/omdsh-dev/dsh-mnemon/blob/458ca88298e7a2c876c3d124810a56e7426feade/plugins/dsh-mnemon-strategy-default-three-tier/src/retrieval.ts#L65-L72)

它处理了两个很容易混淆的“装满”。**对话窗口快满**时，它接入 DSH 的基础压缩器，先过滤先前为查资料临时放进对话的记忆快照，再请宿主做摘要。**工作记忆快满**时，是整理已有条目，要求保留固定项、对回原记录，并检查提交时记录有没有被改过。它也会识别未变的快照，避免把同一份材料反复作为新消息塞进宿主的对话。实际发往模型的请求，仍由宿主根据有效上下文组装。[调用宿主压缩器前的过滤](https://github.com/omdsh-dev/dsh-mnemon/blob/458ca88298e7a2c876c3d124810a56e7426feade/src/compaction.ts#L6-L24) · [整理工作记忆](https://github.com/omdsh-dev/dsh-mnemon/blob/458ca88298e7a2c876c3d124810a56e7426feade/src/host/runtime-capacity.ts#L433) · [快照去重](https://github.com/omdsh-dev/dsh-mnemon/blob/458ca88298e7a2c876c3d124810a56e7426feade/src/host/memory-snapshot.ts#L162)

**我们最该借它过滤材料的习惯。** 假设知乎娘查帖时看到网友写“我把蓝签夹在第 11 页”。压缩后写成“主人把蓝签夹在第 11 页”，就是把查回的资料冒充了用户原话。摘要应该保留“她查过哪篇帖、聊到了什么、证据在哪”，用户真的说过的第 79 页仍由用户原话支持。Mnemon 自己支持切换记忆提供方；默认本地长期记忆驱动还需要机器上能找到另装的 `mnemon` 命令。我们的第一版只需学材料分层和压缩入口。[默认本地驱动的依赖](https://github.com/omdsh-dev/dsh-mnemon/blob/458ca88298e7a2c876c3d124810a56e7426feade/plugins/dsh-mnemon-provider-mnemon-native/README.md#L3-L21)

## 6　Hindsight：保留当时的证据，允许后来形成不同看法

你给的目录是 Hindsight 为编程助手写的接入层，真正的记忆引擎在同一个仓库的其他目录。它适配多个宿主，DSH 是其中之一。以 DSH 为例，它借用宿主稳定的会话编号，在新的人类消息到来时按配置补资料，同一条消息内部的多次工具操作不会反复注入。存档时同一段会话对应同一份对话文档；支持增量保存、内容确实是追加的情况下，只交新增部分，旧历史被修改则可重建。[DSH 接入点](https://github.com/hindsightai/hindsight/blob/d8d03e044ce172437dfa99079791947adc7781b4/hindsight-integrations/coding-agents/src/dsh.ts#L335-L395) · [判断略过、追加与重建](https://github.com/hindsightai/hindsight/blob/d8d03e044ce172437dfa99079791947adc7781b4/hindsight-integrations/coding-agents/src/core/chat.ts#L369-L421)

它让几种工作各有用途。**保留（retain）**从材料里提取可查的事实；后台可以把多条有依据的事实归纳成一条可修订的“观察”，记住支持它的来源。**找回（recall）**能结合字词、语义、人物或事物的关联、时间来找证据，还能带回原文片段。**反思（reflect）**则用模型综合资料后回答一个更大的问题。问「最后改到哪页」查原句就够；问「我送别人礼物时一般在意什么」，才值得花一次综合推理。接入层默认在有旧材料的会话开头用低预算综合，也可改用整理页、直接检索或关掉自动注入。[检索方式与原文](https://github.com/hindsightai/hindsight/blob/d8d03e044ce172437dfa99079791947adc7781b4/hindsight-docs/docs/developer/retrieval.md#L92-L156) · [观察的来源与修订](https://github.com/hindsightai/hindsight/blob/d8d03e044ce172437dfa99079791947adc7781b4/hindsight-docs/docs/developer/observations.mdx#L98-L140) · [接入层实际采用哪种策略](https://github.com/hindsightai/hindsight/blob/d8d03e044ce172437dfa99079791947adc7781b4/hindsight-integrations/coding-agents/src/core/hook.ts#L278-L349)

**它最有价值的地方是允许“我的理解变了，原话还在”。** 用户说“以前不喝咖啡”，后来又说“现在上早班会喝半杯”，两句话都可以为真，当前看法要带上时间和条件。把这个原则用到知乎娘，比一开始搭四种检索器更有价值。全套引擎需要云端、自托管或本机服务，编程接入层还有项目、仓库、Git 等概念。一个用户、一份人设的桌宠，先用本地手记保住证据就能得到不少好处。[后端怎样保留来源](https://github.com/hindsightai/hindsight/blob/d8d03e044ce172437dfa99079791947adc7781b4/hindsight-api-slim/hindsight_api/engine/consolidation/consolidator.py#L384-L438) · [运行方式](https://github.com/hindsightai/hindsight/blob/d8d03e044ce172437dfa99079791947adc7781b4/hindsight-integrations/coding-agents/README.md#L533-L571)

## 我建议桌宠先做的事

| 顺序 | 对你来说有什么变化 | 借鉴来源 |
| --- | --- | --- |
| ① 一段对话可以一直聊 | 同一人设下的小窗、手记、已寄出的来信按实际顺序进入同一段历史。重启续上。保留最近原话，以当前接口输入预算为依据给输出、工具结果留余量，接近预算才将较早的一段交给模型写续谈摘要。记下已经覆盖到哪条，失败或重试不会丢原话。 | Mnemon 的压缩过滤、Hindsight 的增量与重复检查 |
| ② 她找得到细节，也能承认没有依据 | 给 DeepSeek「搜索本段聊天」「打开命中附近几句」两项能力。一次查不到可以换词、按日期找。结果带说话人、时间和原文位置。用户更正或要求遗忘的内容遵守当前权限和可见性。 | 星汐的目录与原话、Prime 的检索入口 |
| ③ 能分清事实、感受、未完的事 | “你答应明天试”要有你的原话，“她盼着你明天试”可以只有她自己的原话。未回复期间可有期待，不会自动变成你曾经许诺过。变化的事实保留先后顺序。 | 插件 3 的未完话头、Hindsight 的观察与证据、鱼的替代旧值 |
| ④ 最后再定星图怎样长 | 人能按日子翻、点回原话、改正；模型可以建议记住一件事。页面能解释这次是否找到、是否交给了模型。哪些星会慢慢淡去，等用实际对话比较后决定。 | 星汐的展示、鱼的诊断与鲜活度 |

**第一轮我只建议立项 ① 和 ②。** 试一段完整对话：先说蓝签夹在第 73 页，二十轮以后改到第 79 页；她发信问试得怎么样，用户暂时只聊天气。重启后问她「现在夹在哪儿」「最早我怎么说的」「我答应过给你看吗」。在实际请求与手记里分别核对：当前页码 79、原始页码 73、没有凭空多出用户的承诺。刻意用小预算触发一次压缩、把旧星拿掉再问一次，才能看出是正常接续、主动查回原话，还是偶然答对。这个小实验通过后，再比较向量检索、长期画像和遗忘曲线才有意义。[现有清单第 9、10 项](companion-roadmap.md)

**依赖和许可证。** 星汐、鱼、Prime、Mnemon 属于 DSH 生态；插件 3 属于 AstrBot；Hindsight 是独立引擎并提供 DSH 等适配。上述建议是在现有 C# 桌宠里独立实现。若以后直接采用上游代码或界面资源，要按对应版本核对：星汐和鱼分别有作者自订的 1.1 和 1.2 许可，主插件 3 标为 AGPL-3.0-only，Prime、Mnemon 和 Hindsight 根项目均为 MIT。直接复制星图前端和借鉴“可以从一颗星回到原话”涉及的使用方式不同。[星汐](https://github.com/Yuuyuko-uu/dsh-xingxi/blob/e404444a5cf7e6e2862d42bd44d4b69c2c509cdc/LICENSE) · [鱼](https://github.com/Yuuyuko-uu/dsh-fish-memory/blob/4ec4855d8733f34f1847356bdb225bc26ceaca0a/LICENSE) · [插件 3](https://github.com/menglimi/astrbot_plugin_private_companion/blob/bf3fe08ef455234c4b1445298a18b240691260f2/metadata.yaml#L1-L5) · [Prime](https://github.com/drscrewdriver/dsh-prime-memory/blob/f3b4cb83b3efcc88b6d424f57e7ed0e8b3aa1182/LICENSE) · [Mnemon](https://github.com/omdsh-dev/dsh-mnemon/blob/458ca88298e7a2c876c3d124810a56e7426feade/LICENSE) · [Hindsight](https://github.com/hindsightai/hindsight/blob/d8d03e044ce172437dfa99079791947adc7781b4/LICENSE)
