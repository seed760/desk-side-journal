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

// Record the real fixed-step jump arcs and the actual rock collisions at every
// height/time on this pair. At each reachable ground step, allow another
// jump with ANY release timing (or simply running for a step). This also
// catches a single long jump over both rocks as the course speed increases.
function jumpArcs() {
    const arcs = new Map();
    for (let release = 0; release <= 24; release++) {
        const game = new Game();
        game.start();
        game.jump();
        const heights = [];
        do {
            if (heights.length === release) game.releaseJump();
            game.tick(1 / 120);
            heights.push(game.player.y);
        } while (!game.player.grounded);
        arcs.set(heights.join(","), heights);
    }
    return [...arcs.values()];
}

function canClearPairWithoutDrop(metres, random, arcs, arrivalPhase) {
    const game = new Game(() => random);
    game.start();
    game.travel = metres * 16;
    game.nextObstacleAt = Infinity;
    game.tick(1 / 120);
    const initialTravel = game.travel, initialSpeed = game.speed;
    game.obstacles = [];
    game.tokens = [];
    game.nextObstacleAt = initialTravel + game.player.x + initialSpeed * (1.05 + arrivalPhase / 120);
    game.obstacleCount = 10;
    game.extendCourse();
    const rocks = game.obstacles.slice(0, 2);
    assert.ok(rocks.length === 2 && rocks.every(o => o.variant === "large"));
    const positions = rocks.map(o => o.x);
    game.obstacles = rocks;
    game.nextObstacleAt = Infinity;

    const heights = [...new Set([GROUND, ...arcs.flat()])].sort((a, b) => a - b);
    const allowed = [];
    let travel = initialTravel, speed = initialSpeed;
    while (positions[1] + rocks[1].w - (travel - initialTravel) > game.player.x - 23) {
        // Colliding with a solid rock is monotonic in the position of the
        // feet, so binary search gives every safe height for this time step.
        let first = 0, end = heights.length;
        while (first < end) {
            const mid = (first + end) >> 1;
            game.travel = travel;
            game.speed = speed;
            rocks.forEach((rock, i) => { rock.x = positions[i] - (travel - initialTravel); });
            game.player.y = heights[mid];
            game.player.grounded = heights[mid] === GROUND;
            game.velocityY = -1480 / 120; // Cancel gravity for one collision sample.
            game.phase = "running";
            game.tick(1 / 120);
            if (game.phase === "running") first = mid + 1;
            else end = mid;
        }
        allowed.push(heights[first - 1] ?? -Infinity);
        travel = game.travel;
        speed = game.speed;
    }
    const reachable = new Set([0]);
    for (let t = 0; t < allowed.length; t++) {
        if (!reachable.has(t)) continue;
        if (GROUND <= allowed[t]) reachable.add(t + 1);
        for (const arc of arcs) {
            const steps = Math.min(arc.length, allowed.length - t);
            let i = 0;
            while (i < steps && arc[i] <= allowed[t + i]) i++;
            if (i === steps) reachable.add(t + i);
        }
    }
    return reachable.has(allowed.length);
}

test("neither one jump nor two naturally landing jumps can clear the late rock pair", () => {
    const arcs = jumpArcs();
    for (const metres of [3500, 5750, 8000]) {
        for (const random of [0, .5, .999999]) {
            for (const phase of [0, .25, .5, .75]) {
                assert.equal(canClearPairWithoutDrop(metres, random, arcs, phase), false,
                    `${metres} m, roll ${random}, arrival phase ${phase}`);
            }
        }
    }
});

test("denser random courses reach 8000 m in three minutes at 30, 60 and 120 Hz", () => {
    // For these seeds, v0.3.1 placed 371 obstacles in the first 8000 m combined.
    let totalObstacles = 0;
    for (const [seed, rate] of [[1, 30], [27, 60], [103, 120]]) {
        const game = new Game(seededRandom(seed));
        game.start();
        const seen = new Set();
        let pairCount = 0, tokenCount = 3, last = null, dropAt = null;
        let minGap = Infinity, maxGap = 0;
        let frames = 0, framesTo8000 = 0;
        while (game.distance < 8200) {
            const [next, after] = game.obstacles.filter(o => o.x + o.w >= game.player.x - 23);
            if (next !== last && next) {
                if (game.travel + next.x - game.player.x <= 8000 * 16) totalObstacles++;
                const gap = last ? (next.x - last.x - last.w) / game.speed : Infinity;
                if (last && gap > .60) {
                    minGap = Math.min(minGap, gap);
                    maxGap = Math.max(maxGap, gap);
                }
                seen.add(next.variant || next.kind);
                tokenCount += 3;
                if (next.variant === "large" && after?.variant === "large" &&
                    after.x - next.x < game.speed * .7) {
                    assert.ok(game.distance > 3400);
                    dropAt = next;
                    pairCount++;
                    tokenCount--; // Each pair offers five tokens.
                }
                last = next;
            }
            if (dropAt && game.player.x - (dropAt.x + dropAt.w / 2) >= game.speed * .14) {
                game.setDuck(true);
                dropAt = null;
            } else {
                game.setDuck(!!next && next.kind !== "rock" && next.x - game.player.x < game.speed * .48);
            }
            if (next && next.kind === "rock") {
                const ahead = (next.x + next.w / 2 - game.player.x) / game.speed;
                if (ahead > 0 && ahead <= .4) game.jump();
            }
            const previousSpeed = game.speed;
            game.tick(1 / rate);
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
        assert.ok(pairCount >= 5);
        assert.ok(minGap < .90 && maxGap > 1.55, `expected both tight and open gaps, got ${minGap}s to ${maxGap}s`);
        assert.ok(game.coins >= tokenCount - 3, `picked up ${game.coins} of ${tokenCount}`);
        assert.ok(game.obstacles.length < 7 && game.tokens.length < 20);
    }
    assert.ok(totalObstacles >= 390, `expected a denser course, found ${totalObstacles} obstacles`);
});

test("the late rock pair leaves time to land by the low token and make a separate second jump", () => {
    for (const metres of [3500, 5750, 8000]) {
        for (const roll of [0, .999999]) {
            for (const pauseFrames of [6, 7, 8, 9]) {
                const game = new Game(() => roll);
                game.start();
                game.obstacles = [];
                game.tokens = [];
                game.nextObstacleAt = Infinity;
                game.travel = metres * 16;
                game.tick(1 / 120);
                // The first summit arrives about 0.4 seconds into a held jump.
                game.placeDropPair(game.player.x + game.speed * .34, game.speed);
                const second = game.obstacles[1];
                const cue = game.tokens.find(token => token.y >= GROUND - 40);
                assert.ok(cue);
                game.jump();
                while (game.phase === "running" && cue.x - game.player.x > game.speed * .05) {
                    game.tick(1 / 120);
                }
                game.releaseJump();
                game.setDuck(true);
                game.tick(1 / 60);
                game.setDuck(false);
                // Vary the time between the two key presses from 100 to 150 ms.
                runFrames(game, pauseFrames - 1);
                assert.equal(game.player.grounded, true);
                assert.ok(!game.tokens.includes(cue), "picked up the low token on the landing");
                game.jump();
                runFrames(game, 60);
                const sample = `${metres} m, roll ${roll}, second jump after ${pauseFrames}/60 s`;
                assert.equal(game.phase, "running", sample);
                assert.ok(second.x + second.w < game.player.x, sample);
                assert.ok(game.coins >= 4, sample);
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
