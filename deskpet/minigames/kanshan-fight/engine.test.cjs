const test = require("node:test");
const assert = require("node:assert/strict");
const { Game, WIDTH, EDGE, STEP, REACH, STANDING_HEIGHT, CROUCH_HEIGHT, HIGH_LANE, STAGGER_TIME } = require("./engine.js");

function seededRandom(seed) {
    return () => {
        seed = (Math.imul(seed, 1664525) + 1013904223) >>> 0;
        return seed / 4294967296;
    };
}

test("jump clearance follows the same low silhouette for a guard and a crouching attack", () => {
    for (const guarding of [true, false]) {
        for (const direction of [-1, 1]) {
            const game = training();
            Object.assign(game.cpu, { x: WIDTH / 2, crouching: true, guarding });
            game.player.x = game.cpu.x - direction * 12;
            game.player.y = CROUCH_HEIGHT;
            game.separate(direction);
            assert.equal(game.player.x, game.cpu.x - direction * 12);
            game.player.y = CROUCH_HEIGHT - 1;
            game.separate(direction);
            assert.ok((game.cpu.x - game.player.x) * direction > 12);
        }
    }
});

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
    game.waves = [];
    game.brain.nextThink = Infinity;
    game.cpuInput = () => ({});
    for (const [index, target] of [game.cpu, game.player].entries()) {
        if ((index === 0 && outcome === "loss") || (index === 1 && outcome === "win")) continue;
        target.hp = 1;
        target.y = target.vy = 0;
        target.attack = null;
        game.waves.push(shot(800 + index, index ? "cpu" : "player", "high", target.x, index ? -1 : 1));
    }
    const events = game.step(STEP);
    delete game.cpuInput;
    return events.filter(event => event.type === "roundEnd");
}

test("all 27 three-round outcome paths advance strength and award 50 only after a win", () => {
    const options = ["win", "loss", "draw"];
    const paths = options.flatMap(first => options.flatMap(second => options.map(third => [first, second, third])));
    const settings = [];
    for (const outcomes of paths) {
        const game = new Game();
        let level = 1;
        assert.equal(game.phase, "ready");
        for (const [index, outcome] of outcomes.entries()) {
            assert.equal(game.nextDifficulty, level);
            assert.equal(game.startRound(), true);
            assert.equal(game.startRound(), false);
            assert.equal(game.round, index + 1);
            assert.equal(game.difficulty, level);
            if (!settings[level]) settings[level] = game.opponent;
            assert.equal(game.opponent, settings[level]);
            assert.deepEqual([game.player.hp, game.cpu.hp, game.player.ammo, game.cpu.ammo], [10, 10, 6, 6]);
            for (const fighter of [game.player, game.cpu]) {
                assert.deepEqual([fighter.guarding, fighter.guardHits, fighter.stagger], [false, 0, 0]);
            }
            assert.deepEqual(game.waves, []);
            const expected = { round: index + 1, difficulty: level, outcome, reward: outcome === "win" ? 50 : 0 };
            assert.deepEqual(roundFixture(game, outcome), [{type: "roundEnd", ...expected}]);
            assert.equal(game.phase, index === 2 ? "finished" : "between");
            assert.deepEqual(game.step(2, { wave: true }), []);
            assert.deepEqual(game.results[index], expected);
            assert.equal(game.difficulty, level);
            if (outcome === "win") level = Math.min(3, level + 1);
        }
        assert.equal(game.startRound(), false);
        assert.equal(game.results.length, 3);
    }
    assert.ok(settings[1].think > settings[2].think && settings[2].think > settings[3].think);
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

test("static guard blocks upper punches and waves; jumps avoid low attacks, and late jumps take an upper hit", () => {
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
                const events = game.step(.30, postureInput);
                const evaded = (posture === "jump" && lane === "low") || (posture === "crouch" && lane === "high");
                assert.equal(game.player.hp, evaded ? 10 : 9, [kind, lane, posture].join("/"));
                const blocks = events.filter(event => event.type === "block");
                assert.equal(blocks.length, Number(posture === "crouch" && lane === "high"));
                if (blocks.length) assert.deepEqual([blocks[0].target, blocks[0].kind, blocks[0].count], ["player", kind, 1]);
            }
        }
    }
});

