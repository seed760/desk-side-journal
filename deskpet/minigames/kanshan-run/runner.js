(() => {
    "use strict";
    const $ = id => document.getElementById(id);
    const game = new KanshanRun.Game();
    const canvas = $("world");
    const ctx = canvas.getContext("2d");
    const sprite = new Image();
    const screen = $("screen");
    const overlay = $("overlay");
    const action = $("action");
    const sound = $("sound");
    const pause = $("pause");
    const jumping = new Set();
    const crouching = new Set();
    const particles = [];
    const storageKey = "kanshan-run.v1.";
    const environmentFadeSeconds = 1.2;
    let lastTime = 0, frame = 0, clock = 0, audio = null, ready = false;
    let gaitCycle = 0;
    let night = 0, snow = 0;
    let scale = 1, cropY = 0;
    const wallet = window.chrome && window.chrome.webview;
    let settlement = "";
    let distanceReported = false;

    if (wallet) wallet.addEventListener("message", event => {
        if (event.data === "retry-distance") {
            setTimeout(() => { distanceReported = false; reportDistance(); }, 1500);
            return;
        }
        if (game.phase !== "over") return;
        if (event.data === "paid:" + game.coins) settlement = "paid";
        else if (event.data === "payment-pending") settlement = "retry";
        else return;
        syncPhase();
    });

    function settleRound() {
        settlement = "pending";
        wallet.postMessage("finish:" + game.coins + (game.distance >= 11126 ? ":distance" : ""));
    }

    function reportDistance() {
        if (wallet && !distanceReported && game.distance >= 11126) {
            distanceReported = true;
            wallet.postMessage("distance:" + game.distance);
        }
    }

    function read(key) {
        try { return localStorage.getItem(storageKey + key); } catch { return null; }
    }
    function write(key, value) {
        try { localStorage.setItem(storageKey + key, String(value)); } catch { /* Local play can continue with an ephemeral record. */ }
    }
    let best = Math.max(0, parseInt(read("best"), 10) || 0);
    let audible = read("muted") !== "1";
    $("best").textContent = best;

    function icon(button, name) {
        button.querySelector("use").setAttribute("href", "#i-" + name);
    }
    function label(button, name) {
        button.title = name;
        button.setAttribute("aria-label", name);
    }
    function showSound() {
        icon(sound, audible ? "sound" : "muted");
        label(sound, audible ? "关闭音效" : "开启音效");
        sound.setAttribute("aria-pressed", String(audible));
    }
    function enableAudio() {
        if (!audible || !window.AudioContext) return;
        try {
            if (!audio) audio = new AudioContext();
            if (audio.state === "suspended") audio.resume().catch(() => {});
        } catch { audio = null; }
    }
    function note(from, to, duration, volume, delay = 0) {
        if (!audible || !audio || audio.state !== "running") return;
        const when = audio.currentTime + delay;
        const osc = audio.createOscillator(), gain = audio.createGain();
        osc.type = "sine";
        osc.frequency.setValueAtTime(from, when);
        osc.frequency.exponentialRampToValueAtTime(to, when + duration);
        gain.gain.setValueAtTime(.0001, when);
        gain.gain.exponentialRampToValueAtTime(volume, when + .012);
        gain.gain.exponentialRampToValueAtTime(.0001, when + duration);
        osc.connect(gain).connect(audio.destination);
        osc.onended = () => { osc.disconnect(); gain.disconnect(); };
        osc.start(when); osc.stop(when + duration + .01);
    }
    function syncScore() {
        if ($("distance").textContent !== String(game.distance)) $("distance").textContent = game.distance;
        if ($("coins").textContent !== String(game.coins)) $("coins").textContent = game.coins;
    }
    function syncPhase() {
        const running = game.phase === "running", paused = game.phase === "paused", over = game.phase === "over";
        overlay.hidden = running;
        overlay.toggleAttribute("data-panel", paused || over);
        $("message").textContent = over ? "撞到啦！" : paused ? "稍作休息" : "";
        $("result").hidden = !over;
        if (over) {
            let result = "跑了 " + game.distance + " m，捡到 " + game.coins + " 枚 Token";
            if (settlement === "paid") result += "（已结算到商店）";
            if (settlement === "pending") result += "（正在结算）";
            if (settlement === "retry") result += "（钱包暂不可用）";
            $("result").textContent = result;
        }
        const unpaid = settlement === "pending" || settlement === "retry";
        action.querySelector("span").textContent = over ? (unpaid ? "重新结算" : "再跑一次") : paused ? "继续奔跑" : "开始奔跑";
        $("retry-key").hidden = !over;
        if (over) action.setAttribute("aria-keyshortcuts", "R");
        else action.removeAttribute("aria-keyshortcuts");
        icon(action, over ? "retry" : "play");
        pause.disabled = !(running || paused);
        icon(pause, paused ? "play" : "pause");
        label(pause, paused ? "继续游戏 (P)" : "暂停游戏 (P)");
        syncScore();
    }
    function releaseInputs() {
        jumping.clear(); crouching.clear();
        game.setDuck(false);
    }
    function startOrResume() {
        if (!ready || game.phase === "running") return;
        if (game.phase === "over" && wallet && settlement !== "paid") {
            settleRound(); syncPhase(); return;
        }
        enableAudio(); releaseInputs();
        if (game.phase === "paused") game.resume();
        else {
            particles.length = 0;
            clock = 0; gaitCycle = 0; night = 0; snow = 0;
            game.start();
            settlement = "";
            distanceReported = false;
            if (wallet) wallet.postMessage("start");
        }
        syncPhase();
        screen.focus({preventScroll: true});
        lastTime = 0;
        invalidate();
    }
    function halt() {
        if (game.phase !== "running") return;
        game.pause(); releaseInputs(); syncPhase(); invalidate();
    }
    function togglePause() {
        if (game.phase === "paused") startOrResume();
        else halt();
    }
    function pressJump(source) {
        if (!ready || jumping.has(source)) return;
        if (game.phase !== "running") { startOrResume(); return; }
        jumping.add(source);
        if (!game.player.grounded && !game.dropRequested) return;
        game.jump(); note(300, 465, .09, .06);
    }
    function liftJump(source) {
        if (jumping.delete(source) && !jumping.size) game.releaseJump();
    }
    function setCrouch(source, held) {
        const wasHeld = crouching.size > 0;
        if (held) crouching.add(source); else crouching.delete(source);
        const isHeld = crouching.size > 0;
        if (wasHeld !== isHeld) game.setDuck(isHeld);
    }
    action.addEventListener("click", startOrResume);
    pause.addEventListener("click", () => { togglePause(); screen.focus({preventScroll: true}); });
    sound.addEventListener("click", () => {
        audible = !audible; write("muted", audible ? 0 : 1);
        showSound(); enableAudio(); note(740, 985, .12, .06);
        if (game.phase === "running") screen.focus({preventScroll: true});
    });
    const jumpKeys = new Set(["Space", "ArrowUp", "KeyW"]);
    const duckKeys = new Set(["ArrowDown", "KeyS"]);
    window.addEventListener("keydown", event => {
        if (event.altKey || event.ctrlKey || event.metaKey) return;
        if (event.code === "Space" && event.target.closest("button")) return;
        if (event.code === "KeyR" && game.phase === "over") {
            event.preventDefault(); if (!event.repeat) startOrResume();
        } else if (jumpKeys.has(event.code)) {
            event.preventDefault(); if (!event.repeat && game.phase !== "over") pressJump(event.code);
        } else if (duckKeys.has(event.code)) {
            event.preventDefault(); if (!event.repeat && game.phase === "running") setCrouch(event.code, true);
        } else if (event.code === "KeyP" || event.code === "Escape") {
            event.preventDefault(); if (!event.repeat) togglePause();
        }
    });
    window.addEventListener("keyup", event => {
        if (jumpKeys.has(event.code)) liftJump(event.code);
        if (duckKeys.has(event.code)) setCrouch(event.code, false);
    });
    function bindHold(element, down, up) {
        element.addEventListener("pointerdown", event => {
            if (event.button !== 0 || event.target.closest("#action")) return;
            event.preventDefault(); element.setPointerCapture(event.pointerId); down(event.pointerId);
        });
        for (const type of ["pointerup", "pointercancel", "lostpointercapture"])
            element.addEventListener(type, event => up(event.pointerId));
    }
    bindHold(screen, pressJump, liftJump);
    bindHold($("jump"), pressJump, liftJump);
    bindHold($("duck"), id => { if (game.phase === "running") setCrouch(id, true); }, id => setCrouch(id, false));
    window.addEventListener("blur", halt);
    document.addEventListener("visibilitychange", () => { if (document.hidden) halt(); });

    function path(d, fill, stroke, width) {
        const shape = new Path2D(d);
        if (fill) { ctx.fillStyle = fill; ctx.fill(shape); }
        if (stroke) { ctx.strokeStyle = stroke; ctx.lineWidth = width; ctx.stroke(shape); }
    }
    function oval(x, y, rx, ry, fill) {
        ctx.fillStyle = fill; ctx.beginPath(); ctx.ellipse(x, y, rx, ry, 0, 0, Math.PI * 2); ctx.fill();
    }
    function star(x, y, size, color) {
        ctx.save(); ctx.translate(x, y); ctx.scale(size, size);
        path("M0-1 Q.12-.12 1 0 Q.12.12 0 1 Q-.12.12-1 0 Q-.12-.12 0-1Z", color);
        ctx.restore();
    }
    function token(item) {
        ctx.save(); ctx.translate(item.x, item.y + Math.sin(clock * 3.5 + item.x * .013 + game.travel * .013) * 1.3);
        ctx.rotate(-.12);
        const rim = "M-5-12 5-12 12-6 12 5 6 12-5 12-12 6-12-5Z";
        ctx.translate(0, 1.4); path(rim, "#3184b6", "#35567b", 2.1);
        ctx.translate(0, -2.3); path(rim, "#79d8ff", "#35567b", 1.9);
        path("M-4-9 4-9 9-4 9 4 4 9-4 9-9 4-9-4Z", "#4badec", "#d6faff", 1.35);
        path("M-5-4H6l-.9 2.4H1.7L-.1 6h-3l1.9-7.6h-4.6Z", "#fffcdf");
        path("M-10-5-6-10-2-10", null, "#fffadf", 1.8);
        ctx.restore();
    }
    function marker() {
        if (game.travel > 105) return;
        ctx.save(); ctx.translate(61 - game.travel, KanshanRun.GROUND);
        oval(1, 0, 11, 2.4, "#84a8ad70");
        path("M-1 0 -3-48 0-49 3 0Z", "#bba188", "#64717b", 1.5);
        path("M-3-47Q7-52 23-45l-5 5 5 4q-12-3-25 1Z", "#ed997c", "#7c675f", 1.6);
        path("M6-45l4 3-4 3m7-6 4 3-4 3", null, "#fff2ca", 1.7);
        ctx.restore();
    }
    function paint() {
        ctx.setTransform(scale, 0, 0, scale, 0, -cropY);
        ctx.lineCap = "round"; ctx.lineJoin = "round";
        KanshanScenery.draw(ctx, game.travel, night, snow, clock);
        marker();
        for (const obstacle of game.obstacles) KanshanHazards.draw(ctx, obstacle, clock);
        for (const t of game.tokens) token(t);
        const p = game.player;
        const altitude = Math.min(1, (KanshanRun.GROUND - p.y) / 140);
        oval(p.x, KanshanRun.GROUND + 1, 25 - 11 * altitude, 4.2 - 1.6 * altitude, "rgba(94,126,140," + (.32 - .12 * altitude) + ")");
        let pose = Math.floor(gaitCycle * 16);
        if (game.phase === "ready") pose = 17;
        else if (game.phase === "over") pose = 18;
        else if (!p.grounded) pose = 16;
        else if (p.ducking) pose = 19 + Math.floor(gaitCycle * 8);
        // Draw kicked-up snow behind the rear foot so the foot stays visible through toe-off.
        if (game.phase === "running" && p.grounded) {
            for (let i = 0; i < 3; i++) {
                const t = (clock * 2.5 + i / 3) % 1;
                oval(p.x - 17 - 22 * t, p.y - 3 - Math.sin(t * Math.PI) * 5, 3.7 - 2 * t, 2.2 - t, "rgba(252,252,240," + (.8 - .7*t) + ")");
            }
        }
        const spriteScale = 0.35;
        if (ready) ctx.drawImage(sprite, pose * 240, 0, 240, 280,
            p.x - 120 * spriteScale, p.y - 276 * spriteScale, 240 * spriteScale, 280 * spriteScale);
        for (const f of particles) {
            const left = 1 - f.age / .39;
            for (let j = 0; j < 4; j++) {
                const a = j * Math.PI / 2 + .6;
                star(f.x + Math.cos(a) * (11 + f.age * 34), f.y + Math.sin(a) * (9 + f.age * 28) - f.age * 28,
                    4.5 * left, j % 2 ? "#fffce3" : "#359ed3");
            }
        }
    }
    function loop(now) {
        frame = 0;
        const dt = lastTime ? (now - lastTime) / 1000 : 0;
        lastTime = now;
        if (game.phase === "running") {
            const elapsed = Math.min(dt, .1);
            clock += elapsed;
            // Two footfalls per cycle. Advance phase continuously as the course speeds up.
            gaitCycle = (gaitCycle + elapsed * (1.08 + game.speed / 392)) % 1;
            for (const f of particles) f.age += elapsed;
            while (particles.length && particles[0].age >= .39) particles.shift();
            for (const pickup of game.tick(elapsed)) {
                particles.push({x: pickup.x, y: pickup.y, age: 0});
                note(835, 835, .085, .07); note(1250, 1250, .13, .055, .055);
            }
            const fade = elapsed / environmentFadeSeconds;
            night = game.environment.night ? Math.min(1, night + fade) : Math.max(0, night - fade);
            snow = game.environment.snow ? Math.min(1, snow + fade) : Math.max(0, snow - fade);
            reportDistance();
            if (game.phase === "over") {
                if (wallet) settleRound();
                note(265, 115, .28, .09);
                if (game.distance > best) {
                    best = game.distance; $("best").textContent = best; write("best", best);
                }
                releaseInputs(); syncPhase();
            } else syncScore();
        }
        paint();
        if (game.phase === "running") invalidate();
    }
    function invalidate() { if (!frame) frame = requestAnimationFrame(loop); }
    function resize() {
        const dpr = Math.min(window.devicePixelRatio || 1, 3);
        canvas.width = Math.max(1, Math.round(canvas.clientWidth * dpr));
        canvas.height = Math.max(1, Math.round(canvas.clientHeight * dpr));
        scale = Math.max(canvas.width / 960, canvas.height / 400);
        cropY = Math.max(0, (400 * scale - canvas.height) / 2);
        invalidate();
    }
    new ResizeObserver(resize).observe(canvas);
    window.addEventListener("resize", resize);
    sprite.onload = () => { ready = true; action.disabled = false; syncPhase(); invalidate(); };
    sprite.onerror = () => { $("message").textContent = "看山的动画未能载入"; action.hidden = true; };
    sprite.src = "assets/kanshan.png?v=0.1.3";
    showSound();
    resize();
})();
