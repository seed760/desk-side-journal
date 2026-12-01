const test = require("node:test");
const assert = require("node:assert/strict");
const { Game, GROUND } = require("./engine.js");

function seededRandom(seed) {
    return () => {
        seed = (Math.imul(seed, 1664525) + 1013904223) >>> 0;
        return seed / 4294967296;
    };
}

function runFrames(game, frames, dt = 1 / 60) {
    const events = [];
    for (let i = 0; i < frames; i++) events.push(...game.tick(dt));
    return events;
}

test("a fresh run counts distance and awards each ground token once", () => {
    const game = new Game();
    assert.equal(game.phase, "ready");
    runFrames(game, 60);
    assert.equal(game.travel, 0);
    game.start();
    assert.equal(game.speed, 252 + 350 * 16 * 0.013);
    const pickups = runFrames(game, 95);
    assert.equal(game.phase, "running");
    assert.equal(game.coins, 3);
    assert.equal(pickups.length, 3);
    assert.ok(pickups.every(event => event.type === "coin" && event.y < GROUND));
    assert.ok(game.distance > game.coins);
    assert.equal(game.tokens.filter(token => token.y === GROUND - 33).length, 0);
});

test("a tap keeps its short arc, a held jump reaches the higher apex, and neither can double jump", () => {
    function measureJump(tap, pressAgain) {
        const game = new Game();
        game.start();
        game.jump();
        if (tap) game.releaseJump();
        let peak = 0, frames = 0;
        while (!game.player.grounded && frames < 120) {
            if (pressAgain && frames === 24) game.jump();
            game.tick(1 / 120);
            peak = Math.max(peak, GROUND - game.player.y);
            frames++;
        }
        assert.equal(game.player.grounded, true);
        assert.equal(game.player.y, GROUND);
        return { peak, duration: frames / 120 };
    }
    const low = measureJump(true, false);
    const high = measureJump(false, false);
    assert.ok(low.peak >= 55 && low.peak <= 56);
    assert.ok(low.duration >= 0.54 && low.duration <= 0.56);
    assert.ok(high.peak >= 131 && high.peak <= 135);
    assert.ok(high.duration >= 0.83 && high.duration <= 0.86);
    assert.deepEqual(measureJump(true, true), low);
    assert.deepEqual(measureJump(false, true), high);
});

test("a short tap still clears the first rock", () => {
    const game = new Game();
    game.start();
    const first = game.obstacles[0];
    while (first.x + first.w / 2 - game.player.x > game.speed * 0.27) game.tick(1 / 120);
    game.jump();
    game.releaseJump();
    runFrames(game, 42);
    assert.equal(game.phase, "running");
    assert.equal(game.player.grounded, true);
    assert.ok(first.x + first.w < game.player.x);
});

test("a crash freezes the game and restart resets the player, distance and purse", () => {
    const game = new Game();
    game.start();
    runFrames(game, 220);
    assert.equal(game.phase, "over");
    const snapshot = [game.travel, game.player.y, game.obstacles[0].x, game.coins];
    game.jump();
    game.resume();
    runFrames(game, 30);
    assert.deepEqual([game.travel, game.player.y, game.obstacles[0].x, game.coins], snapshot);
    game.start();
    assert.equal(game.phase, "running");
    assert.equal(game.distance, 0);
    assert.equal(game.coins, 0);
    assert.equal(game.obstacles[0].x, 790);
    assert.equal(game.player.y, GROUND);
});

test("pause holds an airborne pose and pending movement, resume continues the jump", () => {
    const game = new Game();
    game.start();
    game.jump();
    runFrames(game, 10);
    game.pause();
    const position = game.player.y;
    const travel = game.travel;
    game.releaseJump();
    game.setDuck(false);
    runFrames(game, 600);
    assert.equal(game.travel, travel);
    assert.equal(game.player.y, position);
    assert.equal(game.phase, "paused");
    game.resume();
    game.tick(1 / 30);
    assert.ok(game.player.y < position);
    assert.ok(game.travel > travel);
});