test("one high punch followed by one wave breaks a held guard on both sides, without either contact dealing damage", () => {
    assert.equal(HIGH_LANE, 113);
    for (const id of ["player", "cpu"]) {
        const game = training();
        const defender = game[id], attacker = id === "player" ? game.cpu : game.player;
        game.cpu.x = game.player.x + 95;
        const guard = {crouch: true};
        let cpuInput = id === "cpu" ? guard : {punch: true};
        game.cpuInput = () => cpuInput;
        game.step(STEP, id === "cpu" ? {punch: true} : guard);
        cpuInput = id === "cpu" ? guard : {};
        const first = game.step(1, id === "player" ? guard : {});
        assert.deepEqual(first.filter(e => e.type === "block").map(e => [e.kind, e.count]), [["punch", 1]]);
        assert.deepEqual([defender.hp, defender.guardHits, defender.pose], [10, 1, "guard"]);
        game.waves.push(shot(500, attacker.id, "high", defender.x, attacker.facing));
        const second = game.step(STEP, id === "player" ? guard : {});
        assert.deepEqual(second.map(e => e.type), ["block", "stagger"]);
        assert.deepEqual([second[0].count, second[1].duration], [2, 1.5]);
        assert.ok(second.every(e => e.target === id && e.owner === attacker.id && e.lane === "high"));
        assert.deepEqual([defender.hp, defender.guarding, defender.guardHits, defender.stagger, defender.pose],
            [10, false, 0, STAGGER_TIME, "stagger"]);
        assert.equal(game.waves.length, 0, "a blocked wave is consumed");
        assert.deepEqual(game.step(STEP, id === "player" ? guard : {}), []);
    }
});

test("low punch and low wave expose the whole startup, active and recovery window to either lane", () => {
    for (const kind of ["punch", "wave"]) for (const lane of ["high", "low"]) {
        for (const phase of ["startup", "active", "recovery"]) {
            const game = training(), defender = game.player;
            const guard = {crouch: true};
            game.waves.push(shot(501, "cpu", "high", defender.x, -1));
            game.step(STEP, guard);
            assert.equal(defender.guardHits, 1);
            game.step(STEP, {...guard, [kind]: true});
            const action = defender.attack;
            assert.equal(action.lane, "low");
            assert.deepEqual([defender.guarding, defender.guardHits, defender.crouching], [false, 0, true]);
            if (phase === "active") while (!action.fired) game.step(STEP, guard);
            if (phase === "recovery") game.step(action.duration - 3 * STEP, guard);
            assert.ok(defender.attack && (phase === "startup" || action.fired));
            game.waves.push(shot(502, "cpu", lane, defender.x, -1));
            const hit = game.step(STEP, guard).filter(e => e.type === "hit");
            assert.deepEqual(hit.map(e => e.lane), [lane], [kind, lane, phase].join("/"));
            assert.deepEqual([defender.hp, defender.guardHits, defender.stagger], [9, 0, 0]);
            game.step(1, guard);
            assert.ok(defender.guarding, "a held guard resumes only once the move and hit recovery end");
        }
    }
});

test("consecutive block count resets on release, jump, high or low attack, incoming damage and starting the next round", () => {
    for (const interruption of ["release", "jump", "highAttack", "lowAttack", "lowHit", "nextRound"]) {
        const game = training(), guard = {crouch: true};
        game.waves.push(shot(701, "cpu", "high", game.player.x, -1));
        game.step(STEP, guard);
        assert.equal(game.player.guardHits, 1);
        if (interruption === "lowHit") {
            game.waves.push(shot(702, "cpu", "low", game.player.x, -1));
            game.step(STEP, guard);
            assert.equal(game.player.hp, 9);
        } else if (interruption === "nextRound") {
            roundFixture(game, "win");
            game.startRound();
            game.brain.nextThink = Infinity;
        } else {
            game.step(STEP, {jump: interruption === "jump", crouch: interruption === "lowAttack",
                punch: interruption === "lowAttack" || interruption === "highAttack"});
        }
        assert.equal(game.player.guardHits, 0, interruption);
        game.step(1.1, guard);
        game.waves.push(shot(703, "cpu", "high", game.player.x, -1));
        assert.equal(game.step(STEP, guard).find(e => e.type === "block").count, 1);
        assert.equal(game.player.stagger, 0);
    }
});

test("guard taps are sampled on combat steps; one full released step clears the chain", () => {
    for (const releaseTime of [STEP / 2, STEP]) {
        const game = training(), guard = {crouch: true};
        game.waves.push(shot(801, "cpu", "high", game.player.x, -1));
        game.step(STEP, guard);
        game.step(releaseTime, {});
        game.waves.push(shot(802, "cpu", "high", game.player.x, -1));
        const block = game.step(STEP, guard).find(e => e.type === "block");
        assert.equal(block.count, releaseTime < STEP ? 2 : 1);
    }
});

