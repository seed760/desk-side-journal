# 看山快打美术

## 素材来源

蓝币图标 `token.svg` 复用用户指定的看山快跑发布目录 `deskpet/dist/v0.19.0/minigames/kanshan-run/index.html` 中的 `i-coin` 图形，保留原路径、描边和配色。标题字体 `title.woff` 取自桌宠已有的寒蝉龙藏楷书，仅保留游戏标题所需字符。授权见同目录的 `title-LICENSE.txt`。

两位拳手参照用户提供的《刘看山素材／看山三视图》中的 `c8d9642e1d6a402907200a8fed6c0fc3.jpg` 绘制。使用 HappyCode 的 `gpt-image-2.6`，两张动作表走图像编辑，擂台走文生图，均选择自动尺寸和中等质量。动作表通过 SpriteVideoLab 的边缘去溢色函数处理，再逐格裁切并对齐脚底。

`hero-*.png` 是金头巾、蓝练功服的刘看山，`rival-*.png` 是红练功服、紫领巾的对手。每张 384 × 320，默认朝右，髋部约在 x = 192，落脚线在 y = 318。两套动作依次为待机、出拳、发波、下蹲、腾空和下段攻击。`arena.webp` 是 1600 × 900 的山顶练武场，石台从画面约 78% 高度起。

## 实际提示词

### 擂台

[16:9] An original hand-painted 2D anime fighting-game stage background, empty of people and creatures, a serene Chinese mountain-top training courtyard above a sea of morning mist. Low camera, orthographic side-on arcade match composition. Broad level pale ochre stone terrace extends horizontally edge to edge across the bottom 30% of the canvas, nearly flat with a row of worn blue-grey slabs, few visible seams; ground line for fighters at 86% canvas height. Long low dark timber balustrade at 67% image height. Warm vermilion tiled corner of a martial arts pavilion entering from the upper right, one small coral-red pennant and a gnarled pine tree framing the left edge. Clear blue sky, stylized creamy warm light, distant layered jade and turquoise mountain spires and billowing cloud banks. Curated illustrated poster palette, hand-inked edges, bold graphic masses, gorgeous warm afternoon sun, anime film background, soft grain, fine edge linework. Leave the centre and the front left and right visually quiet for later character and UI overlays. Strong illustration composition, no dramatic ground perspective, no characters, no writing, no text, no panels, no border, no badges, no watermark.

### 两张角色动作表

将下文的 `{服装}` 替换为对应角色的服装段落。

[3:2] A precisely aligned six-sprite 3 columns by 2 rows production character sheet for a Chinese chibi anime fighting game. Use the reference as the character model: Liu Kanshan, white arctic fox, two short triangular ears in silhouette, very long horizontal white muzzle with HUGE round black nose, tiny black dot eyes, small pear-shaped white body, black mitten paws, black legs and feet, small round white tail. Draw as a professional original two-dimensional Japanese arcade cel illustration with bold rounded dark indigo outline, sparse hard-edged shadows, expressive silhouette and an adorable determined expression. {服装} All six drawings of the exact same fighter face RIGHT in 3/4 side-on fighting stance, consistent head size, color, and scale. Large clear head and paws and short legs like the reference. Keep each whole character completely within its own equal-sized cell with generous plain margin on all sides, corners, and between poses. ROW ONE (left to right) 1. standing guard with both fists raised, 2. lunging forward with horizontal punch extended toward the right, 3. standing with both palms pushing forward to cast an energy wave, fingers facing right. ROW TWO (left to right) 4. deep compact crouch with guard tucked, 5. midair jumping with knees drawn up and scarf floating, 6. low crouching fighter, one fist jabbing low towards the right. Pose shapes should clearly differ. Leave out all magic, motion lines, ground shadows, text, labels, numbers, borders, grid lines and props. The entire sheet background is perfectly flat solid bright chroma key green RGB(0,255,0), no green in the character. Every fighter is separated by solid green. Full body figures including tail, nose, feet in every cell. No gradient, no floor.

**刘看山**

Bright rich cyan-blue short-sleeved open martial arts jacket over an ivory shirt, little navy sash, orange-gold fabric headband tied behind head with a short fluttering tail and matching gold wrist wraps. Preserve its fluffy white face, black nose and paws. The jacket cannot cover the face..

**对手**

Vermilion red short kung-fu tunic with a black sash, a plum-purple neckerchief fluttering from the back of the neck and bold indigo wrist guards. Red round cap with a small ochre rim and no symbols balanced on the back of its ears. Preserve its fluffy white face, black nose and paws. The tunic cannot cover the face..
