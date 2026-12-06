(function () {
    "use strict";
    const $ = id => document.getElementById(id);
    const rounds = ["第一局", "第二局", "第三局"];
    const outcomes = { win: "胜", loss: "负", draw: "平" };
    const storage = (() => { try { return window.localStorage; } catch (_) { return null; } })();
    const host = window.chrome && window.chrome.webview;
    let game = new KanshanFight.Game();
    let settlement = "";
    const arena = new FightArena($("world"));
    let ready = false, artFailed = false, paused = false;
    let previousFrame = 0;
    const audio = new FightAudio(storage);
    const volumeDialog = $("volume-dialog");
    const volumeNames = { swing: "出拳", hit: "受击", block: "格挡", break: "失衡", wave: "发波" };
    let resumeAfterVolume = false;
    function dialogOpen() { return $("guide").open || volumeDialog.open; }
    try { audio.setEnabled(storage.getItem("kanshan-fight.sound") !== "off"); } catch (_) { }
    const controls = bindFightControls($("world"), document.querySelectorAll("[data-key]"),
        () => game.phase === "fighting" && !paused && !dialogOpen(),
        () => $("arena").focus({ preventScroll: true }));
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
            guardWarning: root.querySelector(".guard-warning"),
            hearts: segments(life, 10), slots: segments(charges, 6)
        };
    }

    function settleRound(result) {
        if (!host) return;
        settlement = "waiting";
        const master = result.round === 3 && game.results.length === 3 &&
            game.results.every(bout => bout.outcome === "win") && game.player.hp >= 5;
        host.postMessage("finish:" + result.reward + (master ? ":kungfu" : ""));
    }
    if (host) host.addEventListener("message", event => {
        if (settlement !== "waiting") return;
        const result = game.results[game.results.length - 1];
        if (event.data === "payment-pending") settlement = "retry";
        else if (event.data === "paid:" + result.reward) settlement = "paid";
        else return;
        syncPanel();
    });

    function updateSound() {
        const label = audio.enabled ? "关闭音效" : "开启音效";
        $("sound").setAttribute("aria-pressed", String(audio.enabled));
        $("sound").setAttribute("aria-label", label);
        $("sound").title = label;
        $("sound").querySelector("use").setAttribute("href", audio.enabled ? "#audio" : "#silent");
        $("volume-muted").hidden = audio.enabled;
        for (const button of volumeDialog.querySelectorAll("[data-preview]")) button.disabled = !audio.enabled;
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
            parts.guardWarning.hidden = game.phase !== "fighting" || !fighter.guarding || fighter.guardHits !== 1;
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
            const terms = host ? "每胜一局 +" + KanshanFight.ROUND_REWARD + " Token 币，自动存入商店" : "独立试玩 · 在桌宠内打开可赚 Token 币";
            showCard("三局挑战", rounds[0], terms, ready ? "上擂台" : "准备中", true);
        } else if (game.phase === "fighting" && !paused) {
            $("overlay").hidden = true;
        } else if (paused) {
            showCard("暂停", rounds[current - 1], "按 P 或点击继续", "继续对战");
        } else {
            const last = game.results[game.results.length - 1];
            const title = { win: "得胜", loss: "惜败", draw: "平手" }[last.outcome];
            if (settlement === "waiting" || settlement === "retry") {
                const waiting = settlement === "waiting";
                showCard(title, rounds[current - 1] + "结束", waiting ? "正在结算本局奖励…" : "商店暂时未能保存本局奖励。", waiting ? "结算中" : "重试结算");
                $("action").disabled = waiting;
            } else if (game.phase === "finished") {
                const wins = game.results.filter(r => r.outcome === "win").length;
                const total = game.results.reduce((sum, r) => sum + r.reward, 0);
                const detail = "本场 " + wins + " 胜" + (host ? " · 共获 " + total + " Token 币" : " · 独立试玩");
                showCard("三局收官", "第三局 · " + title, detail, "再战三局", !!host);
            } else {
                const detail = !host ? "独立试玩" : last.reward ? "+" + last.reward + " Token 币已存入商店" : "本局获得 0 Token 币";
                showCard(title, rounds[current - 1] + "结束", detail, "进入" + rounds[next - 1], !!host && last.reward > 0);
            }
        }
    }

    function setPause(value) {
        if (value) audio.stop();
        if (game.phase !== "fighting" || paused === value) return;
        paused = value; controls.clear(); previousFrame = 0;
        syncPanel();
        if (!paused) {
            audio.unlock();
            $("arena").focus({ preventScroll: true });
        }
    }
    function advance() {
        if (artFailed) { loadArt(); return; }
        if (!ready || dialogOpen()) return;
        controls.clear();
        if (paused) { setPause(false); return; }
        if (settlement === "waiting") return;
        if (settlement === "retry") { settleRound(game.results[game.results.length - 1]); syncPanel(); return; }
        if (game.phase === "finished") game = new KanshanFight.Game();
        if (!game.startRound()) return;
        settlement = "";
        if (host) host.postMessage("start");
        audio.stop();
        audio.unlock();
        audio.tone(380, 620, .13, "triangle");
        $("announce").textContent = rounds[game.round - 1] + "，开打";
        syncPanel(); previousFrame = 0;
        $("arena").focus({ preventScroll: true });
    }

    function onEvents(events) {
        audio.playEvents(events);
        for (const e of events) {
            if (e.type === "stagger") {
                $("announce").textContent = (e.target === "player" ? "刘看山" : "赤衣师兄") + "失衡 1.5 秒";
            }
            if (e.type === "roundEnd") {
                settleRound(e);
                const win = e.outcome === "win";
                audio.tone(win ? 410 : 290, win ? 500 : 220, .15, "triangle");
                audio.tone(win ? 630 : 200, win ? 780 : 130, .23, "triangle", .15);
                controls.clear(); syncPanel();
            }
        }
    }

    function frame(now) {
        const dt = previousFrame ? Math.min(.06, (now - previousFrame) / 1000) : 0;
        previousFrame = now;
        let events = [];
        if (game.phase === "fighting" && !paused && dt > 0) {
            events = game.step(dt, controls.read());
            onEvents(events);
            syncHud();
        }
        arena.draw(game, paused || document.hidden ? 0 : dt, events);
        requestAnimationFrame(frame);
    }

    $("action").addEventListener("click", advance);
    $("pause").addEventListener("click", () => setPause(true));
    function setSound(enabled) {
        audio.setEnabled(enabled);
        try { storage.setItem("kanshan-fight.sound", audio.enabled ? "on" : "off"); } catch (_) { }
        updateSound(); audio.unlock(); audio.tone(460, 600, .13);
    }
    $("sound").addEventListener("click", () => setSound(!audio.enabled));
    $("volume-unmute").addEventListener("click", () => {
        setSound(true);
        volumeDialog.querySelector("[data-preview]").focus();
    });

    for (const [name, labelText] of Object.entries(volumeNames)) {
        const row = $("volume-row").content.cloneNode(true);
        const label = row.querySelector("label"), input = row.querySelector("input");
        const output = row.querySelector("output"), preview = row.querySelector("button");
        input.id = "volume-" + name;
        input.dataset.volume = name;
        input.value = audio.volumePercent(name);
        label.htmlFor = input.id;
        label.textContent = labelText;
        output.setAttribute("for", input.id);
        output.value = input.value + "%";
        preview.dataset.preview = name;
        preview.setAttribute("aria-label", "试听" + labelText);
        preview.addEventListener("click", () => audio.preview(name));
        input.addEventListener("input", () => {
            audio.setVolumePercent(name, input.valueAsNumber);
            output.value = input.value + "%";
            $("volume-status").textContent = "";
            $("volume-values").hidden = true;
        });
        $("volume-list").append(row);
    }
    $("volume-open").addEventListener("click", () => {
        resumeAfterVolume = game.phase === "fighting" && !paused;
        setPause(true);
        $("volume-status").textContent = "";
        $("volume-values").hidden = true;
        volumeDialog.showModal();
        volumeDialog.querySelector("input[type=range]").focus();
    });
    $("volume-save").addEventListener("click", () => {
        $("volume-status").textContent = audio.saveVolumes()
            ? "已设为默认，下次打开游戏会沿用。" : "本机存储不可用，这组音量本次仍然有效。";
    });
    $("volume-copy").addEventListener("click", async () => {
        const values = Object.entries(volumeNames).map(([name, label]) => label + " " + audio.levelPercent(name) + "%").join("，");
        try {
            await navigator.clipboard.writeText(values);
            $("volume-status").textContent = "已复制这组音量。";
        } catch (_) {
            const field = $("volume-values");
            field.value = values;
            field.hidden = false;
            field.focus(); field.select();
            $("volume-status").textContent = "已选中数值，按 Ctrl+C 复制。";
        }
    });
    $("volume-close").addEventListener("click", () => volumeDialog.close());
    volumeDialog.addEventListener("close", () => {
        audio.stop();
        if (resumeAfterVolume && !document.hidden) setPause(false);
        resumeAfterVolume = false;
    });
    $("help").addEventListener("click", () => {
        setPause(true);
        $("guide").showModal();
    });
    const pauseOnLeave = () => { resumeAfterVolume = false; controls.clear(); setPause(true); };
    window.addEventListener("blur", pauseOnLeave);
    document.addEventListener("visibilitychange", () => { if (document.hidden) pauseOnLeave(); });

    window.addEventListener("keydown", event => {
        if (event.ctrlKey || event.metaKey || event.altKey || dialogOpen()) return;
        if (["KeyP", "Escape"].includes(event.code) && game.phase === "fighting") {
            event.preventDefault();
            if (!event.repeat) setPause(!paused);
        } else if (event.code === "Enter" && !$("overlay").hidden && !(event.target instanceof HTMLButtonElement)) {
            event.preventDefault();
            if (!event.repeat) advance();
        }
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
    updateSound(); loadArt();
})();