test("stagger locks all commands for 1.5 fight seconds, including across high and low hits and paused clock", () => {
    const game = training(), who = game.player, guard = {crouch: true};
    for (let i = 0; i < 2; i++) game.waves.push(shot(800 + i, "cpu", "high", who.x, -1));
    assert.deepEqual(game.step(STEP, guard).map(e => e.type), ["block", "block", "stagger"]);
    const x = who.x;
    const spam = {move: 1, crouch: true, jump: true, punch: true, wave: true};
    game.step(0, spam);
    assert.equal(who.stagger, 1.5);
    assert.deepEqual(game.step(.5, spam), []);
    assert.deepEqual([who.x, who.y, who.pose, who.guarding, who.ammo, who.attack], [x, 0, "stagger", false, 6, null]);
    for (const [i, lane] of ["high", "low"].entries()) {
        game.waves.push(shot(900 + i, "cpu", lane, who.x, -1));
        const hits = game.step(STEP, spam);
        assert.equal(hits.length, 1);
        assert.equal(hits[0].type, "hit");
        assert.equal(who.hp, 9 - i);
        assert.ok(Math.abs(who.stagger - (1 - (i + 1) * STEP)) < 1e-8);
        assert.equal(who.pose, "stagger");
    }
    game.step(1 - 3 * STEP, spam);
    assert.ok(Math.abs(who.stagger - STEP) < 1e-8 && who.attack === null && who.y === 0);
    game.step(STEP, guard);
    assert.deepEqual([who.stagger, who.pose, who.guarding, who.guardHits], [0, "guard", true, 0]);
});

test("a high swing and a high wave both pass beneath feet at a jump's apex", () => {
    const punch = training();
    punch.cpu.x = punch.player.x + 94;
    punch.cpuInput = () => ({punch: true});
    const swings = [...punch.step(STEP, {jump: true}), ...punch.step(.65)];
    assert.ok(swings.some(event => event.type === "swing"));
    assert.equal(punch.player.hp, 10);
    const wave = training();
    wave.step(STEP, {jump: true});
    wave.step(.38);
    assert.ok(wave.player.y > 158);
    wave.waves.push(shot(803, "cpu", "high", wave.player.x, -1));
    wave.step(.12);
    assert.equal(wave.player.hp, 10);
    assert.ok(wave.waves[0].x < wave.player.x - 27);
});

