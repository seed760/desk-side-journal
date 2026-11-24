using System.Collections.Generic;

namespace ZhihuPet
{
    internal static class ZhihuKnowledgeSeeds
    {
        // Short original descriptions. Answer URLs and facts checked against
        // the Zhihu Daily story bodies on 2026-11-23 (IDs in comments).
        internal static List<ZhihuKnowledgeCard> Create()
        {
            return new List<ZhihuKnowledgeCard> {
                new ZhihuKnowledgeCard { // 9794126
                    Title = "为什么章鱼能有三个心脏，普通动物只有一个？", Author = "祥昊",
                    Text = "章鱼的三颗心脏各有分工：两颗鳃心把血液推向鳃，另一颗体心再把含氧的血液送往全身。",
                    Url = "https://www.zhihu.com/question/2050269836757013564/answer/2053615334138160085"
                },
                new ZhihuKnowledgeCard { // 9794180
                    Title = "一块顶级的墨在古代有多贵？", Author = "沧州赵玖",
                    Text = "油烟墨里的黑色来自烟炱。旧时制墨，人们收集灯油燃烧时熏在碟底的细烟，再和胶制成墨锭。",
                    Url = "https://www.zhihu.com/question/2039665341500843447/answer/2040084485597819322"
                },
                new ZhihuKnowledgeCard { // 9794192
                    Title = "为什么科普书爱用甜甜圈和咖啡杯作比喻？", Author = "青铜马弓手",
                    Text = "想象一个橡皮泥做的单把手杯子：只拉伸、挤压，不撕开也不粘合，就能把它变成甜甜圈。把手上的孔始终都在。",
                    Url = "https://www.zhihu.com/question/4762243707/answer/40561558573"
                },
                new ZhihuKnowledgeCard { // 9794186
                    Title = "为什么一斤粮食还没有一瓶瓶装水贵？", Author = "Alfred大老虎",
                    Text = "买米时，包装上的生产日期说的是大米加工生产的日期。想知道稻谷哪天收割，光看这个日期还不够。",
                    Url = "https://www.zhihu.com/question/2074824250477785477/answer/2075423262285246854"
                },
                new ZhihuKnowledgeCard { // 9794093
                    Title = "为什么现在的棉服填充物都是聚酯纤维而不是棉花？", Author = "梧桐的灰烬",
                    Text = "棉服标签上同样写着「聚酯纤维」，里面的纤维却可以有不同形状，比如带空腔的中空纤维、模仿蚕丝的超细纤维。",
                    Url = "https://www.zhihu.com/question/1975538469355934272/answer/1977558929169989659"
                }
            };
        }
    }
}
