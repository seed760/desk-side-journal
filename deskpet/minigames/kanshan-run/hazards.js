(() => {
    "use strict";

    const edge = "#405267", seam = "#586e83", stone = "#8498ad", dark = "#647d94";
    const light = "#abbcca", snow = "#f4f8ee", ice = "#dceae9";
    const outlines = new Map();

    function path(ctx, data, fill, stroke, weight = 1) {
        let shape = outlines.get(data);
        if (!shape) {
            shape = new Path2D(data);
            outlines.set(data, shape);
        }
        if (fill) {
            ctx.fillStyle = fill;
            ctx.fill(shape);
        }
        if (stroke) {
            ctx.strokeStyle = stroke;
            ctx.lineWidth = weight;
            ctx.stroke(shape);
        }
    }

    function oval(ctx, x, y, rx, ry, color) {
        ctx.fillStyle = color;
        ctx.beginPath();
        ctx.ellipse(x, y, rx, ry, 0, 0, Math.PI * 2);
        ctx.fill();
    }

    function smallRock(ctx) {
        path(ctx, "M1 30 6 18 12 15 18 4 26 1 33 7 37 21 39 29 35 34 7 34Z", stone, edge, 2);
        path(ctx, "M7 29 13 18 18 17 16 29 13 33Z", light);
        path(ctx, "M21 9 28 7 33 14 30 25 35 31 18 33 23 22Z", dark);
        path(ctx, "M8 18 14 13 18 4 26 1 33 7 35 13 29 11 25 14 22 10 18 16 14 16 12 21Z", snow, seam, 1.6);
        path(ctx, "M25 17 23 22 26 24 M11 26 9 30", null, seam, 1.3);
        path(ctx, "M4 30 11 30 15 33 23 33 29 31 35 32", null, ice, 2);
    }

    function tallRock(ctx) {
        path(ctx, "M2 72 5 51 10 36 13 18 23 2Q24 1 25 3L31 20 32 34 37 46 41 68 39 75 28 77 8 76Z", stone, edge, 2.3);
        path(ctx, "M5 70 12 44 16 36 17 54 12 74 7 74Z", light);
        path(ctx, "M24 19 29 24 31 40 36 48 39 68 33 73 26 75 25 57 20 51 24 40Z", dark);
        path(ctx, "M10 35 13 19 23 2Q24 1 25 3L31 20 32 33 27 27 24 31 22 22 16 32 14 30Z", snow, seam, 1.6);
        path(ctx, "M7 50 13 43 18 40 20 42 13 47 11 51Z", ice);
        path(ctx, "M28 37 25 44 26 49 M32 53 29 60 32 65 M14 59 12 65", null, seam, 1.4);
        path(ctx, "M5 72 11 73 16 72 23 75 29 75 37 72", null, ice, 2);
    }

    function wideRock(ctx) {
        path(ctx, "M1 36 7 26 17 24 21 19 29 21 35 15 42 6 53 2 65 6 72 17 80 19 85 24 90 25 95 35 91 40 75 40 62 41 39 40 12 41 3 40Z", stone, edge, 2.2);
        path(ctx, "M22 35 27 25 35 22 31 31 36 36 30 39 17 40Z M44 32 47 17 52 11 52 24 48 33Z", light);
        path(ctx, "M56 11 65 12 70 20 66 25 72 32 65 38 53 39 57 29 53 22Z M77 24 85 27 91 36 79 37 74 31Z", dark);
        path(ctx, "M32 21 36 13 42 6 53 2 65 6 71 16 62 14 60 17 53 12 49 17 46 14 39 21 37 19Z", snow, seam, 1.6);
        path(ctx, "M5 30 8 26 16 23 21 19 28 22 31 26 23 24 18 27 16 26 11 30Z M71 24 76 19 81 20 87 26 80 24 76 27Z", ice, seam, 1.2);
        path(ctx, "M35 25 39 27 36 33 M66 25 63 28 65 32 M22 29 18 35", null, seam, 1.3);
        path(ctx, "M5 37 12 36 19 38 29 38 M43 38 51 37 58 39 68 37 M80 38 91 36", null, ice, 2);
    }

    function largeRock(ctx) {
        path(ctx, "M2 68 7 47 11 41 10 31 17 15 27 5 40 2 54 4 62 8 72 8 82 15 85 27 82 36 87 45 87 54 92.5 64 90 74 79 76.5 57 76 42 76.5 20 75 7 76Z", stone, edge, 2.4);
        path(ctx, "M11 42 14 28 23 15 31 12 35 22 28 34 26 43 19 47Z M7 68 13 52 22 49 19 63 13 71Z", light);
        path(ctx, "M55 12 73 12 82 20 82 29 78 36 83 42 78 48 64 49 56 44 61 37 55 31Z", dark);
        path(ctx, "M49 55 64 53 76 55 84 51 91 64 88 72 78 74 52 72 56 64Z", dark);
        path(ctx, "M11 32 16 17 26 6 39 2 53 4 62 8 72 8 81 15 84 24 77 21 69 23 64 19 58 21 51 15 44 17 39 14 33 20 27 19 22 25 17 24Z", snow, seam, 1.8);
        path(ctx, "M10 44 19 42 28 44 40 39 50 40 56 37 63 39 77 35 81 36 84 40 75 40 65 44 54 42 48 46 40 44 27 48 17 45Z", ice, seam, 1.5);
        path(ctx, "M15 59 24 56 32 57 40 54 M49 24 44 30 46 34 M72 26 70 31 M67 59 61 64 64 68", null, seam, 1.6);
        path(ctx, "M5 70 13 71 22 68 32 71 40 70 M49 73 59 70 69 72 75 71 82 73 89 69", null, ice, 2.4);
    }

    const rocks = {
        small: [40, 35, smallRock],
        tall: [43, 78, tallRock],
        wide: [96, 42, wideRock],
        large: [94, 78, largeRock]
    };

    function sparrow(ctx, box, time, carrying) {
        ctx.save();
        ctx.translate(box.x, box.y);
        ctx.scale(box.w / 59, box.h / 27);
        path(ctx, "M2 16 6 14Q7 10 11 10Q16 8 20 12Q30 8 39 12L57 10 52 15 56 18 45 18Q38 24 28 25Q16 28 10 20L8 18Z", "#e8eff2", "#445872", 1.7);
        path(ctx, "M2 16 8 14 8 18Z", "#f2a269", "#586877", 1);
        path(ctx, "M21 21Q30 24 41 17L44 17Q37 24 27 25Q23 25 21 24Z", "#bacad8");
        ctx.save();
        ctx.translate(21, 16);
        ctx.rotate(.11 + .17 * Math.sin(time * 13));
        path(ctx, "M0 1Q3-5 9-9Q15-13 23-13L19-7 24-9 21-3 16 2Q10 6 3 4Z", "#a2b7ca", "#445872", 1.7);
        path(ctx, "M5 0 12-5 M11 0 18-5", null, "#728aa4", 1.4);
        ctx.restore();
        oval(ctx, 12, 14, 1.5, 1.6, "#304358");
        oval(ctx, 14, 18, 2, 1.1, "#eab5ac");
        if (carrying) path(ctx, "M25 23 27 25 30 23 M31 22 33 24 36 22", null, "#977557", 1.4);
        ctx.restore();
    }

    function banner(ctx, box) {
        ctx.save();
        ctx.translate(box.x, box.y);
        ctx.scale(box.w / 222, box.h / 28);
        path(ctx, "M1 3Q32 0 66 3T130 3Q171 1 218 2L221 23Q184 27 153 25T91 25Q58 28 26 25L2 26Z", "#7ca1aa", "#476674", 1.8);
        path(ctx, "M2 5Q34 3 65 6T129 6Q179 4 218 5L219 9Q177 7 131 10T66 10Q31 7 2 10Z", "#a9c3c0");
        path(ctx, "M5 5 12 8 12 23 6 25Z M208 4 216 3 217 23 211 24Z", "#d99b80");
        path(ctx, "M18 19 30 11 38 16 46 12 59 21 45 17 38 20 29 16Z M89 21 105 8 111 12 117 7 131 19 119 14 116 16 111 14 105 16 103 13Z M158 20 170 10 176 15 182 10 199 20 183 15 176 19 170 14Z", "#eff3df");
        path(ctx, "M15 23Q40 22 60 24 M77 24 93 23 M137 22Q159 25 177 24 M189 23 205 22", null, "#c0d5ce", 1.1);
        path(ctx, "M64 7Q69 12 68 19 M143 6Q139 11 142 16", null, "#668c99", 1.2);
        ctx.restore();
    }

    function draw(ctx, obstacle, clock) {
        ctx.save();
        ctx.translate(obstacle.x, obstacle.y);
        ctx.lineJoin = "round";
        ctx.lineCap = "round";
        if (obstacle.kind === "rock") {
            const [w, h, rock] = rocks[obstacle.variant] || rocks.small;
            ctx.scale(obstacle.w / w, obstacle.h / h);
            oval(ctx, w / 2, h - 2, w / 2 - 1, 1.8, "#7b9fac65");
            rock(ctx);
        } else if (obstacle.kind === "flock") {
            banner(ctx, obstacle.banner);
            const [leader, follower] = obstacle.birds;
            // The leader pulls the near corner behind its feet. The other holds the far corner ahead.
            const flag = obstacle.banner;
            ctx.strokeStyle = "#796c61";
            ctx.lineWidth = 1.3;
            ctx.beginPath();
            ctx.moveTo(leader.x + leader.w * .49, leader.y + leader.h * .89);
            ctx.quadraticCurveTo(flag.x - 7, flag.y + flag.h + 1, flag.x + 4, flag.y + flag.h - 4);
            ctx.moveTo(flag.x + flag.w - 4, flag.y + flag.h - 4);
            ctx.quadraticCurveTo(follower.x + 15, follower.y + follower.h, follower.x + follower.w * .49, follower.y + follower.h * .89);
            ctx.stroke();
            sparrow(ctx, follower, clock + .13, true);
            sparrow(ctx, leader, clock, true);
        } else {
            sparrow(ctx, { x: 0, y: 0, w: obstacle.w, h: obstacle.h }, clock, false);
        }
        ctx.restore();
    }

    window.KanshanHazards = { draw };
})();