test("only a grounded crouch starts a low attack, including quick combinations on high-refresh displays", () => {
    for (const kind of ["punch", "wave"]) {
        const game = training();
        game.step(STEP / 2, { jump: true, crouch: true, [kind]: true });
        game.step(STEP / 2);
        assert.ok(game.player.y > 0);
        assert.equal(game.player.crouching, false);
        assert.equal(game.player.attack.lane, "high");
        game.step(1.05, { crouch: true });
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

test("a brief input survives fractional frames and the clock is fixed-step", () => {
    const game = training();
    game.step(STEP / 2, { jump: true });
    game.step(STEP / 2);
    assert.ok(game.player.y > 0);
    const regular = training(), irregular = training();
    regular.step(1, {move: -1, wave: true});
    for (let tick = 0; tick < 144; tick++) irregular.step(1 / 144, {move: -1, wave: true});
    assert.deepEqual(regular.player, irregular.player);
    assert.deepEqual(regular.waves, irregular.waves);
});

test("the widened arena starts centered at the original distance and supports distant pursuit in both directions", () => {
    assert.equal(WIDTH, 1632);
    const tour = new Game({random: seededRandom(27)});
    for (let level = 1; level <= 3; level++) {
        tour.startRound();
        assert.equal(tour.player.x + tour.cpu.x, WIDTH);
        assert.equal(tour.cpu.x - tour.player.x, 428);
        const side = level % 2 === 0 ? -1 : 1;
        tour.player.x = side > 0 ? EDGE : WIDTH - EDGE;
        tour.cpu.x = WIDTH - tour.player.x;
        const start = tour.cpu.x;
        tour.step(2);
        assert.ok((start - tour.cpu.x) * side > 200);
        for (let frame = 0; frame < 30 * 60 && tour.player.hp === 10; frame++) tour.step(1 / 60);
        assert.ok(tour.player.hp < 10, "CPU should reach and hit a distant opponent");
        assert.equal(roundFixture(tour, "win")[0].outcome, "win");
    }
    const edges = training();
    edges.step(6, {move: -1});
    const left = edges.player.x;
    edges.cpu.x = left;
    edges.player.x = WIDTH / 2;
    edges.step(6, {move: 1});
    assert.equal(left, 58 * 1.7);
    assert.ok(Math.abs((edges.player.x - left) - 1.7 * (960 - 2 * 58)) < 1e-9);
    assert.equal(edges.player.x + left, WIDTH);
});

test("holding forward keeps the new side through landing while both fighters run", () => {
    for (const direction of [-1, 1]) {
        for (const approach of [{ cpuMove: -direction, gap: 205 }, { cpuMove: direction, gap: 101 }]) {
            const game = training();
            game.cpu.x = WIDTH / 2;
            game.player.x = game.cpu.x - direction * approach.gap;
            game.cpuInput = () => ({move: approach.cpuMove});
            let crossed = false;
            let lastX = game.player.x;
            for (let tick = 0; tick < 145; tick++) {
                game.step(STEP, {move: direction, jump: tick === 0});
                const gap = (game.player.x - game.cpu.x) * direction;
                if (gap > 0 && !crossed) {
                    assert.ok(game.player.y > STANDING_HEIGHT, "cross only above the head");
                    crossed = true;
                }
                if (crossed) assert.ok(gap > 0, "no snap back when descending or landing");
                assert.ok((game.player.x - lastX) * direction >= -1e-8, "forward motion is continuous");
                lastX = game.player.x;
            }
            assert.ok(crossed);
            assert.ok((game.cpu.x - WIDTH / 2) * approach.cpuMove > 180);
            assert.equal(game.player.y, 0);
            assert.equal(game.player.facing, -direction);
            assert.equal(game.cpu.facing, direction);
        }
    }
});

test("forward jumps clear a standing opponent's whole head and land behind on either side", () => {
    for (const direction of [-1, 1]) {
        for (const approach of [155, 200, 230]) {
            const game = training();
            game.cpu.x = WIDTH / 2;
            game.player.x = game.cpu.x - direction * approach;
            const standingX = game.cpu.x;
            let peak = 0, atCross = 0, frames = 0;
            while (frames < 140 && (!frames || game.player.y > 0)) {
                const before = (game.player.x - game.cpu.x) * direction;
                game.step(STEP, { move: direction, jump: !frames });
                const gap = (game.player.x - game.cpu.x) * direction;
                if (before < 0 && gap >= 0) atCross = game.player.y;
                peak = Math.max(peak, game.player.y);
                frames++;
            }
            assert.ok(atCross > STANDING_HEIGHT + 12 && peak > 210);
            assert.equal(game.cpu.x, standingX, "the jump should not push the grounded fighter aside");
            assert.ok((game.player.x - game.cpu.x) * direction >= 64);
            assert.equal(game.player.y, 0);
            assert.equal(game.player.facing, -direction);
            assert.equal(game.cpu.facing, direction);
            // Close to striking distance from this new side. The next blow must
            // face the previous defender, not keep the original launch heading.
            while (Math.abs(game.player.x - game.cpu.x) > REACH - 4) game.step(STEP, {move: -direction});
            const hits = game.step(.4, {punch: true}).filter(event => event.type === "hit");
            assert.equal(hits.length, 1);
            assert.equal(hits[0].facing, -direction);
        }
    }
});

function playAtStrength(seed, level, policy) {
    const game = new Game({ random: seededRandom(seed) });
    // Win the qualifiers via normal KO handling so each policy actually meets
    // every strength, including a policy that would lose its second round.
    for (let qualify = 1; qualify < level; qualify++) {
        game.startRound();
        roundFixture(game, "win");
    }
    game.startRound();
    assert.equal(game.difficulty, level);
    let nextInput = 0, input = {};
    while (game.phase === "fighting" && game.clock < 100) {
        if (game.clock >= nextInput) {
            nextInput = game.clock + .19;
            input = policy(game);
        }
        game.step(1 / 60, input);
    }
    assert.notEqual(game.phase, "fighting", "A CPU match must make progress");
    return game.player.hp - game.cpu.hp;
}

test("each unlocked CPU strength is progressively harder for an advancing button-masher", () => {
    const margins = [0, 0, 0], wins = [0, 0, 0];
    const basic = game => ({
        move: game.player.facing, punch: Math.abs(game.player.x - game.cpu.x) < REACH - 4, wave: true
    });
    for (let seed = 1; seed <= 40; seed++) {
        for (let level = 1; level <= 3; level++) {
            const margin = playAtStrength(seed, level, basic);
            margins[level - 1] += margin;
            if (margin > 0) wins[level - 1]++;
        }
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
        const guardHigh = !!threat && threat.lane === "high";
        return { move: game.player.facing, punch: !guardHigh && distance < REACH - 4,
            wave: !guardHigh, crouch: guardHigh || (!threat && game.cpu.guarding), jump: !!threat && threat.lane === "low" };
    }
    function camping(game) {
        return { crouch: true, wave: true, punch: Math.abs(game.player.x - game.cpu.x) < REACH - 4 };
    }
    let readWins = 0, campWins = 0;
    for (let seed = 1; seed <= 24; seed++) {
        if (playAtStrength(seed, 3, reading) > 0) readWins++;
        if (playAtStrength(seed, 3, camping) > 0) campWins++;
    }
    assert.ok(readWins >= 16 && campWins <= 8, [readWins, campWins].join("/"));
});
