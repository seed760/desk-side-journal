(function () {
    "use strict";
    const $ = id => document.getElementById(id);
    const levels = ["轻松", "吃力", "艰难"];
    const rounds = ["第一局", "第二局", "第三局"];
    const outcomes = { win: "胜", loss: "负", draw: "平" };
    const keyMap = {
        ArrowLeft: "left", KeyA: "left", ArrowRight: "right", KeyD: "right",
        ArrowUp: "jump", KeyW: "jump", ArrowDown: "crouch", KeyS: "crouch",
        KeyJ: "punch", KeyK: "wave"
    };
    const storage = (() => { try { return window.localStorage; } catch (_) { return null; } })();
    function tournamentId() {
        const ints = crypto.getRandomValues(new Uint32Array(4));
        return Array.from(ints, value => value.toString(16).padStart(8, "0")).join("");
    }

    let game = new KanshanFight.Game();
    const wallet = new FightWallet(storage, tournamentId());
    const arena = new FightArena($("world"));
    let ready = false, artFailed = false, paused = false;
    let previousFrame = 0, soundOn = true, audio = null;
    try { soundOn = storage.getItem("kanshan-fight.sound") !== "off"; } catch (_) { }
    const held = new Map(), taps = new Set();
    let tapLow = false;
    const buttons = Array.from(document.querySelectorAll("[data-key]"));
    const chips = Array.from(document.querySelectorAll(".round-chip"));
    const hud = {};
    function segments(parent, count) {
        return Array.from({ length: count }, () => parent.appendChild(document.createElement("i")));
    }
    for (const id of ["player", "cpu"]) {
        const root = $(id);
        const life = root.querySelector(".life");
        const charges = root.querySelector(".charges");
        hud[id] = {
            hp: root.querySelector(".health b"), label: root.querySelector(".ammo-label"), life, charges,
            hearts: segments(life, 10), slots: segments(charges, 6)
        };
    }

    function updateWallet() {
        $("balance").textContent = String(wallet.balance);
        $("wallet-notice").hidden = wallet.saved;
        if (!wallet.saved) $("wallet-notice").textContent = "当前无法写入存档。新赢的蓝币会暂存在这个窗口中。";
    }
    window.addEventListener("storage", () => { wallet.refresh(); updateWallet(); });

    function updateSound() {
        const label = soundOn ? "关闭音效" : "开启音效";
        $("sound").setAttribute("aria-pressed", String(soundOn));
        $("sound").setAttribute("aria-label", label);
        $("sound").title = label;
        $("sound").querySelector("use").setAttribute("href", soundOn ? "#audio" : "#silent");
    }

    function enableAudio() {
        if (!soundOn) return;
        try {
            if (!audio) audio = new AudioContext();
            if (audio.state === "suspended") audio.resume().catch(() => {});
        } catch (_) { }
    }

    function tone(from, to, length, type = "sine", delay = 0) {
        if (!soundOn || !audio || audio.state !== "running") return;
        const start = audio.currentTime + delay;
        const osc = audio.createOscillator(), gain = audio.createGain();
        osc.type = type;
        osc.frequency.setValueAtTime(from, start);
        osc.frequency.exponentialRampToValueAtTime(to, start + length);
        gain.gain.setValueAtTime(.0001, start);
        gain.gain.exponentialRampToValueAtTime(.075, start + .008);
        gain.gain.exponentialRampToValueAtTime(.0001, start + length);
        osc.connect(gain); gain.connect(audio.destination);
        osc.start(start); osc.stop(start + length + .01);
        osc.onended = () => { osc.disconnect(); gain.disconnect(); };
    }

    function syncHud() {
        for (const id of ["player", "cpu"]) {
            const fighter = game[id], parts = hud[id];
            if (parts.hp.textContent !== String(fighter.hp)) parts.hp.textContent = String(fighter.hp);
            parts.life.setAttribute("aria-valuenow", String(fighter.hp));
            parts.hearts.forEach((bar, i) => bar.classList.toggle("full", i < fighter.hp));
            parts.slots.forEach((bar, i) => bar.classList.toggle("full", i < fighter.ammo));
            const charging = fighter.recharge > 0;
            parts.charges.classList.toggle("refilling", charging);
            if (charging) parts.charges.style.setProperty("--charge", ((1 - fighter.recharge / 6) * 100) + "%");
            const label = charging ? "回气 " + fighter.recharge.toFixed(1) + "s" : "气波 " + fighter.ammo + "/6";
            if (parts.label.textContent !== label) parts.label.textContent = label;
        }
    }

    function showCard(title, eyebrow, detail, action, showToken = false) {
        $("overlay").hidden = false;
        $("eyebrow").textContent = eyebrow;
        $("message").textContent = title;
        const line = $("detail");
        line.replaceChildren();
        if (showToken) {
            const icon = document.createElement("img");
            icon.src = "assets/token.svg"; icon.alt = "";
            line.appendChild(icon);
        }
        line.append(detail);
        $("action").querySelector("span").textContent = action;
        $("action").disabled = !ready && !artFailed;
        $("announce").textContent = [eyebrow, title, detail].join("，");
    }

    function syncPanel() {
        const next = Math.min(3, game.round + 1);
        const current = game.round || 1;
        $("round-num").textContent = String(current).padStart(2, "0");
        $("pause").hidden = game.phase !== "fighting" || paused;
        chips.forEach((chip, i) => {
            const result = game.results[i];
            const playing = game.phase === "fighting" && i + 1 === current;
            const upcoming = (game.phase === "ready" || game.phase === "between") && i + 1 === next;
            if (playing || upcoming) chip.setAttribute("aria-current", "step");
            else chip.removeAttribute("aria-current");
            chip.dataset.result = result ? result.outcome : "";
            chip.querySelector("small").textContent = result ? outcomes[result.outcome] : playing ? "对战中" : upcoming ? "待开打" : "待上场";
        });
        syncHud();
        if (game.phase === "ready") {
            showCard("三局挑战", "第一局 · 轻松", "每胜一局 +50 蓝币", ready ? "上擂台" : "准备中", true);
        } else if (game.phase === "fighting" && !paused) {
            $("overlay").hidden = true;
        } else if (paused) {
            showCard("暂停", rounds[current - 1] + " · " + levels[current - 1], "按 P 或点击继续", "继续对战");
        } else {
            const last = game.results[game.results.length - 1];
            const title = { win: "得胜", loss: "惜败", draw: "平手" }[last.outcome];
            if (game.phase === "finished") {
                const wins = game.results.filter(r => r.outcome === "win").length;
                showCard("三局收官", "第三局 · " + title, "本场 " + wins + " 胜 · 共得 " + (wins * 50) + " 蓝币", "再战三局", true);
            } else {
                const detail = last.outcome === "win" ? "+50 蓝币已计入余额" : "本局获得 0 蓝币";
                showCard(title, rounds[current - 1] + "结束", detail, "下一局 · " + levels[next - 1], last.outcome === "win");
            }
        }
    }

    function refreshKeys() {
        const active = new Set(held.values());
        buttons.forEach(button => button.classList.toggle("pressed", active.has(button.dataset.key)));
    }
    function clearKeys() {
        held.clear(); taps.clear(); tapLow = false; refreshKeys();
    }
    function press(source, key) {
        if (held.has(source) || game.phase !== "fighting" || paused) return;
        held.set(source, key);
        if (key === "jump" || key === "punch" || key === "wave") {
            taps.add(key);
            if ((key === "punch" || key === "wave") && Array.from(held.values()).includes("crouch")) tapLow = true;
        }
        refreshKeys();
    }
    function release(source) {
        if (held.delete(source)) refreshKeys();
    }
    function readInput() {
        const active = new Set(held.values());
        const input = {
            move: Number(active.has("right")) - Number(active.has("left")),
            crouch: active.has("crouch") || tapLow, jump: taps.has("jump"),
            punch: active.has("punch") || taps.has("punch"), wave: active.has("wave") || taps.has("wave")
        };
        taps.clear(); tapLow = false;
        return input;
    }
    function setPause(value) {
        if (game.phase !== "fighting" || paused === value) return;
        paused = value; clearKeys(); previousFrame = 0;
        syncPanel();
        if (!paused) $("arena").focus({ preventScroll: true });
    }
    function advance() {
        if (artFailed) { loadArt(); return; }
        if (!ready || $("guide").open) return;
        enableAudio(); clearKeys();
        if (paused) { setPause(false); return; }
        if (game.phase === "finished") {
            game = new KanshanFight.Game();
            wallet.startMatch(tournamentId()); updateWallet();
        }
        if (!game.startRound()) return;
        tone(380, 620, .13, "triangle");
        $("announce").textContent = rounds[game.round - 1] + "，" + levels[game.round - 1] + "，开打";
        syncPanel(); previousFrame = 0;
        $("arena").focus({ preventScroll: true });
    }

    function onEvents(events) {
        for (const e of events) {
            if (e.type === "swing") tone(184, 72, .085, "triangle");
            if (e.type === "wave") tone(520, 150, .13, "sine");
            if (e.type === "hit") tone(124, 43, .10, "triangle");
            if (e.type === "roundEnd") {
                wallet.record(e.round, e.outcome);
                wallet.refresh(); updateWallet();
                const win = e.outcome === "win";
                tone(win ? 410 : 290, win ? 500 : 220, .15, "triangle");
                tone(win ? 630 : 200, win ? 780 : 130, .23, "triangle", .15);
                clearKeys(); syncPanel();
            }
        }
    }

    function frame(now) {
        const dt = previousFrame ? Math.min(.06, (now - previousFrame) / 1000) : 0;
        previousFrame = now;
        let events = [];
        if (game.phase === "fighting" && !paused && dt > 0) {
            events = game.step(dt, readInput());
            onEvents(events);
            syncHud();
        }
        arena.draw(game, paused || document.hidden ? 0 : dt, events);
        requestAnimationFrame(frame);
    }

    $("action").addEventListener("click", advance);
    $("pause").addEventListener("click", () => setPause(true));
    $("sound").addEventListener("click", () => {
        soundOn = !soundOn;
        try { storage.setItem("kanshan-fight.sound", soundOn ? "on" : "off"); } catch (_) { }
        updateSound(); enableAudio(); tone(460, 600, .13);
    });
    $("help").addEventListener("click", () => {
        setPause(true);
        $("guide").showModal();
    });
    const pauseOnLeave = () => { clearKeys(); setPause(true); };
    window.addEventListener("blur", pauseOnLeave);
    document.addEventListener("visibilitychange", () => { if (document.hidden) pauseOnLeave(); });

    window.addEventListener("keydown", event => {
        if (event.ctrlKey || event.metaKey || event.altKey || $("guide").open) return;
        if (["KeyP", "Escape"].includes(event.code) && game.phase === "fighting") {
            event.preventDefault();
            if (!event.repeat) setPause(!paused);
        } else if (event.code === "Enter" && !$("overlay").hidden && !(event.target instanceof HTMLButtonElement)) {
            event.preventDefault();
            if (!event.repeat) advance();
        } else if (keyMap[event.code] && game.phase === "fighting" && !paused) {
            event.preventDefault();
            if (!event.repeat) press(event.code, keyMap[event.code]);
        }
    });
    window.addEventListener("keyup", event => release(event.code));
    buttons.forEach(button => {
        button.addEventListener("pointerdown", event => {
            if (event.button !== 0) return;
            event.preventDefault();
            button.setPointerCapture(event.pointerId);
            press(event.pointerId, button.dataset.key);
        });
        for (const type of ["pointerup", "pointercancel", "lostpointercapture"]) {
            button.addEventListener(type, event => release(event.pointerId));
        }
        // A native keyboard or assistive-technology click has no pointer events.
        button.addEventListener("click", event => {
            if (event.detail === 0) {
                press(button, button.dataset.key);
                requestAnimationFrame(() => release(button));
            }
        });
    });
    async function loadArt() {
        ready = false; artFailed = false;
        syncPanel();
        try {
            await arena.load();
            ready = true;
            syncPanel();
            requestAnimationFrame(frame);
        } catch (_) {
            artFailed = true;
            showCard("三局挑战", "擂台素材载入失败", "请保留完整的游戏文件夹", "重试");
        }
    }
    updateWallet(); updateSound(); loadArt();
})();
