(function () {
    "use strict";

    const width = 960;
    const height = 400;
    const period = 1440;
    let layers = null;
    let pixelRatio = 0;
    let nightFrame = null;

    function randomSequence(seed) {
        return () => {
            seed = (Math.imul(seed, 1664525) + 1013904223) >>> 0;
            return seed / 4294967296;
        };
    }

    function line(ctx, points, color, weight = 1) {
        ctx.beginPath();
        ctx.moveTo(points[0][0], points[0][1]);
        for (const [x, y] of points.slice(1)) ctx.lineTo(x, y);
        ctx.strokeStyle = color;
        ctx.lineWidth = weight;
        ctx.stroke();
    }

    function shape(ctx, points, fill, edge, weight = 1) {
        ctx.beginPath();
        ctx.moveTo(points[0][0], points[0][1]);
        for (const [x, y] of points.slice(1)) ctx.lineTo(x, y);
        ctx.closePath();
        ctx.fillStyle = fill;
        ctx.fill();
        if (edge) {
            ctx.strokeStyle = edge;
            ctx.lineWidth = weight;
            ctx.stroke();
        }
    }

    function ellipse(ctx, x, y, rx, ry, fill) {
        ctx.beginPath();
        ctx.ellipse(x, y, rx, ry, 0, 0, Math.PI * 2);
        ctx.fillStyle = fill;
        ctx.fill();
    }

    function gradient(ctx, top, bottom, stops) {
        const paint = ctx.createLinearGradient(0, top, 0, bottom);
        for (const [offset, color] of stops) paint.addColorStop(offset, color);
        return paint;
    }

    function sky(ctx) {
        ctx.fillStyle = gradient(ctx, 0, 262, [[0, "#ffeddd"], [0.46, "#fcdcca"], [0.83, "#f3c9c4"], [1, "#e6d8da"]]);
        ctx.fillRect(0, 0, width, height);
        const sx = 686, sy = 69;
        const light = ctx.createRadialGradient(sx, sy, 14, sx, sy, 102);
        light.addColorStop(0, "#fff0bd");
        light.addColorStop(0.5, "rgba(255,230,184,.53)");
        light.addColorStop(1, "rgba(255,231,193,0)");
        ctx.fillStyle = light;
        ctx.fillRect(sx - 102, sy - 102, 204, 204);
        ellipse(ctx, sx, sy, 33, 33, "#fff1bf");
        ellipse(ctx, sx - 1, sy - 1, 30, 30, "#fff4cc");
        const rand = randomSequence(54);
        ctx.fillStyle = "rgba(190,132,133,.09)";
        for (let i = 0; i < 2200; i++) ctx.fillRect(rand() * width, rand() * 238, rand() + 0.4, 0.6);
    }

    function moonlitSky(ctx) {
        ctx.fillStyle = gradient(ctx, 0, 270, [[0, "#172447"], [.42, "#354872"],
            [.76, "#62688a"], [1, "#9792a3"]]);
        ctx.fillRect(0, 0, width, height);
        const rand = randomSequence(831);
        for (let i = 0; i < 96; i++) {
            const x = rand() * width, y = 5 + rand() * 174;
            const r = .45 + rand() * .85;
            ellipse(ctx, x, y, r, r, i % 4 ? "#b8cee2" : "#ffebc7");
            if (i % 13 === 0) {
                shape(ctx, [[x,y-3.6],[x+.7,y-.7],[x+2.9,y],[x+.7,y+.7],
                    [x,y+3.6],[x-.7,y+.7],[x-2.9,y],[x-.7,y-.7]], "#d8e7ed");
            }
        }
        const x = 563, y = 57;
        const glow = ctx.createRadialGradient(x, y, 16, x, y, 67);
        glow.addColorStop(0, "rgba(239,229,197,.23)");
        glow.addColorStop(1, "rgba(198,219,236,0)");
        ctx.fillStyle = glow;
        ctx.fillRect(x - 67, y - 67, 134, 134);
        ctx.save();
        ctx.translate(x, y);
        ctx.beginPath();
        ctx.moveTo(7, -22);
        ctx.bezierCurveTo(-21, -26, -35, 10, -10, 23);
        ctx.bezierCurveTo(1, 29, 14, 25, 21, 16);
        ctx.bezierCurveTo(-4, 21, -17, -7, 7, -22);
        ctx.fillStyle = "#fbefd0";
        ctx.fill();
        ctx.restore();
    }

    function cloud(ctx, x, y, size, style) {
        ctx.save();
        ctx.translate(x, y);
        ctx.scale(size, size);
        ctx.beginPath();
        ctx.moveTo(-56, 4);
        ctx.bezierCurveTo(-44, 1, -36, 3, -31, 0);
        ctx.bezierCurveTo(-30, -5, -20, -5, -16, -5);
        ctx.bezierCurveTo(-12, -12, -5, -12, 0, -10);
        ctx.bezierCurveTo(10, -15, 17, -11, 21, -6);
        ctx.bezierCurveTo(32, -6, 31, -2, 38, -2);
        ctx.quadraticCurveTo(46, -1, 56, 1);
        ctx.quadraticCurveTo(39, 3, 18, 3);
        ctx.quadraticCurveTo(3, 7, -17, 5);
        ctx.quadraticCurveTo(-30, 7, -56, 4);
        ctx.fillStyle = style;
        ctx.fill();
        line(ctx, [[-74, 9], [-50, 9], [-39, 8]], style, 1.5);
        line(ctx, [[28, 6], [47, 5.5], [62, 6]], style, 1.1);
        ctx.restore();
    }

    function clouds(ctx, night = false) {
        for (const wrap of [-period, 0, period]) {
            for (const [x, y, scale] of [[35, 53, 0.77], [171, 72, 1.03], [380, 42, 0.72], [540, 114, 0.67],
                [716, 82, 0.65], [871, 38, 0.93], [1046, 91, 1.17], [1260, 53, 0.72], [1368, 123, 0.81]]) {
                cloud(ctx, wrap + x, y, scale, night ? "rgba(143,153,184,.33)" : "rgba(255,249,229,.69)");
            }
        }
    }

    function snowSky(ctx, night) {
        ctx.fillStyle = gradient(ctx, 0, 245, night
            ? [[0, "#293750"], [.57, "#4c5b78"], [1, "#78869b"]]
            : [[0, "#93aabd"], [.52, "#bdcbd5"], [1, "#e3e6e5"]]);
        ctx.fillRect(0, 0, width, height);
    }

    function snowClouds(ctx, night) {
        // Long, scalloped cloud banks at two elevations leave an open horizon.
        const far = night ? "#47546e" : "#b8c8d3", near = night ? "#34445f" : "#9eafc2";
        for (const wrap of [-period, 0, period]) {
            for (const [x, y, size] of [[64,49,2.9],[363,18,3.1],[573,81,2.3],
                [836,38,3.2],[1063,69,2.5],[1305,22,2.9]]) {
                cloud(ctx, wrap + x + 26, y + 12, size, far);
                cloud(ctx, wrap + x, y, size * 1.08, near);
            }
        }
    }

    function distantRange(ctx) {
        const ridge = [[0, 165], [43, 151], [82, 155], [131, 132], [151, 140], [205, 110], [226, 126],
            [264, 118], [309, 147], [351, 135], [401, 162], [445, 148], [476, 157], [517, 126], [535, 134],
            [579, 110], [623, 128], [645, 120], [705, 150], [742, 139], [795, 151], [862, 117], [889, 126],
            [926, 113], [965, 130], [1032, 102], [1094, 145], [1137, 136], [1204, 171], [1272, 152],
            [1318, 126], [1353, 137], [1395, 149], [1440, 165]];
        shape(ctx, ridge.concat([[period, 260], [0, 260]]),
            gradient(ctx, 110, 234, [[0, "#d2c1cb"], [1, "#e5d8d8"]]));
        for (const index of [3, 5, 7, 9, 13, 15, 17, 22, 24, 26, 31]) {
            const [x, y] = ridge[index];
            const [left, ly] = ridge[index - 1];
            const [right, ry] = ridge[index + 1];
            shape(ctx, [[left, ly], [x, y], [right, ry], [x + 6, y + 6], [x - 3, y + 5],
                [x - 14, y + 16], [x - 11, y + 10]], "#f8dfd8");
            shape(ctx, [[x, y], [right, ry], [right + 8, ry + 21], [x + 13, y + 19],
                [x + 18, y + 28], [x + 3, y + 8]], "#d6c4cf");
        }
    }

    // One hand-drawn summit, described in local coordinates. Overlapping
    // silhouettes give each range both broad faces and broken secondary ridges.
    function summit(ctx, x, y, span, drop, flip, muted) {
        ctx.save();
        ctx.translate(x, y);
        ctx.scale(span * flip / 160, drop / 138);
        const snow = muted ? "#f2e6e0" : "#fff1df";
        const blue = muted ? "#bdc5d3" : "#afbdd1";
        const violet = muted ? "#c9c8d5" : "#c5c6d6";
        const shade = muted ? "#acb8c9" : "#9bacc3";
        const body = [[-176, 144], [-136, 115], [-111, 101], [-96, 80], [-72, 68], [-49, 43],
            [-36, 40], [-20, 17], [-14, 16], [-2, 0], [3, 2], [14, 15], [23, 20],
            [38, 41], [56, 50], [76, 75], [85, 78], [103, 94], [120, 101], [163, 138], [176, 152], [-176, 152]];
        shape(ctx, body, gradient(ctx, 3, 144, [[0, snow], [0.63, muted ? "#ded8de" : "#e7d9dc"], [1, blue]]));
        shape(ctx, [[-2, 0], [3, 2], [14, 15], [23, 20], [38, 41], [56, 50], [76, 75],
            [85, 78], [103, 94], [120, 101], [171, 147], [64, 145], [39, 103], [25, 87],
            [30, 87], [19, 63], [18, 51], [5, 28], [8, 29], [3, 13]], violet);
        shape(ctx, [[9, 24], [23, 43], [24, 39], [34, 55], [47, 60], [59, 76], [54, 70],
            [58, 82], [79, 110], [64, 96], [70, 110], [91, 137], [71, 135], [50, 103], [46, 92], [37, 77]], blue);
        shape(ctx, [[36, 42], [55, 50], [76, 75], [85, 78], [103, 94], [117, 100],
            [138, 120], [114, 111], [128, 130], [101, 107], [102, 114], [80, 87], [75, 86],
            [80, 97], [66, 78], [62, 78], [51, 59]], blue);
        shape(ctx, [[-97, 81], [-72, 68], [-49, 43], [-36, 40], [-22, 22], [-27, 40],
            [-43, 59], [-38, 58], [-60, 82], [-50, 76], [-66, 98], [-93, 126], [-117, 143],
            [-94, 112], [-98, 113], [-78, 86], [-84, 88], [-70, 73]], blue);
        shape(ctx, [[-47, 52], [-34, 41], [-19, 23], [-24, 34], [-21, 33], [-37, 54],
            [-46, 62], [-41, 55], [-59, 71]], snow);
        shape(ctx, [[-97, 81], [-72, 68], [-57, 55], [-65, 65], [-59, 63], [-74, 75], [-83, 77], [-99, 91]], snow);
        shape(ctx, [[-105, 100], [-94, 92], [-99, 102], [-108, 109], [-105, 104], [-117, 116]], shade);
        shape(ctx, [[14, 15], [23, 20], [38, 41], [56, 50], [64, 62], [49, 52], [48, 54],
            [33, 42], [37, 52], [28, 40], [23, 29], [17, 24], [21, 33]], snow);
        shape(ctx, [[-13, 20], [-5, 10], [-9, 22], [-17, 31]], muted ? "#d1cdd5" : "#d6cad0");
        // Thin shaded lips under the snow and a few exposed bands add scale
        // without outlining the whole mountain in front of the playable lane.
        if (!muted) {
            shape(ctx, [[-76, 88], [-66, 77], [-57, 73], [-61, 79], [-68, 83], [-70, 87], [-77, 93]], "#a4b1c3");
            shape(ctx, [[-69, 86], [-62, 78], [-55, 74], [-58, 79], [-63, 81]], "#f2e7dd");
            shape(ctx, [[-24, 56], [-14, 45], [-7, 41], [-5, 36], [-5, 42], [-12, 48], [-13, 51]], "#c6c6ce");
            shape(ctx, [[-6, 63], [0, 57], [2, 60], [-1, 61], [-8, 72], [-16, 80]], "#d0ccd0");
            shape(ctx, [[40, 74], [47, 80], [50, 86], [47, 84], [41, 81]], "#96abc1");
            line(ctx, [[21, 53], [26, 57], [29, 61]], "#efe6df", 1.2);
            line(ctx, [[25, 62], [31, 67], [32.5, 71]], "#eae1de", 0.8);
            line(ctx, [[-52, 86], [-58, 94], [-63, 97]], "#ede3df", 1.4);
            line(ctx, [[-32, 66], [-35, 72], [-40, 75]], "#c7c6d0", 0.7);
        }
        const cracks = [
            [[-7, 28], [-14, 37], [-14, 41], [-22, 49]],
            [[-49, 75], [-56, 84], [-59, 86]],
            [[4, 47], [11, 57], [13, 65], [18, 72]],
            [[27, 72], [32, 78], [34, 84]],
            [[67, 86], [73, 93], [80, 99]],
            [[-89, 111], [-97, 120], [-103, 123]]
        ];
        for (const crack of cracks) line(ctx, crack, muted ? "#bcc0d0" : "#acafc2", 0.85);
        line(ctx, [[-20, 17], [-14, 16], [-2, 0], [3, 2], [14, 15]], snow, 1.4);
        ctx.restore();
    }

    function mountains(ctx) {
        const peaks = [
            [19, 151, 167, 117, -1, true], [169, 126, 141, 121, -1, true],
            [397, 154, 144, 91, -1, true], [566, 160, 198, 99, 1, true],
            [909, 128, 161, 117, 1, true], [1104, 130, 195, 112, -1, true],
            [1294, 137, 178, 116, -1, true],
            [86, 137, 153, 119, -1, false], [288, 82, 192, 151, 1, false],
            [485, 172, 176, 96, -1, false], [753, 113, 196, 123, -1, false],
            [981, 160, 138, 102, 1, false], [1185, 87, 188, 149, 1, false],
            [1392, 170, 130, 98, -1, false]
        ];
        for (const [x, y, span, drop, flip, muted] of peaks) {
            for (const wrap of [-period, 0, period]) {
                if (x + wrap + span * 1.2 < 0 || x + wrap - span * 1.2 > period) continue;
                summit(ctx, x + wrap, y, span, drop, flip, muted);
            }
        }
        ctx.fillStyle = gradient(ctx, 188, 258, [[0, "rgba(229,221,222,0)"], [1, "#dce0e1"]]);
        ctx.fillRect(0, 188, period, 70);
    }

    function fir(ctx, x, foot, size, colors, seed, detailed) {
        const rand = randomSequence(seed);
        ctx.save();
        ctx.translate(x, foot);
        ctx.scale(size, size);
        ctx.fillStyle = colors[0];
        ctx.fillRect(-0.85, -15, 1.7, 15);
        const lean = (rand() - 0.5) * 3.5;
        for (let i = 4; i >= 0; i--) {
            const y = -35 + i * 5;
            const spread = 2.1 + i * 2.1;
            const left = spread * (0.86 + rand() * 0.26), right = spread * (0.89 + rand() * 0.24);
            const tip = lean * (1 - i / 5);
            shape(ctx, [[tip, y - 4.4], [-left * 0.46, y + 2.5], [-left, y + 7.2],
                [-left * 0.58, y + 6.4], [-left * 0.71, y + 8.2], [-1.7, y + 7.2], [-0.8, y + 8.3],
                [right * 0.57, y + 7.1], [right, y + 7.7], [right * 0.51, y + 3.4]], colors[0]);
            if (detailed) {
                shape(ctx, [[tip, y - 4], [-left * 0.46, y + 2.4], [-left, y + 7.2], [-left * 0.54, y + 5.5],
                    [-left * 0.72, y + 7.1], [-left * 0.16, y + 4.5], [tip, y + 1.2]], colors[1]);
                if (i % 2 === 0) line(ctx, [[0.7, y + 1.5], [right * 0.55, y + 5.5], [right * 0.73, y + 5.8]], colors[1], 0.65);
            }
        }
        ctx.restore();
    }

    function ridgeY(x, mean, amp) {
        const phase = x / period * Math.PI * 2;
        return mean + Math.sin(phase * 2 + 0.4) * amp + Math.cos(phase * 5) * amp * 0.3;
    }

    function woodedRidge(ctx, mean, amp, color, seed, foreground) {
        const rand = randomSequence(seed);
        const crest = [];
        for (let x = 0; x <= period; x += 12) crest.push([x, ridgeY(x, mean, amp)]);
        shape(ctx, crest.concat([[period, 307], [0, 307]]), color);
        for (let x = 4; x < period; x += foreground ? 10 + rand() * 10 : 5 + rand() * 6) {
            const foot = ridgeY(x, mean, amp) + 9 + rand() * 4;
            const treeSeed = (rand() * 65536) | 0;
            const scale = foreground ? 0.41 + rand() * 0.65 : 0.24 + rand() * 0.42;
            for (const wrap of [-period, 0, period]) {
                if (x + wrap < -12 || x + wrap > period + 12) continue;
                fir(ctx, x + wrap, foot, scale, [color, "#c6d8dc"], treeSeed, foreground);
            }
        }
    }

    function chalet(ctx, x, y, scale) {
        ctx.save();
        ctx.translate(x, y);
        ctx.scale(scale, scale);
        ellipse(ctx, 5, 1, 44, 3.2, "#b4c8cf");
        // The long wall faces the morning light. The front gable is in shadow.
        shape(ctx, [[-36, -28], [-12, -33], [-12, 0], [-36, -3]], "#bb9489", "#977f7c");
        shape(ctx, [[-12, -29], [13, -48], [37, -29], [37, -2], [-12, 0]], "#d8b49b", "#998780");
        for (let i = 0; i < 4; i++) {
            const level = -23 + i * 5.7;
            line(ctx, [[-34, level + 1], [-13, level + 2]], "#ac8981", 1);
            line(ctx, [[-10, level + 2], [35, level]], "#bc998b", 1);
        }
        shape(ctx, [[-27, -40], [-27, -51], [-21, -52], [-20, -40]], "#ab8881", "#967f7b");
        line(ctx, [[-28, -51], [-20, -52]], "#f1e7db", 2.5);
        shape(ctx, [[-40, -27], [-20, -50], [13, -51], [-8, -28]], "#c27f76", "#997b78");
        shape(ctx, [[-41, -29], [-21, -51], [14, -53], [4, -45], [-9, -44], [-12, -41],
            [-21, -41], [-25, -36], [-32, -34], [-36, -29]], "#fff2df");
        shape(ctx, [[-14, -28], [12, -53], [40, -28], [37, -25], [12, -45], [-10, -25]], "#b98078", "#997e79");
        line(ctx, [[-14, -29], [12, -53], [28, -40], [35, -33]], "#fff2e6", 3.2);
        ctx.fillStyle = "#947f79";
        ctx.fillRect(6, -18, 9, 17);
        ctx.fillStyle = "#ffe6ac";
        ctx.fillRect(8, -16, 5, 6);
        for (const wx of [-29, 22]) {
            ctx.fillStyle = "#967d77";
            ctx.fillRect(wx - 1, -23, 10, 11);
            ctx.fillStyle = "#ffe6af";
            ctx.fillRect(wx, -22, 8, 8);
            line(ctx, [[wx + 4, -22], [wx + 4, -14]], "#a89282", 0.9);
            line(ctx, [[wx, -18], [wx + 8, -18]], "#a89282", 0.9);
            line(ctx, [[wx - 1, -13], [wx + 9, -13]], "#fbe9d9", 1.7);
        }
        ellipse(ctx, 12, -31, 3.1, 3.1, "#a1887e");
        ellipse(ctx, 12, -31, 1.9, 1.9, "#f9dfa9");
        ellipse(ctx, -24, -1.5, 18, 2, "#e6edf0");
        ellipse(ctx, 32, -1, 12, 2.2, "#e6edf0");
        ctx.beginPath();
        ctx.moveTo(-24, -55);
        ctx.bezierCurveTo(-32, -61, -13, -63, -21, -69);
        ctx.bezierCurveTo(-26, -73, -20, -76, -11, -77);
        ctx.strokeStyle = "rgba(250,244,231,.7)";
        ctx.lineWidth = 2.3;
        ctx.stroke();
        ctx.restore();
    }

    const chalets = [[813, 279, .84], [1255, 268, .48]];

    function meadow(ctx) {
        const crest = [];
        for (let x = 0; x <= period; x += 12) crest.push([x, ridgeY(x, 270, 9)]);
        shape(ctx, crest.concat([[period, 324], [0, 324]]), gradient(ctx, 265, 322,
            [[0, "#e2e8e8"], [0.55, "#e8eef0"], [1, "#f5f1e7"]]));

        const palette = ["#89a7b3", "#dae5e7"];
        const groves = [[38, 267, 0.94], [50, 269, 0.58], [108, 277, 0.54], [127, 277, 0.87],
            [151, 274, 0.61], [412, 275, 0.59], [429, 276, 0.88], [439, 278, 0.51],
            [717, 274, 0.64], [731, 274, 1.07], [743, 273, 0.67], [883, 278, 1.1], [897, 277, 0.78],
            [963, 271, 0.52], [1185, 275, 0.84], [1197, 273, 0.62], [1288, 278, 0.92], [1300, 276, 0.67]];
        for (const [x, y, size] of groves) {
            ellipse(ctx, x + 3, y, size * 9, size * 1.6, "#c0d2d7");
            fir(ctx, x, y, size, palette, x, true);
        }
        for (const [x, y, scale] of chalets) chalet(ctx, x, y, scale);
        for (const [x, y, count] of [[74, 292, 4], [708, 283, 4], [851, 285, 3], [1120, 287, 3]]) {
            line(ctx, [[x, y - 4], [x + (count - 1) * 12, y - 6]], "#b5a9a1", 2);
            line(ctx, [[x, y - 6], [x + (count - 1) * 12, y - 8]], "#e8e4d9", 1.2);
            for (let i = 0; i < count; i++) {
                const px = x + i * 12, py = y - i * 2 / count;
                line(ctx, [[px, py + 1], [px - 0.4, py - 8]], "#ad9e95", 2.2);
                line(ctx, [[px - 1, py - 8], [px + 1, py - 8]], "#f8f0de", 1.7);
            }
        }
        const rand = randomSequence(36);
        for (let i = 0; i < 88; i++) {
            const x = 12 + rand() * (period - 32), y = 278 + rand() * 30;
            line(ctx, [[x, y], [x + 4, y - 0.5], [x + 9 + rand() * 9, y]], "rgba(149,178,188,.34)", 0.85);
        }
    }

    function chaletLights(ctx) {
        for (const [x, y, scale] of chalets) {
            ctx.save();
            ctx.translate(x, y);
            ctx.scale(scale, scale);
            for (const wx of [-29, 22]) {
                const glow = ctx.createRadialGradient(wx + 4, -18, 2, wx + 4, -18, 14);
                glow.addColorStop(0, "rgba(255,190,109,.4)");
                glow.addColorStop(1, "rgba(255,190,109,0)");
                ctx.fillStyle = glow;
                ctx.fillRect(wx - 10, -32, 28, 28);
                ctx.fillStyle = "#ffda97";
                ctx.fillRect(wx, -22, 8, 8);
                line(ctx, [[wx + 4, -22], [wx + 4, -14]], "#a78570");
                line(ctx, [[wx, -18], [wx + 8, -18]], "#a78570");
            }
            ctx.fillStyle = "#efbe7e";
            ctx.fillRect(8, -16, 5, 6);
            ellipse(ctx, 12, -31, 1.9, 1.9, "#ffe4a5");
            ctx.restore();
        }
    }

    function track(ctx) {
        ctx.fillStyle = gradient(ctx, 318, 400, [[0, "#f8f4e8"], [0.17, "#e4edef"], [0.55, "#dbe6e9"], [1, "#d0dfe4"]]);
        ctx.fillRect(0, 318, period, 82);
        ctx.fillStyle = "#91a9b2";
        ctx.fillRect(0, 318, period, 1.6);
        const rand = randomSequence(813);
        for (let layer = 0; layer < 3; layer++) {
            const ridge = [];
            const base = [327, 345, 378][layer];
            for (let x = 0; x <= period; x += 12) {
                const phase = x / period * Math.PI * 2;
                let y = base + Math.sin(phase * 7) * 1.8 + Math.sin(phase * 19 + layer) * 0.9;
                if (layer) y += Math.sin(phase * 3 + layer) * 4.8;
                ridge.push([x, y]);
            }
            const colors = ["#fff8eb", "rgba(236,243,241,.53)", "rgba(224,236,239,.66)"];
            shape(ctx, ridge.concat([[period, base - 3 - layer * 7], [0, base - 3 - layer * 7]]), colors[layer]);
            line(ctx, ridge, ["#bdcfd3", "#cbdde0", "#c4d7dc"][layer], layer ? 0.8 : 1.1);
        }
        for (let i = 0; i < 102; i++) {
            const x = 12 + rand() * (period - 42), y = 331 + rand() * 64;
            const length = 2 + rand() * 13;
            line(ctx, [[x, y], [x + length * 0.6, y - 0.8], [x + length, y - 0.4]], "rgba(141,168,181,.37)", 0.9);
            if (i % 5 === 0) line(ctx, [[x + 3, y + 3], [x + 6, y + 2.8]], "#f4f5ed", 1.1);
        }
        for (let i = 0; i < 33; i++) {
            const x = 8 + rand() * (period - 16), y = 339 + rand() * 54;
            shape(ctx, [[x, y - 2], [x + 1.3, y], [x, y + 2.6], [x - 1.3, y]], "#f3f6ef");
        }
    }

    function cacheLayer(paint, w, top, bottom, speed) {
        const canvas = document.createElement("canvas");
        canvas.width = Math.ceil(w * pixelRatio);
        canvas.height = Math.ceil((bottom - top) * pixelRatio);
        const ctx = canvas.getContext("2d");
        ctx.scale(canvas.width / w, canvas.height / (bottom - top));
        ctx.translate(0, -top);
        ctx.lineJoin = "round";
        ctx.lineCap = "round";
        paint(ctx);
        return { canvas, w, top, h: bottom - top, speed };
    }

    function moonlitLayer(day, dark, light, addLights) {
        // Two colour passes keep the original brushwork and transparent edges.
        // They run once on the cached tile, not on the moving game canvas.
        return cacheLayer(ctx => {
            ctx.drawImage(day.canvas, 0, day.top, day.w, day.h);
            for (const [mode, color] of [["multiply", dark], ["screen", light]]) {
                ctx.globalCompositeOperation = mode;
                ctx.fillStyle = color;
                ctx.fillRect(0, day.top, day.w, day.h);
            }
            ctx.globalCompositeOperation = "destination-in";
            ctx.drawImage(day.canvas, 0, day.top, day.w, day.h);
            ctx.globalCompositeOperation = "source-over";
            if (addLights) chaletLights(ctx);
        }, day.w, day.top, day.top + day.h, day.speed);
    }

    function makeTerrain(paint, top, bottom, speed, dark, light) {
        const day = cacheLayer(paint, period, top, bottom, speed);
        return { day, night: moonlitLayer(day, dark, light, paint === meadow) };
    }

    function makeLayers() {
        return {
            daySky: cacheLayer(sky, width, 0, height, 0),
            nightSky: cacheLayer(moonlitSky, width, 0, height, 0),
            dayClouds: cacheLayer(clouds, period, 20, 145, .025),
            nightClouds: cacheLayer(c => clouds(c, true), period, 20, 145, .025),
            daySnowSky: cacheLayer(c => snowSky(c, false), width, 0, height, 0),
            nightSnowSky: cacheLayer(c => snowSky(c, true), width, 0, height, 0),
            daySnowClouds: cacheLayer(c => snowClouds(c, false), period, 0, 140, .038),
            nightSnowClouds: cacheLayer(c => snowClouds(c, true), period, 0, 140, .038),
            terrain: [
                makeTerrain(distantRange, 95, 261, .055, "#565d80", "#171a32"),
                makeTerrain(mountains, 78, 282, .12, "#7584aa", "#0c152c"),
                makeTerrain(c => woodedRidge(c, 237, 10, "#bbcbd2", 92, false), 195, 308, .20, "#5c7395", "#0a1730"),
                makeTerrain(c => woodedRidge(c, 255, 10, "#a6bec7", 27, true), 199, 308, .31, "#405b78", "#091427"),
                makeTerrain(meadow, 208, 324, .49, "#748cb4", "#091327"),
                makeTerrain(track, 318, height, 1, "#96a8c0", "#0e1930")
            ]
        };
    }

    function tile(ctx, layer, travel) {
        const offset = (travel * layer.speed) % layer.w;
        ctx.drawImage(layer.canvas, -offset, layer.top, layer.w, layer.h);
        if (offset + width > layer.w) ctx.drawImage(layer.canvas, layer.w - offset, layer.top, layer.w, layer.h);
    }

    function panorama(ctx, travel, isNight, snow) {
        if (snow < 1) {
            ctx.globalAlpha = 1;
            tile(ctx, isNight ? layers.nightSky : layers.daySky, travel);
            tile(ctx, isNight ? layers.nightClouds : layers.dayClouds, travel);
        }
        if (snow > 0) {
            ctx.globalAlpha = snow;
            tile(ctx, isNight ? layers.nightSnowSky : layers.daySnowSky, travel);
            tile(ctx, isNight ? layers.nightSnowClouds : layers.daySnowClouds, travel);
        }
        ctx.globalAlpha = 1;
        for (const layer of layers.terrain) tile(ctx, isNight ? layer.night : layer.day, travel);
    }

    const snowRandom = randomSequence(1208);
    const flakes = Array.from({length: 112}, (_, i) => {
        const depth = i < 72 ? .5 : 1;
        return {x: snowRandom() * 1000, y: snowRandom() * 420,
            radius: (1 + snowRandom() * 1.25) * depth, fall: (24 + snowRandom() * 28) * depth,
            wind: (10 + snowRandom() * 16) * depth, depth, phase: snowRandom() * Math.PI * 2};
    });

    function snowfall(ctx, travel, time) {
        ctx.fillStyle = "#fbfdff";
        ctx.beginPath();
        for (const f of flakes) {
            const drift = Math.sin(time * .9 + f.phase) * (4 * f.depth) - time * f.wind - travel * f.depth * .21;
            const x = ((f.x + drift) % 1000 + 1000) % 1000 - 20;
            const y = (f.y + time * f.fall) % 420 - 10;
            ctx.moveTo(x + f.radius, y);
            ctx.arc(x, y, f.radius, 0, Math.PI * 2);
        }
        ctx.fill();
    }

    function draw(ctx, travel = 0, night = 0, snow = 0, time = 0) {
        const ratio = Math.min(2, Math.max(1, window.devicePixelRatio || 1));
        if (!layers || ratio !== pixelRatio) {
            pixelRatio = ratio;
            layers = makeLayers();
        }
        ctx.save();
        panorama(ctx, travel, night === 1, snow);
        if (night > 0 && night < 1) {
            // Blend finished landscapes so antialiased pine needles and ridges
            // keep their coverage from the first transition frame to the last.
            if (!nightFrame) nightFrame = document.createElement("canvas").getContext("2d");
            const frame = nightFrame.canvas;
            if (frame.width !== ctx.canvas.width) frame.width = ctx.canvas.width;
            if (frame.height !== ctx.canvas.height) frame.height = ctx.canvas.height;
            nightFrame.setTransform(ctx.getTransform());
            panorama(nightFrame, travel, true, snow);
            ctx.save();
            ctx.resetTransform();
            ctx.globalAlpha = night;
            ctx.drawImage(frame, 0, 0);
            ctx.restore();
        }
        if (snow > 0) {
            ctx.globalAlpha = snow * .19;
            ctx.fillStyle = `rgb(${203 - 62 * night}, ${218 - 61 * night}, ${226 - 44 * night})`;
            ctx.fillRect(0, 0, width, height);
            ctx.globalAlpha = snow * .90;
            snowfall(ctx, travel, time);
        }
        ctx.restore();
    }

    window.KanshanScenery = { draw };
})();
