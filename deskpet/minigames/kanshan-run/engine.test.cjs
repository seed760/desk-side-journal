const test = require("node:test");
const assert = require("node:assert/strict");
const { Game, GROUND } = require("./engine.js");
const START_SPEED = 324.8;
const SPEED_AT_900M = 670;
const TOP_SPEED = 854;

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

function approachBird(topSpeed, leadTime) {
    const game = encounterAt("bird", topSpeed ? TOP_SPEED : START_SPEED, 680);
    const bird = game.obstacles[0];
    while (bird.x + bird.w / 2 - game.player.x > game.speed * leadTime) game.tick(1 / 120);
    return { game, bird };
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

test("weather changes on the distance markers, freezes on pause and resets to a clear morning", () => {
    const rolls = [0, .5, .99, .5];
    let draws = 0;
    const game = new Game(seededRandom(3), () => rolls[draws++]);
    const clearDay = { night: false, snow: false }, clearNight = { night: true, snow: false };
    const snowyDay = { night: false, snow: true }, snowyNight = { night: true, snow: true };
    assert.deepEqual(game.environment, clearDay);
    game.start();
    game.obstacles = [];
    game.nextObstacleAt = Infinity;
    for (const [metres, expected] of [
        [1500, clearNight], [2500, snowyNight], [4000, snowyDay],
        [5500, clearDay], [7000, snowyNight], [8500, clearNight]
    ]) {
        const previous = game.environment;
        game.travel = (metres - 1) * 16 - game.speed / 120;
        game.tick(1 / 120);
        assert.equal(game.distance, metres - 1);
        assert.equal(game.environment, previous);
        game.pause();
        game.tick(.2);
        assert.equal(game.distance, metres - 1);
        assert.equal(game.environment, previous);
        game.resume();
        game.travel = metres * 16 - game.speed / 120;
        game.tick(1 / 120);
        assert.equal(game.distance, metres);
        assert.deepEqual(game.environment, expected);
        assert.notDeepEqual(game.environment, previous);
    }
    assert.equal(draws, 4);
    game.start();
    assert.deepEqual(game.environment, clearDay);
    assert.equal(game.nextEnvironmentAt, 1500);
});

test("weather rolls are reproducible and independent of obstacles and tokens", () => {
    function sample(weatherSeed) {
        const game = new Game(seededRandom(8), seededRandom(weatherSeed));
        game.start();
        game.player.x = -10000; // Let the normal course and weather generators run without collisions.
        const course = [], weather = [];
        let previous = game.environment, last = null;
        while (game.distance < 16000) {
            game.tick(.2);
            if (game.environment !== previous) {
                weather.push(game.environment);
                previous = game.environment;
            }
            const upcoming = game.obstacles.at(-1);
            if (upcoming && upcoming !== last) {
                course.push([game.travel + upcoming.x, upcoming.kind, upcoming.variant, game.tokens.at(-1)?.x]);
                last = upcoming;
            }
        }
        return { course, weather };
    }
    const first = sample(7), alternative = sample(521);
    assert.deepEqual(sample(7).weather, first.weather);
    assert.notDeepEqual(first.weather, alternative.weather);
    assert.deepEqual(first.course, alternative.course);
});

test("speed reaches its milestones, stays capped after 8000 m and resets on restart", () => {
    const game = new Game();
    game.start();
    assert.equal(game.speed, START_SPEED);
    game.obstacles = [];
    game.nextObstacleAt = Infinity;
    // Sample the speed at these exact distances after a real physics step.
    for (const [metres, expected] of [
        [450, (START_SPEED + SPEED_AT_900M) / 2], [900, SPEED_AT_900M],
        [4450, (SPEED_AT_900M + TOP_SPEED) / 2], [8000, TOP_SPEED], [12000, TOP_SPEED]
    ]) {
        game.travel = metres * 16 - game.speed / 120;
        game.tick(1 / 120);
        assert.ok(Math.abs(game.speed - expected) < 1e-8, `${metres} m: ${game.speed} vs ${expected}`);
    }
    game.start();
    assert.equal(game.speed, START_SPEED);
});

function emptyCourseAt(metres, roll) {
    const game = new Game(() => roll);
    game.start();
    game.nextObstacleAt = Infinity;
    game.obstacles = [];
    game.tokens = [];
    game.travel = metres * 16;
    game.tick(1 / 120);
    return game;
}

function latePairAt(metres, roll, lead) {
    const game = emptyCourseAt(metres, roll);
    game.placeDropPair(game.player.x + game.speed * lead, game.speed);
    return game;
}

test("both rocks in a late pair have the regular large rock profile and leave room for two jumps", () => {
    for (const metres of [3500, 5750, 8000]) {
        for (const roll of [0, .5, .999999]) {
            const game = latePairAt(metres, roll, .4);
            const [first, second] = game.obstacles;
            game.placeObstacle("large", first.x, game.speed);
            const ordinary = game.obstacles[2];
            assert.deepEqual(first, ordinary);
            assert.deepEqual(second, { ...ordinary, x: second.x });
            const secondsBetweenRocks = (second.x - first.x) / game.speed;
            assert.ok(secondsBetweenRocks >= .77 - 1e-9 && secondsBetweenRocks <= .80 + 1e-9);
        }
    }
});

// Drive the same controls as a player, using only the visible shapes and blue coins.
function followCourse(game, jumpLead = .4, dropLead = 17) {
    const { player, speed } = game;
    const upcoming = game.obstacles.filter(o => o.x + o.w >= player.x - 23);
    const next = upcoming[0];
    const cue = game.tokens.find(t => t.y === GROUND - 21 && Math.abs(t.x - player.x) <= dropLead);
    const crouch = next && next.kind !== "rock" && next.x - player.x < speed * .48;
    if (cue && !player.grounded && !game.duckHeld) {
        game.setDuck(true);
        return "drop";
    }
    game.setDuck(!!crouch);
    if (crouch) return "duck";
    if (!player.grounded || next?.kind !== "rock") return;

    // For a close row of pebbles, aim the apex at the middle of the row.
    let last = next;
    for (const rock of upcoming.slice(1)) {
        if (last.variant !== "small" || rock.variant !== "small" || rock.x - last.x > speed * .32) break;
        last = rock;
    }
    const middle = (next.x + last.x + last.w) / 2;
    const lead = (middle - player.x) / speed;
    if (lead > 0 && lead <= jumpLead) {
        game.jump();
        return "jump";
    }
}

const combos = [
    { name: "pebbleSteps", metres: 800, shapes: ["small", "small", "small"], jumps: 3 },
    { name: "birdTrail", metres: 1500, shapes: ["small", "bird", "wide"], jumps: 2 },
    { name: "needleSteps", metres: 2300, shapes: ["tall", "tall", "tall"], jumps: 3 },
    { name: "skippingStones", metres: 4000, shapes: ["small", "small", "small", "small", "small"], jumps: 2 },
    { name: "flyover", metres: 5500, shapes: ["bird", "wide", "bird"], jumps: 1 }
];

test("rock runs and mixed bird trails accept distinct jump timings, with all five close pebbles cleared in two jumps", () => {
    for (const { name, metres, shapes, jumps } of combos) {
        for (const distance of [metres, 8000]) {
            for (const rate of [30, 60, 120]) {
                for (const lead of [.37, .44]) {
                    const game = emptyCourseAt(distance, .5);
                    const left = game.player.x + game.speed * .8;
                    const width = game.placePattern(name, left, game.speed);
                    const last = game.obstacles.at(-1);
                    const coinCount = game.tokens.length;
                    const sample = `${name}, ${distance} m, ${rate} Hz, jump ${lead}s ahead`;
                    assert.deepEqual(game.obstacles.map(o => o.variant || o.kind), shapes, sample);
                    assert.ok(Math.abs(last.x + last.w - left - width) < 1e-6, sample);

                    let tookOff = 0, drops = 0;
                    const birdsPassedLow = new Set();
                    while (game.phase === "running" && last.x + last.w >= game.player.x - 23) {
                        const input = followCourse(game, lead);
                        if (input === "jump") tookOff++;
                        if (input === "drop") drops++;
                        game.tick(1 / rate);
                        for (const o of game.obstacles) {
                            if (o.kind === "bird" && game.player.ducking &&
                                o.x <= game.player.x && o.x + o.w >= game.player.x) birdsPassedLow.add(o);
                        }
                    }
                    assert.equal(game.phase, "running", sample);
                    assert.equal(tookOff, jumps, sample);
                    assert.equal(birdsPassedLow.size, shapes.filter(s => s === "bird").length, sample);
                    if (name === "needleSteps" || name === "pebbleSteps") assert.equal(drops, 2, sample);
                    assert.equal(game.coins, coinCount, sample);
                }
            }
        }
    }
});

test("courses mix short clusters and breathing space and reach 8000 m in three minutes at 30, 60 and 120 Hz", () => {
    // With these seeds v0.4.3 placed 454 obstacles in the first 8000 m combined.
    let totalObstacles = 0;
    for (const [seed, rate] of [[1, 30], [27, 60], [103, 120]]) {
        const game = new Game(seededRandom(seed));
        const encountered = new Set();
        let previousPattern;
        const placePattern = game.placePattern.bind(game);
        game.placePattern = (name, x, speed) => {
            const metres = (game.travel + x - game.player.x) / 16;
            const unlocked = combos.filter(combo => combo.metres <= metres);
            assert.ok(unlocked.some(combo => combo.name === name), `${name} appeared early at ${metres} m`);
            if (unlocked.length > 1) assert.notEqual(name, previousPattern);
            encountered.add(name);
            previousPattern = name;
            return placePattern(name, x, speed);
        };
        game.start();
        const seen = new Set(), missedTokens = new Set();
        let pairCount = 0, last = null, pairEnd = null;
        let previousRight = null, shortStreak = 0, clusters = 0, longBreaks = 0;
        let frames = 0, framesTo8000 = 0;
        while (game.distance < 8200) {
            const [next, after] = game.obstacles.filter(o => o.x + o.w >= game.player.x - 23);
            if (next !== last && next) {
                const left = game.travel + next.x;
                if (left - game.player.x <= 8000 * 16) totalObstacles++;
                if (previousRight !== null && next !== pairEnd && game.distance >= 500 && game.distance < 8000) {
                    const gap = (left - previousRight) / game.speed;
                    if (gap < 1) shortStreak++;
                    else {
                        if (shortStreak >= 2 && gap >= 1.38) clusters++;
                        if (gap >= 1.8) longBreaks++;
                        shortStreak = 0;
                    }
                }
                previousRight = left + next.w;
                seen.add(next.variant || next.kind);
                if (next.variant === "large" && after?.variant === "large") {
                    const cue = game.tokens.find(t => t.y === GROUND - 21 && t.x > next.x && t.x < after.x);
                    if (cue) {
                        assert.ok(game.distance > 3400);
                        pairEnd = after;
                        pairCount++;
                    }
                }
                last = next;
            }
            followCourse(game);
            const previousSpeed = game.speed;
            game.tick(1 / rate);
            // Count uncollected tokens only after they pass the runner.
            for (const token of game.tokens) {
                if (token.x + token.r < game.player.x - 22) missedTokens.add(token);
            }
            frames++;
            assert.equal(game.phase, "running", `seed ${seed}, ${game.distance}m, ${next?.kind}/${next?.variant}`);
            if (game.distance < 8000) assert.ok(game.speed > previousSpeed);
            else {
                if (!framesTo8000) framesTo8000 = frames;
                assert.equal(game.speed, TOP_SPEED);
            }
        }
        const seconds = framesTo8000 / rate;
        assert.ok(Math.abs(seconds - 180) <= 1, `${seed} reached 8000 m in ${seconds}s at ${rate} Hz`);
        assert.deepEqual([...seen].sort(), ["bird", "flock", "large", "small", "tall", "wide"]);
        assert.deepEqual(encountered, new Set(combos.map(combo => combo.name)));
        assert.ok(pairCount >= 5);
        assert.ok(clusters >= 20 && longBreaks >= 4, `expected recurring clusters and breaks, got ${clusters} and ${longBreaks}`);
        assert.ok(game.coins >= 400 && missedTokens.size <= 2, `picked up ${game.coins}, missed ${missedTokens.size}`);
        assert.ok(game.obstacles.length < 7 && game.tokens.length < 20);
    }
    assert.ok(totalObstacles > 454, `expected a denser course, found ${totalObstacles} obstacles`);
});

test("a runner can land naturally between the late rocks or drop for the low token", () => {
    for (const metres of [3500, 5750, 8000]) {
        for (const roll of [0, .999999]) {
            for (const rate of [30, 60, 120]) {
                for (const drop of [false, true]) {
                    const game = latePairAt(metres, roll, .36);
                    const second = game.obstacles[1];
                    const cue = game.tokens.find(token => token.y === GROUND - 21);
                    assert.ok(cue);
                    game.jump();
                    if (drop) {
                        while (game.phase === "running" && cue.x - game.player.x > 17) game.tick(1 / rate);
                        game.setDuck(true);
                        const events = game.tick(1 / rate);
                        assert.ok(events.some(event => event.y === cue.y), "picked up the low token on the drop");
                        game.setDuck(false);
                    } else {
                        while (game.phase === "running" && !game.player.grounded) game.tick(1 / rate);
                    }
                    const sample = `${metres} m, roll ${roll}, ${rate} Hz, drop=${drop}`;
                    assert.equal(game.player.grounded, true, sample);
                    // Rest for 100 ms after a full jump, or 250 ms from pressing drop.
                    const waitFrames = drop ? Math.ceil(rate / 4) - 1 : rate / 10;
                    runFrames(game, waitFrames, 1 / rate);
                    game.jump();
                    runFrames(game, rate, 1 / rate);
                    assert.equal(game.phase, "running", sample);
                    assert.ok(second.x + second.w < game.player.x, sample);
                }
            }
        }
    }
});

// Exercise each real course shape in isolation at an exact speed. The
// generator introduces all six shapes before it begins choosing randomly.
function encounterAt(type, speed, left) {
    const game = new Game(seededRandom(20));
    game.start();
    const order = ["small", "tall", "bird", "wide", "flock", "large"];
    const metres = speed <= SPEED_AT_900M ? 900 * (speed - START_SPEED) / (SPEED_AT_900M - START_SPEED) :
        900 + 7100 * (speed - SPEED_AT_900M) / (TOP_SPEED - SPEED_AT_900M);
    game.travel = 16 * metres;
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
    for (const speed of [START_SPEED, SPEED_AT_900M, TOP_SPEED]) {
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
    for (const speed of [START_SPEED, SPEED_AT_900M, TOP_SPEED]) {
        const game = encounterAt("flock", speed, 280);
        const flock = game.obstacles[0];
        assert.equal(flock.kind, "flock");
        const parts = [flock.birds[0], flock.banner, flock.birds[1]];
        const clearance = Math.min(...parts.map(p => GROUND - (flock.y + p.y + p.h)));
        assert.equal(clearance, 55);
        for (let i = 1; i < parts.length; i++) {
            assert.ok(parts[i-1].x + parts[i-1].w - 5 >= parts[i].x + 5, "no gap between actual colliders");
        }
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
    for (const speed of [START_SPEED, SPEED_AT_900M, TOP_SPEED]) {
        for (let offset = 0; offset <= 104; offset++) {
            // Beyond 20 physics steps, releasing the key cannot shorten this arc.
            for (let release = 0; release <= 20; release++) {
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

test("a jump pressed after an airborne drop within the same step preserves press and release order", () => {
    for (const mode of ["hold", "tap", "pause", "crash"]) {
        const game = encounterAt("large", TOP_SPEED, 900);
        game.jump();
        runFrames(game, 24);
        game.setDuck(true);
        game.jump();
        if (mode === "tap") game.releaseJump();
        if (mode === "pause") {
            game.pause();
            game.setDuck(false);
            game.resume();
        }
        if (mode === "crash") game.obstacles[0].x = game.player.x - 40;
        game.tick(1 / 120);
        assert.equal(game.jumpAfterDrop, 0);
        if (mode === "crash") assert.equal(game.phase, "over");
        else if (mode === "pause") assert.ok(game.player.y < GROUND - 120);
        else {
            assert.equal(game.phase, "running");
            assert.equal(game.player.grounded, false);
            assert.ok(game.player.y > GROUND - 7);
            assert.equal(game.velocityY, -(mode === "hold" ? 635 : 412) + 1480 / 120);
        }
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