// Play into an actual generated encounter so the flight altitude, collider
// and coins used here are exactly the ones a player sees.
function approachBird(topSpeed, leadTime) {
    const game = new Game(seededRandom(12));
    game.start();
    for (let frame = 0; frame < 120 * 100; frame++) {
        const next = game.obstacles.find(o => o.x + o.w >= game.player.x - 23);
        if (next) {
            const ahead = next.x + next.w / 2 - game.player.x;
            if (next.kind === "bird" && ahead > 0 && ahead <= game.speed * leadTime &&
                (!topSpeed || game.speed === 510)) return { game, bird: next };
            game.setDuck(next.kind !== "rock" && next.x - game.player.x < game.speed * 0.48);
            if (next.kind === "rock" && ahead >= 0 && ahead <= game.speed * 0.39) game.jump();
        } else {
            game.setDuck(false);
        }
        game.tick(1 / 120);
        assert.equal(game.phase, "running");
    }
    assert.fail("expected to approach a bird before the timeout");
}

test("a raised bird allows a crouched runner to collect all three low tokens and hits a standing runner", () => {
    for (const topSpeed of [false, true]) {
        const { game, bird } = approachBird(topSpeed, 0.59);
        const clearance = GROUND - (bird.y + bird.h);
        assert.ok(clearance >= 54 && clearance <= 56);
        game.setDuck(true);
        const pickups = runFrames(game, 60);
        assert.equal(game.phase, "running");
        assert.ok(bird.x + bird.w < game.player.x);
        assert.deepEqual(pickups.map(event => GROUND - event.y), [19, 19, 19]);
        game.setDuck(false);
        assert.equal(game.player.ducking, false);

        const standing = approachBird(topSpeed, 0.59).game;
        runFrames(standing, 60);
        assert.equal(standing.phase, "over");
    }
});

test("a held jump can clear a raised bird early in a run and at top speed", () => {
    for (const topSpeed of [false, true]) {
        for (const leadTime of [0.36, 0.43, 0.50]) {
            const { game, bird } = approachBird(topSpeed, leadTime);
            game.setDuck(false);
            game.jump();
            runFrames(game, 58);
            assert.equal(game.phase, "running", `topSpeed=${topSpeed}, leadTime=${leadTime}`);
            assert.ok(bird.x + bird.w < game.player.x);
            assert.equal(game.player.grounded, true);
        }
    }
});

test("a run plays the same across render rates", () => {
    function sample(rate) {
        const game = new Game(seededRandom(7));
        game.start();
        runFrames(game, rate * 2, 1 / rate);
        return [game.distance, game.coins, game.travel, game.obstacles[0].x];
    }
    assert.deepEqual(sample(30), sample(120));
    assert.deepEqual(sample(60), sample(120));
});

test("random courses can be cleared and their token trails collected from start to top speed", () => {
    for (const seed of [1, 27, 103]) {
        const game = new Game(seededRandom(seed));
        game.start();
        let rocks = 0;
        let birds = 0;
        const encountered = new Set();
        let previous = null;
        for (let frame = 0; frame < 60 * 80; frame++) {
            const next = game.obstacles.find(obstacle => obstacle.x + obstacle.w >= game.player.x - 23);
            if (!next) {
                game.setDuck(false);
                game.tick(1 / 60);
                continue;
            }
            const ahead = next.x + next.w / 2 - game.player.x;
            if (next !== previous) {
                encountered.add(next.variant || next.kind);
                if (next.kind !== "rock") birds++;
                else rocks++;
                previous = next;
            }
            game.setDuck(next.kind !== "rock" && next.x - game.player.x < game.speed * 0.48);
            if (next.kind === "rock" && ahead >= 0 && ahead <= game.speed * 0.39) game.jump();
            game.tick(1 / 60);
            assert.equal(game.phase, "running", `seed ${seed}, frame ${frame}, obstacle ${next.kind}`);
        }
        assert.ok(rocks >= 5 && birds >= 3);
        assert.deepEqual([...encountered].sort(), ["bird", "flock", "large", "small", "tall", "wide"]);
        assert.equal(game.speed, 510);
        // Only the final, approaching hazard may still have tokens ahead of us.
        assert.ok(game.coins >= 3 + (rocks + birds - 1) * 3);
        assert.ok(game.obstacles.length < 6 && game.tokens.length < 18);
    }
});

