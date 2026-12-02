(function () {
    "use strict";

    const { WIDTH, EDGE, STANDING_HEIGHT, CROUCH_HEIGHT, HIGH_LANE, LOW_LANE, STAGGER_TIME } =
        typeof module !== "undefined" && module.exports ? require("./engine.js") : window.KanshanFight;
    const CLOSE_VIEW = 960;
    const FIGHTER_SCALE = .51;
    const GUARD_RAISE_TIME = .075;
    const GUARD_IMPACT_TIME = .12;
    // Contact pixels on each fighter's right-facing impact cel (384 by 320).
    const GUARD_CONTACT = {
        player: { front: [256, 224], rear: [193, 184] },
        cpu: { front: [250, 231], rear: [199, 212] }
    };
    const WALK_FRAMES = ["walk1", "walk2", "walk3", "walk4"];
    const POSES = ["idle", "punch", "wave", "crouch", "guard-raise", "guard-impact", "jump", "low", ...WALK_FRAMES];
    const PALETTES = {
        player: { ink: "#205878", edge: "#1786ae", mid: "#43d6ed", light: "#d8fffa" },
        cpu: { ink: "#873b30", edge: "#bd5133", mid: "#ff9545", light: "#fff0aa" }
    };

    function limit(value, min, max) { return Math.max(min, Math.min(max, value)); }
    function laneHeight(lane) { return lane === "low" ? LOW_LANE : HIGH_LANE; }

    // World coordinates use the engine's horizontal position and positive-up altitude.
    // floor is the height of the top of the camera above the stone platform.
    function frameCamera(previous, actors, aspect, dt) {
        const left = Math.min(actors[0].x, actors[1].x);
        const right = Math.max(actors[0].x, actors[1].x);
        const gap = right - left;
        const headroom = Math.max(...actors.map(actor => {
            const who = actor.fighter;
            const size = who.crouching ? CROUCH_HEIGHT : STANDING_HEIGHT;
            const label = who.pose === "stagger" || (who.id === "cpu" && who.pose === "windup") ? 44 : 12;
            return actor.lift + size + label;
        }));
        // Raise the view before pulling back on a high jump. Leave enough platform
        // under the feet for the shadow even with one fighter at the jump apex.
        const safeSpan = Math.max(CLOSE_VIEW, gap + 2 * EDGE, headroom / (.95 * aspect));
        const distanceSpan = CLOSE_VIEW + Math.max(0, gap - 480) * .74;
        const targetSpan = Math.min(WIDTH, Math.max(safeSpan, distanceSpan, (headroom + 41) / aspect));
        const blend = previous ? 1 - Math.exp(-dt * 6) : 1;
        const approach = (old, goal) => old + (goal - old) * blend;
        const span = limit(previous ? approach(previous.span, targetSpan) : targetSpan, Math.min(WIDTH, safeSpan), WIDTH);
        const height = span * aspect;
        const mid = (left + right) / 2;
        const targetLeft = limit(mid - span / 2, 0, WIDTH - span);
        // While easing toward the midpoint neither fighter is allowed to leave the shot.
        const viewLeft = limit(previous ? approach(previous.left, targetLeft) : targetLeft,
            Math.max(0, right + EDGE - span), Math.min(WIDTH - span, left - EDGE));
        const targetFloor = Math.max(height * .90, headroom + 6);
        const oldFloor = previous ? previous.floor / previous.height * height : targetFloor;
        const floor = limit(approach(oldFloor, targetFloor), Math.max(headroom, height * .90), height * .95);
        return { left: viewLeft, span, floor, height };
    }

    function backdropRect(image, aspect) {
        const baseline = .90;
        const maxHeight = WIDTH * aspect;
        // The canvas is taller in narrow windows. Cover the whole arena in world
        // units once, so zooming and panning scroll a single continuous painting.
        const scale = Math.max(WIDTH / image.width, maxHeight * .95 / (image.height * baseline),
            maxHeight * .11 / (image.height * (1 - baseline)));
        const width = image.width * scale, height = image.height * scale;
        return { x: (WIDTH - width) / 2, y: -height * baseline, width, height };
    }

    // A complete four-pose stride covers 112 world units. Reverse the sequence
    // when backing up while continuing to face the opponent. Collision at a wall
    // consumes no stride distance.
    function walkFrame(phase) {
        const index = Math.floor(phase / 28);
        return WALK_FRAMES[(index % 4 + 4) % 4];
    }

    function loadImage(path) {
        return new Promise((resolve, reject) => {
            const image = new Image();
            image.onload = () => resolve(image);
            image.onerror = () => reject(new Error("无法读取擂台素材 " + path));
            image.src = path;
        });
    }

    function ellipse(ctx, x, y, rx, ry, color) {
        ctx.beginPath();
        ctx.ellipse(x, y, rx, ry, 0, 0, Math.PI * 2);
        ctx.fillStyle = color;
        ctx.fill();
    }

    // Curves that trail the ball remain behind its direction of travel, including
    // when a fighter crosses over an opponent. A low wave skims the stone floor.
    function drawWave(ctx, wave, floor, time) {
        const color = PALETTES[wave.owner];
        const low = wave.lane === "low";
        const pulse = Math.sin(time * 24 + wave.id);
        ctx.save();
        ctx.translate(wave.x, floor - laneHeight(wave.lane));
        ctx.scale(wave.facing, low ? .70 : 1);
        ctx.lineJoin = "round";
        ctx.fillStyle = color.edge;
        ctx.strokeStyle = color.ink;
        ctx.lineWidth = 1.9;
        ctx.beginPath();
        ctx.moveTo(-39, 2);
        ctx.quadraticCurveTo(-20, -3, -29, -13);
        ctx.quadraticCurveTo(-14, -7, -9, -12);
        ctx.bezierCurveTo(17, -23 - pulse, 27, 4, 10, 12);
        ctx.quadraticCurveTo(-3, 18, -27, 12);
        ctx.quadraticCurveTo(-12, 5, -39, 2);
        ctx.fill(); ctx.stroke();
        ctx.fillStyle = color.mid;
        ctx.beginPath();
        ctx.moveTo(-22, 0);
        ctx.quadraticCurveTo(-9, -4, -7, -9);
        ctx.bezierCurveTo(11, -14, 22, 1, 9, 9);
        ctx.quadraticCurveTo(0, 15, -18, 8);
        ctx.quadraticCurveTo(-8, 5, -22, 0);
        ctx.fill();
        ellipse(ctx, 5, 0, 7, 5.2, color.light);
        ctx.strokeStyle = color.light;
        ctx.lineWidth = 1.8;
        ctx.beginPath();
        ctx.moveTo(-17, -13);
        ctx.quadraticCurveTo(1, -24 - 2 * pulse, 13, -14);
        ctx.moveTo(-25, 7);
        ctx.lineTo(-33 - pulse * 3, 8);
        if (low) {
            ctx.moveTo(-18, 29);
            ctx.quadraticCurveTo(-4, 34, 10, 26);
        }
        ctx.stroke();
        ctx.restore();
    }

    function drawRead(ctx, state, floor) {
        const who = state.fighter;
        if (who.pose === "stagger") {
            ctx.save();
            ctx.translate(state.x, floor - state.lift - STANDING_HEIGHT - 21);
            ctx.fillStyle = "#75402d"; ctx.strokeStyle = "#ffdf8d"; ctx.lineWidth = 1.5;
            ctx.beginPath();
            ctx.moveTo(-31, -10); ctx.lineTo(33, -10); ctx.lineTo(29, 10);
            ctx.lineTo(-3, 10); ctx.lineTo(-7, 14); ctx.lineTo(-9, 10); ctx.lineTo(-34, 10);
            ctx.closePath(); ctx.fill(); ctx.stroke();
            ctx.fillStyle = "#fff0bb";
            ctx.font = 'bold 14px "Microsoft YaHei UI", sans-serif';
            ctx.textAlign = "center"; ctx.textBaseline = "middle";
            ctx.fillText("失衡", 0, -.5);
            ctx.fillRect(-26, 6.6, 52 * limit(who.stagger / STAGGER_TIME, 0, 1), 1.8);
            ctx.restore();
            return;
        }
        if (who.pose !== "windup" || !who.attack || who.id !== "cpu") return;
        const low = who.attack.lane === "low";
        const ratio = limit(who.attack.elapsed / who.attack.windup, 0, 1);
        const x = state.x;
        const y = floor - state.lift - (low ? CROUCH_HEIGHT : STANDING_HEIGHT) - 23;
        ctx.save();
        ctx.translate(x, y);
        const bump = 1 + Math.sin(ratio * Math.PI) * .04;
        ctx.scale(bump, bump);
        ctx.beginPath();
        ctx.moveTo(-29, -10); ctx.lineTo(32, -10); ctx.lineTo(29, 10);
        ctx.lineTo(3, 10); ctx.lineTo(-1, 15); ctx.lineTo(-4, 10); ctx.lineTo(-32, 10);
        ctx.closePath();
        ctx.fillStyle = low ? "#186070" : "#a14731";
        ctx.fill();
        ctx.lineWidth = 1.5; ctx.strokeStyle = "#fff1c9"; ctx.stroke();
        ctx.beginPath();
        const up = low ? -1 : 1;
        ctx.moveTo(-23, 2 * up); ctx.lineTo(-18, -4 * up); ctx.lineTo(-13, 2 * up);
        ctx.lineWidth = 2.3; ctx.stroke();
        if (who.attack.kind === "wave") ellipse(ctx, -18, 4.2 * up, 2.1, 1.5, "#fff1c9");
        ctx.fillStyle = "#fff8df"; ctx.font = 'bold 13px "Microsoft YaHei UI", sans-serif';
        ctx.textAlign = "center"; ctx.textBaseline = "middle";
        ctx.fillText(low ? "下段" : "上段", 6, .5);
        ctx.fillStyle = "#fff0a0"; ctx.fillRect(-26, 7.5, 50 * ratio, 1.3);
        ctx.restore();
    }

    class FightArena {
        constructor(canvas) {
            this.canvas = canvas;
            this.ctx = canvas.getContext("2d");
            this.frames = { player: {}, cpu: {} };
            this.time = 0;
            this.effects = [];
            this.reduceMotion = window.matchMedia && window.matchMedia("(prefers-reduced-motion: reduce)").matches;
        }

        load() {
            if (!this.loading) {
                const entries = [loadImage("assets/arena.webp").then(image => { this.backdrop = image; })];
                for (const [side, prefix] of [["player", "hero"], ["cpu", "rival"]]) {
                    for (const pose of POSES) {
                        entries.push(loadImage("assets/" + prefix + "-" + pose + ".png")
                            .then(image => { this.frames[side][pose] = image; }));
                    }
                }
                this.loading = Promise.all(entries).catch(error => { this.loading = null; throw error; });
            }
            return this.loading;
        }

        actor(who, other, ready) {
            const facing = who.facing;
            const close = Math.abs(who.y - other.y) < 36
                ? Math.max(0, 133 - Math.abs(who.x - other.x)) * .46 : 0;
            const displayedX = ready ? WIDTH / 2 + (who.id === "player" ? -272 : 272) : who.x - facing * close;
            const x = limit(displayedX, EDGE, WIDTH - EDGE);
            const track = this.gait[who.id];
            if (track.x != null && who.pose === "walk") track.phase += (who.x - track.x) * facing;
            track.x = who.x;
            return { fighter: { ...who, attack: who.attack && { ...who.attack } },
                x, lift: who.y, stride: walkFrame(track.phase) };
        }

        guardFrame(who, events) {
            if (!who.guarding || who.pose !== "guard") {
                delete this.guards[who.id];
                return null;
            }
            if (this.reduceMotion) return "crouch";
            const blocked = events.some(e => e.type === "block" && e.target === who.id && e.count === 1);
            if (blocked) {
                this.guards[who.id] = { frame: "guard-impact", until: this.time + GUARD_IMPACT_TIME };
            } else if (!this.guards[who.id]) {
                this.guards[who.id] = { frame: "guard-raise", until: this.time + GUARD_RAISE_TIME };
            }
            const guard = this.guards[who.id];
            return this.time < guard.until ? guard.frame : "crouch";
        }

        drawFighter(actor, floor, ready, koAge) {
            const ctx = this.ctx, who = actor.fighter, attack = who.attack;
            const clock = this.reduceMotion ? 0 : this.poseTime + (who.id === "cpu" ? .43 : 0);
            let pose = who.y > 0 ? "jump" : who.guarding ? (actor.guardFrame || "crouch") : who.pose === "walk" ? actor.stride : "idle";
            let offset = 0, angle = 0;
            if (who.pose === "windup" || who.pose === "attack") {
                const windup = Math.min(1, attack.elapsed / attack.windup);
                const recovery = Math.max(0, (attack.elapsed - attack.windup) / (attack.duration - attack.windup));
                if (!attack.fired) {
                    offset = -7 * windup;
                    angle = -.045 * windup;
                    // Drop both gloves as soon as a low attack is committed.
                    if (attack.lane === "low") pose = "low";
                } else {
                    pose = attack.lane === "low" ? "low" : attack.kind;
                    offset = (attack.kind === "punch" ? 18 : 9) * (1 - recovery);
                    angle = .035 * (1 - recovery);
                }
                // Air attacks keep the lifted knees throughout their arc.
                if (who.y > 0) pose = "jump";
            } else if (who.pose === "stagger") {
                const wobble = this.reduceMotion ? 0 : Math.sin(who.stagger * 14);
                angle = -.16 + .047 * wobble;
                offset = -9 + 2.5 * wobble;
            } else if (who.pose === "hurt") {
                offset = -4 - 7 * who.hurt / .16;
                angle = -.13 * who.hurt / .16;
            } else if (who.pose === "ko") {
                const fall = this.reduceMotion ? 1 : limit(koAge / .29, 0, 1);
                angle = -1.42 * Math.sin(fall * Math.PI / 2);
                offset = -9 * fall;
            }
            const image = this.frames[who.id][pose];
            if (!image) return;
            const scale = ready ? .73 : FIGHTER_SCALE;
            const idleSway = who.pose === "idle" && !this.reduceMotion ? Math.sin(clock * 3.4) * .008 : 0;
            let rootX = actor.x + who.facing * offset;
            if (who.pose === "ko") {
                // The fallen body is nearly a full standing height wide. Slide its
                // pivot inward if the back of the head would disappear into a wall.
                const reach = Math.max(EDGE, STANDING_HEIGHT * Math.abs(Math.sin(angle)) + 12);
                rootX = limit(rootX, reach, WIDTH - reach);
            }
            ctx.save();
            ctx.translate(rootX, floor - actor.lift);
            ctx.scale(who.facing, 1);
            ctx.rotate(angle + idleSway);
            ctx.scale(scale, scale);
            ctx.drawImage(image, -192, -318, 384, 320);
            ctx.restore();
        }

        addEffects(events, actors) {
            for (const event of events) {
                if (event.type === "block") {
                    // Face the arriving blow, even if the attacker has crossed
                    // over since a projectile was launched.
                    const guard = actors.find(a => a.fighter.id === event.target);
                    const facing = guard.fighter.facing;
                    const side = facing !== event.facing ? "front" : "rear";
                    const [pawX, pawY] = GUARD_CONTACT[event.target][side];
                    const x = guard.x + facing * (pawX - 192) * FIGHTER_SCALE;
                    const height = (318 - pawY) * FIGHTER_SCALE;
                    this.effects.push({ ...event, x, lift: guard.lift, height,
                        age: 0, life: event.count === 2 ? .28 : .22 });
                    continue;
                }
                if (event.type !== "hit" && event.type !== "swing" && event.type !== "wave") continue;
                const hit = event.type === "hit";
                const actor = actors.find(a => a.fighter.id === (hit ? event.target : event.owner));
                const reach = event.type === "swing" ? 82 : 55;
                const x = hit ? actor.x - event.facing * 25 : actor.x + event.facing * reach;
                const attacker = hit ? actors.find(a => a.fighter.id === event.owner) : actor;
                const lift = event.type === "swing" || (hit && event.kind === "punch") ? attacker.lift : 0;
                this.effects.push({ ...event, x, lift, age: 0, life: hit ? .23 : .14 });
                if (hit) this.hitHold = this.reduceMotion ? 0 : .035;
            }
        }

        drawEffect(fx, floor) {
            const ctx = this.ctx, t = fx.age / fx.life, fade = 1 - t;
            const color = PALETTES[fx.owner];
            ctx.save();
            const height = fx.type === "block" ? fx.height : laneHeight(fx.lane);
            ctx.translate(fx.x, floor - height - fx.lift);
            ctx.scale(fx.facing, 1);
            ctx.globalAlpha = fade;
            if (fx.type === "block") {
                // A cool crescent catches the first high blow on the gloves.
                // The second splits the crescent into two amber fragments.
                const broken = fx.count === 2;
                const size = broken ? .86 : .73;
                ctx.scale(size, size);
                ctx.lineCap = "round";
                ctx.strokeStyle = broken ? "#71432d" : "#206376";
                for (let pass = 0; pass < 2; pass++) {
                    if (pass) ctx.strokeStyle = broken ? "#ffdc78" : "#ddfbff";
                    ctx.lineWidth = pass ? 3 : 6;
                    ctx.beginPath();
                    if (broken) {
                        ctx.moveTo(-4 - 7*t, -24 - 6*t); ctx.lineTo(4 - 7*t, -10 - 6*t);
                        ctx.lineTo(-2 - 7*t, -4 - 6*t);
                        ctx.moveTo(9 + 8*t, 2 + 6*t); ctx.lineTo(2 + 8*t, 9 + 6*t);
                        ctx.lineTo(6 + 8*t, 24 + 6*t);
                    } else {
                        ctx.moveTo(7, -23); ctx.quadraticCurveTo(-13 - 4*t, -2, 7, 21);
                        ctx.moveTo(-11 - 4*t, -6); ctx.lineTo(-18 - 5*t, -11);
                        ctx.moveTo(-12 - 4*t, 3); ctx.lineTo(-21 - 5*t, 4);
                    }
                    ctx.stroke();
                }
            } else if (fx.type === "hit") {
                const size = 14 + 23 * t;
                ctx.fillStyle = color.mid;
                ctx.strokeStyle = color.ink;
                ctx.lineWidth = 1.6;
                ctx.beginPath();
                for (let n = 0; n < 12; n++) {
                    const a = n * Math.PI / 6 + .18;
                    const r = n % 2 ? size * .31 : size * (n % 4 ? .87 : 1.18);
                    const x = Math.cos(a) * r, y = Math.sin(a) * r;
                    if (n) ctx.lineTo(x, y); else ctx.moveTo(x, y);
                }
                ctx.closePath(); ctx.fill(); ctx.stroke();
                ellipse(ctx, 0, 0, 6 + 4 * fade, 6, "#fff9da");
            } else {
                const wave = fx.type === "wave";
                ctx.strokeStyle = wave ? color.light : "#fff4c8";
                ctx.lineWidth = 2 + fade * 2;
                ctx.beginPath();
                ctx.ellipse(-6 + t * 8, 0, (wave ? 7 : 12) + t * 5, (wave ? 15 : 21) + t * 4,
                    wave ? 0 : -.3, -1.4, 1.42);
                ctx.stroke();
            }
            ctx.restore();
        }

        draw(game, dt, events = []) {
            const width = this.canvas.clientWidth;
            const height = this.canvas.clientHeight;
            if (!width || !height || !this.ctx) return;
            const dpr = Math.min(window.devicePixelRatio || 1, 3);
            const pixelsX = Math.round(width * dpr), pixelsY = Math.round(height * dpr);
            if (this.canvas.width !== pixelsX || this.canvas.height !== pixelsY) {
                this.canvas.width = pixelsX; this.canvas.height = pixelsY;
            }
            const ctx = this.ctx;
            ctx.setTransform(1, 0, 0, 1, 0, 0);
            ctx.clearRect(0, 0, pixelsX, pixelsY);
            let resetCamera = this.game !== game || this.round !== game.round;
            if (resetCamera) {
                this.effects = []; this.hitHold = 0; this.held = null; this.koAge = 0;
                this.guards = {};
                this.gait = { player: { x: null, phase: 0 }, cpu: { x: null, phase: 0 } };
                this.camera = null;
                this.game = game; this.round = game.round;
            }
            const elapsed = Number.isFinite(dt) ? limit(dt, 0, .1) : 0;
            this.time += elapsed;
            this.effects.forEach(fx => { fx.age += elapsed; });
            this.effects = this.effects.filter(fx => fx.age < fx.life);
            this.hitHold = Math.max(0, this.hitHold - elapsed);
            const ready = game.phase === "ready";
            let actors = [this.actor(game.player, game.cpu, ready), this.actor(game.cpu, game.player, ready)];
            for (const actor of actors) actor.guardFrame = this.guardFrame(actor.fighter, events);
            this.addEffects(events, actors);
            if (this.hitHold > 0 && this.held) {
                // A simultaneous hit can freeze a punch. Show a catch or a lost
                // guard immediately so the gloves still agree with the combat state.
                actors = actors.map((actor, i) =>
                    actor.guardFrame || this.held[i].guardFrame || actor.fighter.pose === "stagger" ? actor : this.held[i]);
            } else {
                this.poseTime = this.time;
            }
            this.held = actors;
            if (!game.player.hp || !game.cpu.hp) this.koAge += elapsed;
            const aspect = pixelsY / pixelsX;
            if (this.aspect !== aspect) resetCamera = true;
            this.aspect = aspect;
            this.camera = frameCamera(resetCamera ? null : this.camera, actors, aspect, elapsed);
            const scale = pixelsX / this.camera.span;
            ctx.setTransform(scale, 0, 0, scale, -this.camera.left * scale, this.camera.floor * scale);
            const floor = 0;
            if (this.backdrop) {
                const bg = backdropRect(this.backdrop, aspect);
                ctx.drawImage(this.backdrop, bg.x, bg.y, bg.width, bg.height);
            }
            for (const state of actors) {
                const lift = limit(state.lift / 214, 0, 1);
                ellipse(ctx, state.x, floor + 1, (ready ? 57 : 43) - 11 * lift,
                    7 - 3 * lift, "rgba(83,57,38," + (.31 - .13 * lift) + ")");
            }
            for (const state of actors) this.drawFighter(state, floor, ready, this.koAge);
            for (const wave of game.waves) drawWave(ctx, wave, floor, this.time);
            for (const effect of this.effects) this.drawEffect(effect, floor);
            for (const state of actors) drawRead(ctx, state, floor);
        }
    }

    if (typeof module !== "undefined" && module.exports) module.exports = { frameCamera, backdropRect, walkFrame, FightArena };
    if (typeof window !== "undefined") window.FightArena = FightArena;
})();
