const test = require("node:test");
const assert = require("node:assert/strict");
const { Game, STEP, REACH } = require("./engine.js");

function seededRandom(seed) {
    return () => {
        seed = (Math.imul(seed, 1664525) + 1013904223) >>> 0;
        return seed / 4294967296;
    };
}

function training() {
    const game = new Game({ random: seededRandom(1) });
    game.startRound();
    // Preserve the normal combat loop while supplying a stationary sparring partner.
    game.brain.nextThink = Infinity;
    return game;
}

function shot(id, owner, lane, x, facing) {
    return { id, owner, kind: "wave", lane, x, facing, speed: 400 };
}

function roundFixture(game, outcome) {
    game.brain.nextThink = Infinity;
    if (outcome !== "loss") {
        game.cpu.hp = 1;
        game.waves.push(shot(800, "player", "high", game.cpu.x, 1));
    }
    if (outcome !== "win") {
        game.player.hp = 1;
        game.waves.push(shot(801, "cpu", "high", game.player.x, -1));
    }
    return game.step(STEP).filter(event => event.type === "roundEnd");
}

test("three rounds play through wins, simultaneous knockouts and defeats; only wins award 50 once", () => {
    for (const outcomes of [["win", "win", "win"], ["loss", "draw", "win"], ["draw", "loss", "loss"]]) {
        const game = new Game();
        assert.equal(game.phase, "ready");
        for (const [index, outcome] of outcomes.entries()) {
            assert.equal(game.startRound(), true);
            assert.equal(game.startRound(), false);
            assert.equal(game.round, index + 1);
            assert.deepEqual([game.player.hp, game.cpu.hp, game.player.ammo, game.cpu.ammo], [10, 10, 6, 6]);
            assert.deepEqual(game.waves, []);
            const expected = { round: index + 1, outcome, reward: outcome === "win" ? 50 : 0 };
            assert.deepEqual(roundFixture(game, outcome), [{type: "roundEnd", ...expected}]);
            assert.equal(game.phase, index === 2 ? "finished" : "between");
            assert.deepEqual(game.step(2, { wave: true }), []);
            assert.deepEqual(game.results[index], expected);
        }
        assert.equal(game.startRound(), false);
        assert.equal(game.results.length, 3);
    }
});

test("normal attacks hit within reach once and release a visible cue before impact", () => {
    for (const kind of ["punch", "wave"]) {
        for (const low of [false, true]) {
            const game = training();
            game.cpu.x = game.player.x + REACH - 15;
            game.step(STEP, { [kind]: true, crouch: low });
            assert.equal(game.player.pose, "windup");
            assert.equal(game.cpu.hp, 10);
            assert.equal(game.player.attack.lane, low ? "low" : "high");
            const events = game.step(1);
            assert.equal(events.filter(event => event.type === (kind === "punch" ? "swing" : "wave")).length, 1);
            const hits = events.filter(event => event.type === "hit");
            assert.deepEqual(hits.map(hit => [hit.kind, hit.target, hit.lane]), [[kind, "cpu", low ? "low" : "high"]]);
            assert.equal(game.cpu.hp, 9);
        }
    }
    const game = training();
    game.step(STEP, {punch: true});
    game.step(1);
    assert.equal(game.cpu.hp, 10);
});

test("both punches and waves obey high/crouch and low/jump; incorrect defenses cost one life", () => {
    for (const kind of ["punch", "wave"]) {
        for (const lane of ["low", "high"]) {
            for (const posture of ["stand", "crouch", "jump"]) {
                const game = training();
                game.cpu.x = game.player.x + 94;
                const attack = { [kind]: true, crouch: lane === "low" };
                game.cpuInput = () => attack;
                const postureInput = { jump: posture === "jump", crouch: posture === "crouch" };
                // Trigger defense just before the CPU's visible windup ends.
                game.step(game.opponent[kind] - .05);
                game.step(.30, postureInput);
                const evaded = (posture === "jump" && lane === "low") || (posture === "crouch" && lane === "high");
                assert.equal(game.player.hp, evaded ? 10 : 9, [kind, lane, posture].join("/"));
            }
        }
    }
});

test("only a grounded crouch starts a low attack, including quick combinations on high-refresh displays", () => {
    for (const kind of ["punch", "wave"]) {
        const game = training();
        game.step(STEP / 2, { jump: true, crouch: true, [kind]: true });
        game.step(STEP / 2);
        assert.ok(game.player.y > 0);
        assert.equal(game.player.crouching, false);
        assert.equal(game.player.attack.lane, "high");
        game.step(.8, { crouch: true });
        assert.ok(game.player.crouching && game.player.y === 0);
        game.step(STEP / 2, { crouch: true, [kind]: true });
        game.step(STEP / 2);
        assert.equal(game.player.attack.lane, "low");
        assert.ok(game.player.crouching);
    }
});