// Exercise each real course shape in isolation at an exact speed. The
// generator introduces all six shapes before it begins choosing randomly.
function encounterAt(type, speed, left) {
    const game = new Game(seededRandom(20));
    game.start();
    const order = ["small", "tall", "bird", "wide", "flock", "large"];
    game.travel = (speed - 324.8) / 0.013;
    game.speed = speed;
    game.nextObstacleAt = game.travel + left;
    game.obstacleCount = order.indexOf(type);
    game.obstacles = [];
    game.tokens = [];
    game.extendCourse();
    game.obstacles.length = 1;
    game.tokens.length = 3;
    game.nextObstacleAt = Infinity;
    return game;
}

test("all rock profiles can be cleared with a normal jump started either side of the ideal apex", () => {
    for (const speed of [324.8, 410, 510]) {
        for (const type of ["small", "wide", "tall", "large"]) {
            for (const lead of [0.36, 0.43, 0.5]) {
                const game = encounterAt(type, speed, 600);
                const rock = game.obstacles[0];
                assert.equal(rock.variant, type);
                assert.equal(rock.w >= 80, ["wide", "large"].includes(type));
                assert.equal(rock.h >= 70, ["tall", "large"].includes(type));
                while (rock.x + rock.w / 2 - game.player.x > game.speed * lead) game.tick(1 / 120);
                game.jump();
                runFrames(game, 60);
                assert.equal(game.phase, "running", `${type}: ${speed}px/s, ${lead}s`);
                assert.equal(game.player.grounded, true);
                assert.ok(rock.x + rock.w < game.player.x);
            }
        }
    }
});

test("both birds and the intervening banner stay solid above a continuous crouching lane", () => {
    const flock = encounterAt("flock", 324.8, 320).obstacles[0];
    const parts = [flock.birds[0], flock.banner, flock.birds[1]];
    const clearance = Math.min(...parts.map(p => GROUND - (flock.y + p.y + p.h)));
    assert.equal(clearance, 55);
    for (let i = 1; i < parts.length; i++) {
        assert.ok(parts[i-1].x + parts[i-1].w - 5 >= parts[i].x + 5, "no gap between actual colliders");
    }
    for (const speed of [324.8, 510]) {
        const game = encounterAt("flock", speed, 280);
        game.setDuck(true);
        runFrames(game, 110);
        assert.equal(game.phase, "running");
        assert.equal(game.coins, 3);
        for (let x = 7; x < flock.w - 6; x += 4) {
            const standing = encounterAt("flock", speed, game.player.x - x);
            standing.tick(1 / 120);
            assert.equal(standing.phase, "over", `standing at x=${x}, speed=${speed}`);
        }
    }
});

test("no take-off phase or shortened jump crosses the two-bird flight at any sampled speed", () => {
    for (const speed of [324.8, 410, 510]) {
        for (let offset = 0; offset <= 104; offset++) {
            for (const release of [0, 17, Infinity]) {
                const game = encounterAt("flock", speed, 164 + speed * offset / 120);
                game.jump();
                for (let frame = 0; frame < 360 && game.phase === "running"; frame++) {
                    if (frame === release) game.releaseJump();
                    game.tick(1 / 120);
                }
                assert.equal(game.phase, "over", `${speed}px/s, take-off ${offset}, release ${release}`);
            }
        }
    }
});

test("a fresh airborne crouch lands on the next step and collects each crossed coin once", () => {
    const game = encounterAt("wide", 410, 800);
    game.jump();
    runFrames(game, 25);
    assert.ok(game.player.y < GROUND - 120);
    game.tokens = [120, 70, 18].map(h => ({ x: game.player.x, y: GROUND - h, r: 5 }));
    game.setDuck(true);
    game.jump();
    assert.equal(game.player.grounded, false);
    const events = game.tick(1 / 120);
    assert.equal(game.player.y, GROUND);
    assert.equal(game.player.grounded, true);
    assert.equal(game.player.ducking, true);
    assert.equal(events.length, 3);
    assert.equal(game.coins, 3);
    game.jump(); // A held crouch cannot trigger another drop without a new press.
    game.setDuck(true);
    game.tick(1 / 120);
    assert.equal(game.player.grounded, false);
    assert.equal(game.coins, 3);
    game.setDuck(false);
    game.setDuck(true);
    game.setDuck(false); // Do not lose a tap that arrived between ticks.
    game.tick(1 / 120);
    assert.equal(game.player.grounded, true);
    assert.equal(game.player.ducking, false);
});

