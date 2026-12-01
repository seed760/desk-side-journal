(function () {
    "use strict";

    const WIDTH = 960;
    const POSES = ["idle", "punch", "wave", "crouch", "jump", "low"];
    const PALETTES = {
        player: { ink: "#205878", edge: "#1786ae", mid: "#43d6ed", light: "#d8fffa" },
        cpu: { ink: "#873b30", edge: "#bd5133", mid: "#ff9545", light: "#fff0aa" }
    };

    function limit(value, min, max) { return Math.max(min, Math.min(max, value)); }
    function laneHeight(lane) { return lane === "low" ? 27 : 113; }

    function loadImage(path) {
        return new Promise((resolve, reject) => {
            const image = new Image();
            image.onload = () => resolve(image);
            image.onerror = () => reject(new Error("无法读取角色动作图 " + path));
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
        if (who.pose !== "windup" || !who.attack || who.id !== "cpu") return;
        const low = who.attack.lane === "low";
        const ratio = limit(who.attack.elapsed / who.attack.windup, 0, 1);
        const x = limit(state.x, 39, WIDTH - 39);
        const y = Math.max(18, floor - state.lift - (low ? 111 : 166));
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
                const entries = [];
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
            const x = ready ? (who.id === "player" ? 208 : 752) : who.x - facing * close;
            return { fighter: { ...who, attack: who.attack && { ...who.attack } }, x, lift: who.y };
        }

        drawFighter(actor, floor, ready, koAge) {
            const ctx = this.ctx, who = actor.fighter, attack = who.attack;
            const clock = this.reduceMotion ? 0 : this.poseTime + (who.id === "cpu" ? .43 : 0);
            const walking = who.pose === "walk";
            const bob = walking ? Math.abs(Math.sin(clock * 12)) * 4 : (1 + Math.sin(clock * 3.7)) * 1.15;
            let pose = who.pose === "jump" ? "jump" : who.crouching ? "crouch" : "idle";
            let offset = 0, angle = 0, height = who.crouching ? .70 : 1;
            if (who.pose === "windup" || who.pose === "attack") {
                const windup = Math.min(1, attack.elapsed / attack.windup);
                const recovery = Math.max(0, (attack.elapsed - attack.windup) / (attack.duration - attack.windup));
                if (!attack.fired) {
                    offset = -7 * windup;
                    angle = -.045 * windup;
                } else {
                    pose = attack.lane === "low" ? "low" : attack.kind;
                    offset = (attack.kind === "punch" ? 18 : 9) * (1 - recovery);
                    angle = .035 * (1 - recovery);
                }
            } else if (who.pose === "hurt") {
                offset = -4 - 7 * who.hurt / .16;
                angle = -.13 * who.hurt / .16;
            } else if (who.pose === "ko") {
                const fall = this.reduceMotion ? 1 : limit(koAge / .29, 0, 1);
                angle = -1.42 * Math.sin(fall * Math.PI / 2);
                offset = -9 * fall;
            } else if (walking) {
                angle = .045 + Math.sin(clock * 12) * .022;
            }
            const image = this.frames[who.id][pose];
            if (!image) return;
            const scale = ready ? .73 : .51;
            ctx.save();
            ctx.translate(actor.x + who.facing * offset, floor - actor.lift - (who.hp && !who.crouching ? bob : 0));
            ctx.scale(who.facing, 1);
            ctx.rotate(angle);
            ctx.scale(scale, scale * height);
            ctx.drawImage(image, -192, -318, 384, 320);
            ctx.restore();
        }

        addEffects(events, actors) {
            for (const event of events) {
                if (event.type !== "hit" && event.type !== "swing" && event.type !== "wave") continue;
                const hit = event.type === "hit";
                const actor = actors.find(a => a.fighter.id === (hit ? event.target : event.owner));
                const x = hit ? actor.x - event.facing * 25 : actor.x + event.facing * (event.type === "swing" ? 82 : 55);
                const lift = event.type === "swing" ? actor.lift : 0;
                this.effects.push({ ...event, x, lift, age: 0, life: hit ? .23 : .14 });
                if (hit) this.hitHold = this.reduceMotion ? 0 : .035;
            }
        }

        drawEffect(fx, floor) {
            const ctx = this.ctx, t = fx.age / fx.life, fade = 1 - t;
            const color = PALETTES[fx.owner];
            ctx.save();
            ctx.translate(fx.x, floor - laneHeight(fx.lane) - fx.lift);
            ctx.scale(fx.facing, 1);
            ctx.globalAlpha = fade;
            if (fx.type === "hit") {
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
            const ctx = this.ctx, scale = pixelsX / WIDTH, floor = pixelsY / scale * .90;
            ctx.setTransform(1, 0, 0, 1, 0, 0);
            ctx.clearRect(0, 0, pixelsX, pixelsY);
            ctx.setTransform(scale, 0, 0, scale, 0, 0);
            if (this.game !== game || this.round !== game.round) {
                this.effects = []; this.hitHold = 0; this.held = null; this.koAge = 0;
                this.game = game; this.round = game.round;
            }
            const elapsed = Number.isFinite(dt) ? limit(dt, 0, .1) : 0;
            this.time += elapsed;
            this.effects.forEach(fx => { fx.age += elapsed; });
            this.effects = this.effects.filter(fx => fx.age < fx.life);
            this.hitHold = Math.max(0, this.hitHold - elapsed);
            const ready = game.phase === "ready";
            let actors = [this.actor(game.player, game.cpu, ready), this.actor(game.cpu, game.player, ready)];
            this.addEffects(events, actors);
            if (this.hitHold > 0 && this.held) actors = this.held;
            else {
                this.held = actors;
                this.poseTime = this.time;
            }
            if (!game.player.hp || !game.cpu.hp) this.koAge += elapsed;
            for (const state of actors) {
                const lift = state.lift / 74;
                ellipse(ctx, state.x, floor + 1, (ready ? 57 : 43) - 11 * lift,
                    7 - 3 * lift, "rgba(83,57,38," + (.31 - .13 * lift) + ")");
            }
            for (const state of actors) this.drawFighter(state, floor, ready, this.koAge);
            for (const wave of game.waves) drawWave(ctx, wave, floor, this.time);
            for (const effect of this.effects) this.drawEffect(effect, floor);
            for (const state of actors) drawRead(ctx, state, floor);
        }
    }

    window.FightArena = FightArena;
})();
