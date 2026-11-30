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

test("holding jumps higher, tapping still clears a small rock, and jumping midair is ignored", () => {
    function jumpHeight(tap, pressAgain) {
        const game = new Game();
        game.start();
        game.jump();
        if (tap) game.releaseJump();
        let peak = 0;
        for (let i = 0; i < 60; i++) {
            if (pressAgain && i === 12) game.jump();
            game.tick(1 / 60);
            peak = Math.max(peak, GROUND - game.player.y);
        }
        assert.equal(game.player.grounded, true);
        assert.equal(game.player.y, GROUND);
        return peak;
    }
    const low = jumpHeight(true, false);
    const high = jumpHeight(false, false);
    assert.ok(low > 40 && high > low + 40);
    assert.equal(jumpHeight(true, true), low);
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

test("ducking clears a bird at token height, while standing causes a collision", () => {
    function flyPast(ducking) {
        const game = new Game();
        game.start();
        game.obstacles = [{ kind: "bird", x: 265, y: GROUND - 64, w: 59, h: 27 }];
        game.tokens = [{ x: 295, y: GROUND - 19, r: 13 }];
        game.setDuck(ducking);
        runFrames(game, 60);
        return game;
    }
    const low = flyPast(true);
    assert.equal(low.phase, "running");
    assert.equal(low.coins, 1);
    low.setDuck(false);
    assert.equal(low.player.ducking, false);
    assert.equal(flyPast(false).phase, "over");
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