test("an airborne drop hits the first bird, banner or rock and cannot collect coins below that solid", () => {
    for (const [type, offset] of [["bird", 22], ["flock", 28], ["flock", 162], ["flock", 300], ["large", 47]]) {
        const game = encounterAt(type, 510, 900);
        game.jump();
        runFrames(game, 24);
        assert.ok(game.player.y < GROUND - 130);
        const o = game.obstacles[0];
        o.x = game.player.x - offset;
        game.tokens = [128, 19].map(h => ({ x: game.player.x, y: GROUND - h, r: 4 }));
        game.setDuck(true);
        const events = game.tick(1 / 120);
        assert.equal(game.phase, "over");
        assert.ok(game.player.y < GROUND - 55);
        assert.equal(game.player.grounded, false);
        assert.equal(events.length, 1);
        assert.equal(game.tokens.length, 1);
        assert.equal(game.tokens[0].y, GROUND - 19);
        game.jump();
        assert.equal(game.phase, "over");
    }
});

test("dropping just outside an obstacle edge lands safely; dropping at the edge makes contact", () => {
    for (const direction of ["front", "back"]) {
        for (const overlap of [-1, 1]) {
            const game = encounterAt("flock", 510, 900);
            game.jump();
            runFrames(game, 24);
            const flock = game.obstacles[0];
            flock.x = direction === "front" ? game.player.x + 17 - 5 - overlap :
                game.player.x - 17 + 5 + overlap - flock.w;
            game.setDuck(true);
            game.tick(1 / 120);
            assert.equal(game.phase, overlap === 1 ? "over" : "running");
            assert.equal(game.player.grounded, overlap === -1);
        }
    }
});

test("dropping onto the visible slope of a rock stops lower than dropping on its summit", () => {
    function impact(type, atEdge) {
        const game = encounterAt(type, 410, 800);
        game.jump();
        runFrames(game, 24);
        const rock = game.obstacles[0];
        rock.x = atEdge ? game.player.x + 17 - 9 : game.player.x - rock.w / 2;
        game.setDuck(true);
        game.tick(1 / 120);
        assert.equal(game.phase, "over");
        return game.player.y;
    }
    for (const type of ["tall", "wide", "large"]) {
        assert.ok(impact(type, true) > impact(type, false) + 20, type);
    }
});

test("releasing inputs or losing focus during a jump cannot arm a drop on resume", () => {
    const game = encounterAt("wide", 410, 800);
    game.jump();
    runFrames(game, 12);
    game.setDuck(true);
    game.pause();
    game.setDuck(false);
    game.setDuck(true); // No drop from a control pressed while paused.
    game.setDuck(false);
    game.resume();
    game.tick(1 / 120);
    assert.equal(game.player.grounded, false);
    assert.equal(game.phase, "running");
});

test("the offline page identifies the game version, desktop base and development branch", () => {
    const fs = require("node:fs");
    const path = require("node:path");
    const page = fs.readFileSync(path.join(__dirname, "index.html"), "utf8");
    const title = page.match(/<title>看山快跑 (v\d+\.\d+\.\d+)<\/title>/);
    assert.ok(title, "show the game version in the browser tab");
    const footer = page.match(/<footer\b[^>]*>([\s\S]*?)<\/footer>/);
    assert.ok(footer, "render the provenance without requiring a running game or script");
    const visible = footer[1].replace(/<[^>]*>/g, "");
    assert.ok(visible.includes("看山快跑 " + title[1]));
    assert.ok(visible.includes("基于桌宠 v0.19.0（be2a54d）"));
    assert.ok(visible.includes("开发分支 codex/kanshan-run"));
});
