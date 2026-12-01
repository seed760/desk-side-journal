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
    const pickups = runFrames(game, 110);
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
            game.setDuck(next.kind === "bird" && ahead < game.speed * 0.48);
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
                if (next.kind === "bird") birds++;
                else rocks++;
                previous = next;
            }
            game.setDuck(next.kind === "bird" && ahead < game.speed * 0.48);
            if (next.kind === "rock" && ahead >= 0 && ahead <= game.speed * 0.39) game.jump();
            game.tick(1 / 60);
            assert.equal(game.phase, "running", `seed ${seed}, frame ${frame}, obstacle ${next.kind}`);
        }
        assert.ok(rocks >= 5 && birds >= 3);
        assert.equal(game.speed, 510);
        // Only the final, approaching hazard may still have tokens ahead of us.
        assert.ok(game.coins >= 3 + (rocks + birds - 1) * 3);
        assert.ok(game.obstacles.length < 6 && game.tokens.length < 18);
    }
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
