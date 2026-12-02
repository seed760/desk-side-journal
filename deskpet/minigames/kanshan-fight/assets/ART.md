# 看山快打美术

## 素材来源

蓝币图标 `token.svg` 复用用户指定的看山快跑发布目录 `deskpet/dist/v0.19.0/minigames/kanshan-run/index.html` 中的 `i-coin` 图形，保留原路径、描边和配色。标题字体 `title.woff` 取自桌宠已有的寒蝉龙藏楷书，仅保留游戏标题所需字符。授权见同目录的 `title-LICENSE.txt`。

两位拳手参照用户提供的《刘看山素材／看山三视图》中的 `c8d9642e1d6a402907200a8fed6c0fc3.jpg` 绘制。使用 HappyCode 的 `gpt-image-2.6`，两张动作表走图像编辑，擂台走文生图，均选择自动尺寸和中等质量。动作表通过 SpriteVideoLab 的边缘去溢色函数处理，再逐格裁切并对齐脚底。

`hero-*.png` 是金头巾、蓝练功服的刘看山，`rival-*.png` 是红练功服、紫领巾的对手。每张 384 × 320，默认朝右，髋部约在 x = 192，落脚线在 y = 318。两套动作依次为待机、出拳、发波、下蹲、腾空和下段攻击。初版山顶练武场使用 1600 × 900 的构图。

## v0.2.0 动作和全景

`hero-walk1.png` 至 `hero-walk4.png`、`rival-walk1.png` 至 `rival-walk4.png` 使用原待机图的头、衣服和护手。在同一姿势基准上拆开上身，在本机逐帧绘制膝盖、脚踝、脚掌和层次阴影。四帧依次给出近脚前伸、近脚承重时远脚抬起、远脚前伸、远脚承重时近脚抬起。脚底落在 y = 318，抬脚帧有一只脚始终接地。

两人的上段拳和波沿用原出拳动作的头、重心与双脚，在本机重新组合举肘、前臂、护腕及拳掌。抬肘后向前打出，近侧拳心约为 (365, 50)，掌心约为 (365, 59)。下蹲和低攻使用原有的屈膝姿势，按与站立相同的横纵比例绘制，头和耳朵保持原形。

`arena.webp` 是 2138 × 736 的全景擂台，使用 HappyCode `gpt-image-2.6` 文生图，生成时只发送下方文字。可站立的石地从画面约 83% 高度起，推荐脚底位置在 90% 高度。近景可裁出背景的中部，横向全景中保留了两侧的新景物。

## v0.3.0 上段和护头防御

两位角色的上段普攻、发波分别使用初版提交 `7cc5d72` 的 `punch.png`、`wave.png` 动作，即前方平拳和双掌发波。

两张 `crouch.png` 以同角色的待机原画在本机分层重绘。近侧黑拳套护住太阳穴，远侧拳套挡在另一边脸颊和鼻子下缘。原画拳套配上弯肘、练功服袖口和护腕，给眼睛与鼻尖留出空间。重心向前下移，双膝微屈，脚底在 y = 318，耳尖在 y = 35 左右。下段出招沿用各自的 `low.png`。

## v0.3.1 蹲防和步态

这次使用 HappyCode `gpt-image-2.6` 文生图。先画双人蹲防和两套四帧走路图，再单独画蓝袖金护腕、红袖靛护腕的屈肘护爪。用 SpriteVideoLab 的 `chroma_key_frame` 抠掉绿色背景，接着用 `alpha_aware_despill_frame` 处理半透明边缘。角色原画在本机参与合成。

两张 `crouch.png` 取初版蹲姿的头、双膝和脚掌。在原练功服上接入新画的手臂，近侧拳背贴太阳穴，远侧屈指贴脸颊，两肘收在身前。蓝衣与赤衣护头时耳尖分别在 y = 68、66，下段出拳时在 y = 66、81。手和鼻子之间留出脸部底色。格挡弧光按照来袭方向落在迎击的那只手上。

八张 `walk*.png` 使用新步态图里的短腿和圆脚掌，对齐原待机上身与落脚线。触地、承重、另一脚触地、换脚承重对应四帧，肩和护腕随迈步前后摆动。赤衣抬脚原稿里脚尖与手重叠，这一帧取同体型蓝衣动作中的干净脚掌，并配成赤衣的炭紫色。

## v0.3.2 格挡动作

两名角色的格挡保持帧 `hero-crouch.png`、`rival-crouch.png` 分别来自用户提供的蓝衣、赤衣透明 WebP 原图。按各自原蹲姿的高度等比缩放，将脚底对齐 y = 318。近侧爪挡在脸旁，远侧爪依原画遮在口鼻后。两位角色各自保留原图里的护腕、袖口和拳形。

从同一张角色原画派生 `guard-raise` 和 `guard-impact` 两个短动作。抬手时双爪稍低，挡住第一击时收肘、低头，随后回到原画姿势。三帧共用脚底位置。弧光取两名角色各自的爪部坐标，随角色左右转向。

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

### 全景擂台

[3:1] Panoramic hand-painted 2D anime fighting-game stage background, exceptionally wide horizontal 3:1 landscape, empty of people and animals. Side view of a mountain summit training courtyard, clear brilliant blue sky and tranquil sea of sunlit peach and ivory clouds, deep blue-green layers of rocky Huangshan peaks. A broad FLAT warm pale ochre rectangular-slab stone terrace at the bottom 24% runs level from left to right, horizontal stone edge, sparse joints. Long LOW timber balustrade, rail top at 67% height across the whole image, huge expanse of dramatic mountains beyond it. A prominent gnarled pine with sprawling branches framing the left third; a small watchtower in the far left; the upper right corner of a traditional vermilion pavilion with golden terracotta tiles and one orange-red pennant framing the last quarter. Golden late afternoon sunlight, bold confident brushstrokes and fine warm cel ink, professional gorgeous Japanese animation background illustration, readable large silhouettes and glowing summer light. The center must keep open mountains and quiet space behind the video game fighters. Leave upper portion mostly blue sky and clouds, lower foreground tranquil unoccupied space with level stone floor across the entire width. Distant mountain temples, a waterfall. No people, no creatures, text, logos, interface, signs or panels. Handcrafted panoramic establishing shot with rich depth.