test("each fighter spends six emitted waves and must wait six combat seconds before the seventh", () => {
    for (const owner of ["player", "cpu"]) {
        const game = training();
        const who = game[owner];
        const wavePress = { wave: true };
        let launchCount = 0;
        if (owner === "cpu") game.cpuInput = () => wavePress;
        for (let n = 0; n < 1200 && launchCount < 6; n++) {
            const input = owner === "player" ? wavePress : { crouch: true };
            launchCount += game.step(STEP, input).filter(event => event.type === "wave").length;
        }
        assert.equal(launchCount, 6);
        assert.equal(who.ammo, 0);
        assert.equal(who.recharge, 6);
        assert.equal(game[owner === "cpu" ? "player" : "cpu"].ammo, 6);
        game.cpuInput = () => ({});
        const pending = game.step(6 - STEP, owner === "player" ? wavePress : {});
        assert.equal(pending.filter(event => event.type === "wave").length, 0);
        assert.equal(who.ammo, 0);
        game.step(STEP);
        assert.deepEqual([who.recharge, who.ammo], [0, 6]);
        if (owner === "cpu") game.cpuInput = () => wavePress;
        const next = game.step(.65, owner === "player" ? wavePress : {}).filter(event => event.type === "wave");
        assert.equal(next.length, 1);
        assert.equal(who.ammo, 5);
    }
});

test("throwing a punch remains available on an empty magazine", () => {
    const game = training();
    game.player.ammo = 0;
    game.player.recharge = 3;
    game.cpu.x = game.player.x + 100;
    game.step(.5, { punch: true, crouch: true });
    assert.equal(game.cpu.hp, 9);
    assert.equal(game.player.ammo, 0);
    assert.ok(game.player.recharge > 2.4);
});

test("a hit interrupts a wave startup without spending its last charge", () => {
    const game = training();
    game.player.ammo = 1;
    game.waves.push(shot(801, "cpu", "low", game.player.x, -1));
    const events = game.step(STEP, { wave: true, crouch: true });
    assert.equal(events.filter(e => e.type === "wave").length, 0);
    assert.equal(game.player.pose, "hurt");
    assert.equal(game.player.attack, null);
    assert.deepEqual([game.player.ammo, game.player.recharge], [1, 0]);
    assert.equal(game.step(1).length, 0);
});

test("a brief input survives fractional frames, the clock is fixed-step and jumps can cross sides", () => {
    const game = training();
    game.step(STEP / 2, { jump: true });
    game.step(STEP / 2);
    assert.ok(game.player.y > 0);
    game.cpu.x = game.player.x + 78;
    game.step(.65, {move: 1});
    assert.ok(game.player.x > game.cpu.x);
    assert.equal(game.player.facing, -1);
    game.step(.4);
    assert.equal(game.player.y, 0);
    const regular = training(), irregular = training();
    regular.step(1, {move: -1, wave: true});
    for (let tick = 0; tick < 144; tick++) irregular.step(1 / 144, {move: -1, wave: true});
    assert.deepEqual(regular.player, irregular.player);
    assert.deepEqual(regular.waves, irregular.waves);
});

function tournament(seed, policy) {
    const game = new Game({ random: seededRandom(seed) });
    const margins = [];
    for (let round = 0; round < 3; round++) {
        game.startRound();
        let nextInput = 0, input = {};
        while (game.phase === "fighting" && game.clock < 100) {
            if (game.clock >= nextInput) {
                nextInput = game.clock + .19;
                input = policy(game);
            }
            game.step(1 / 60, input);
        }
        assert.notEqual(game.phase, "fighting", "A CPU match must make progress");
        margins.push(game.player.hp - game.cpu.hp);
    }
    return margins;
}

test("an advancing button-masher faces progressively tougher opponents over seeded full tournaments", () => {
    const margins = [0, 0, 0], wins = [0, 0, 0];
    const basic = game => ({
        move: game.player.facing, punch: Math.abs(game.player.x - game.cpu.x) < REACH - 4, wave: true
    });
    for (let seed = 1; seed <= 40; seed++) {
        const result = tournament(seed, basic);
        result.forEach((margin, round) => {
            margins[round] += margin;
            if (margin > 0) wins[round]++;
        });
    }
    assert.ok(wins[0] >= 35, String(wins));
    assert.ok(margins[0] - margins[1] > 80, String(margins));
    assert.ok(margins[1] - margins[2] > 80, String(margins));
    assert.ok(wins[2] < 20, String(wins));
});

test("the final opponent can counter crouch spam but can be beaten by reading attacks", () => {
    function reading(game) {
        const distance = Math.abs(game.player.x - game.cpu.x);
        const wave = game.waves.find(wave => wave.owner === "cpu" &&
            (game.player.x - wave.x) * wave.facing > 0 && Math.abs(game.player.x - wave.x) < 160);
        const punch = distance < REACH + 4 && game.cpu.attack && !game.cpu.attack.fired && game.cpu.attack;
        const threat = wave || punch;
        return {
            move: game.player.facing, punch: distance < REACH - 4, wave: true,
            crouch: threat ? threat.lane === "high" : game.cpu.crouching, jump: !!threat && threat.lane === "low"
        };
    }
    function camping(game) {
        return { crouch: true, wave: true, punch: Math.abs(game.player.x - game.cpu.x) < REACH - 4 };
    }
    let readWins = 0, campWins = 0;
    for (let seed = 1; seed <= 24; seed++) {
        if (tournament(seed, reading)[2] > 0) readWins++;
        if (tournament(seed, camping)[2] > 0) campWins++;
    }
    assert.ok(readWins >= 16 && campWins <= 8, [readWins, campWins].join("/"));
});
