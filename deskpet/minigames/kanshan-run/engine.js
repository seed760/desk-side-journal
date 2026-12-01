(function () {
    "use strict";

    const WIDTH = 960;
    const HEIGHT = 400;
    const GROUND = 318;
    const PLAYER_X = 164;
    const STEP = 1 / 120;
    const GRAVITY = 1480;
    const JUMP_SPEED = 635;
    const TAP_SPEED = 412;
    const BIRD_CLEARANCE = 55;
    const START_SPEED = 324.8;
    // With 16 world pixels per metre, these two ramps cover 8 km in 180 seconds.
    const SPEED_AT_900M = 670;
    const TOP_SPEED = 854;
    const METRE = 16;
    const MAX_SPEED_DISTANCE = 8000 * METRE;
    const ROCK_SIZES = {
        small: [40, 35], tall: [43, 78], wide: [96, 42], large: [94, 78]
    };
    // Upper edges of the new rocks, just inside their drawn silhouettes.
    const ROCK_EDGES = {
        tall: [[4, 71], [15, 22], [24, 5], [30, 26], [39, 71]],
        wide: [[5, 36], [21, 23], [30, 25], [43, 10], [53, 5], [64, 10], [73, 22], [80, 23], [91, 36]],
        large: [[5, 68], [15, 30], [28, 9], [40, 5], [54, 8], [72, 12], [81, 23], [90, 68]]
    };
    const ENCOUNTERS = ["small", "tall", "bird", "wide", "flock", "large"];
    // Each step gives the shape, seconds since the previous obstacle centre,
    // and optionally the number of pebbles to clear in one jump.
    const PATTERNS = {
        pebbleSteps: { metres: 800, steps: [["small", 0], ["small", .66], ["small", .72]] },
        birdTrail: { metres: 1500, steps: [["small", 0], ["bird", .53], ["wide", .66]] },
        needleSteps: { metres: 2300, steps: [["tall", 0], ["tall", .58], ["tall", .63]] },
        skippingStones: { metres: 4000, steps: [["small", 0, 2], ["small", .77, 3]] },
        flyover: { metres: 5500, steps: [["bird", 0], ["wide", .67], ["bird", .54]] }
    };

    function speedAt(travel) {
        const distance = Math.min(travel, MAX_SPEED_DISTANCE) / METRE;
        if (distance <= 900) return START_SPEED + (SPEED_AT_900M - START_SPEED) * distance / 900;
        return SPEED_AT_900M + (TOP_SPEED - SPEED_AT_900M) * (distance - 900) / (8000 - 900);
    }

    function makeObstacle(type, x, speed) {
        if (type === "bird") return { kind: type, x, y: GROUND - BIRD_CLEARANCE - 27, w: 59, h: 27 };
        if (type === "flock") {
            // Extend the flag at high speeds so the flock stays overhead for
            // longer than a full jump can clear at this height.
            const width = Math.max(336, speed * .535);
            return {
                kind: type, x, y: GROUND - BIRD_CLEARANCE - 34, w: width, h: 34,
                birds: [{ x: 0, y: 0, w: 70, h: 34 }, { x: width - 70, y: 0, w: 70, h: 34 }],
                banner: { x: 57, y: 5, w: width - 114, h: 28 }
            };
        }
        const [w, h] = ROCK_SIZES[type];
        return { kind: "rock", variant: type, x, y: GROUND - h, w, h };
    }

    function playerBounds(player) {
        const halfWidth = player.ducking ? 22 : 17;
        return {
            left: player.x - halfWidth,
            right: player.x + halfWidth,
            top: player.y - (player.ducking ? 46 : 65),
            bottom: player.y - 3
        };
    }

    function contactTop(body, x, y, w, h) {
        if (body.right <= x + 5 || body.left >= x + w - 5 ||
            body.bottom <= y + 5 || body.top >= y + h - 4) return Infinity;
        return y + 5;
    }

    function rockContactTop(body, rock, edge) {
        if (body.top >= rock.y + rock.h - 4 || body.bottom <= rock.y) return Infinity;
        const [w, h] = ROCK_SIZES[rock.variant];
        const left = (body.left - rock.x) * w / rock.w, right = (body.right - rock.x) * w / rock.w;
        let top = Infinity;
        for (let i = 1; i < edge.length; i++) {
            const [x0, y0] = edge[i - 1], [x1, y1] = edge[i];
            if (right <= x0 || left >= x1) continue;
            // The higher end of the overlapping segment is the first point hit on a drop.
            const x = y0 < y1 ? Math.max(left, x0) : Math.min(right, x1);
            const heightInOutline = y0 + (x - x0) * (y1 - y0) / (x1 - x0);
            top = Math.min(top, rock.y + heightInOutline * rock.h / h);
        }
        return body.bottom > top ? top : Infinity;
    }

    function firstContactTop(body, obstacles) {
        let top = Infinity;
        for (const o of obstacles) {
            if (body.right <= o.x || body.left >= o.x + o.w) continue;
            if (o.kind === "flock") {
                const check = part => contactTop(body, o.x + part.x, o.y + part.y, part.w, part.h);
                top = Math.min(top, check(o.banner), check(o.birds[0]), check(o.birds[1]));
            } else if (o.kind === "rock" && ROCK_EDGES[o.variant]) {
                top = Math.min(top, rockContactTop(body, o, ROCK_EDGES[o.variant]));
            } else {
                top = Math.min(top, contactTop(body, o.x, o.y, o.w, o.h));
            }
        }
        return top;
    }

    function touchesToken(body, token) {
        const dx = Math.max(body.left - token.x, 0, token.x - body.right);
        const dy = Math.max(body.top - token.y, 0, token.y - body.bottom);
        return dx * dx + dy * dy <= token.r * token.r;
    }

    // Weather draws must not consume the random sequence used to generate the course.
    function randomWeather() {
        return globalThis.crypto.getRandomValues(new Uint32Array(1))[0] / 0x100000000;
    }

    class Game {
        constructor(random = Math.random, environmentRandom = randomWeather) {
            this.random = random;
            this.environmentRandom = environmentRandom;
            this.reset("ready");
        }

        reset(phase) {
            this.phase = phase;
            this.travel = 0;
            this.distance = 0;
            this.environment = { night: false, snow: false };
            this.nextEnvironmentAt = 1500;
            this.coins = 0;
            this.speed = speedAt(0);
            this.player = { x: PLAYER_X, y: GROUND, grounded: true, ducking: false };
            this.velocityY = 0;
            this.duckHeld = false;
            this.dropRequested = false;
            this.jumpAfterDrop = 0;
            this.accumulator = 0;
            this.obstacles = [];
            this.tokens = [415, 465, 515].map(x => ({ x, y: GROUND - 33, r: 13 }));
            this.obstacleCount = 0;
            this.closeGapsLeft = 0;
            this.nextObstacleAt = 790;
            this.nextPairAt = PLAYER_X + 3500 * METRE;
            this.nextPatternAt = PLAYER_X + PATTERNS.pebbleSteps.metres * METRE;
            this.unlockedPatterns = 0;
            this.lastPattern = null;
            this.extendCourse();
        }

        start() {
            this.reset("running");
        }

        jump() {
            if (this.phase !== "running") return;
            if (this.dropRequested) {
                this.jumpAfterDrop = JUMP_SPEED;
                return;
            }
            if (!this.player.grounded) return;
            this.velocityY = -JUMP_SPEED;
            this.player.grounded = false;
            this.player.ducking = false;
        }

        releaseJump() {
            if (this.phase !== "running") return;
            if (this.jumpAfterDrop) this.jumpAfterDrop = TAP_SPEED;
            this.velocityY = Math.max(-TAP_SPEED, this.velocityY);
        }

        setDuck(held) {
            held = Boolean(held);
            if (this.phase === "running" && held && !this.duckHeld && !this.player.grounded) {
                this.dropRequested = true;
            }
            this.duckHeld = held;
            if (this.phase === "running") this.player.ducking = this.duckHeld && this.player.grounded;
        }

        pause() {
            if (this.phase === "running") {
                this.dropRequested = false;
                this.jumpAfterDrop = 0;
                this.phase = "paused";
            }
        }

        resume() {
            if (this.phase !== "paused") return;
            this.phase = "running";
            this.player.ducking = this.duckHeld && this.player.grounded;
        }

        updateEnvironment() {
            while (this.distance >= this.nextEnvironmentAt) {
                if (this.nextEnvironmentAt === 1500) {
                    this.environment = { night: true, snow: false };
                    this.nextEnvironmentAt = 2500;
                    continue;
                }
                if (this.nextEnvironmentAt === 2500) {
                    this.environment = { night: true, snow: true };
                } else {
                    // Choose between changing the light, the snow, or both.
                    const change = Math.floor(this.environmentRandom() * 3);
                    const { night, snow } = this.environment;
                    this.environment = { night: change === 1 ? night : !night, snow: change === 0 ? snow : !snow };
                }
                this.nextEnvironmentAt += 1500;
            }
        }

        placeObstacle(type, x, speed) {
            const obstacle = makeObstacle(type, x, speed);
            this.obstacles.push(obstacle);
            const middle = x + obstacle.w / 2;
            const stride = type === "flock" ? 116 : speed * 0.16;
            for (let i = -1; i <= 1; i++) {
                const lift = obstacle.kind === "rock" ? 134 - 17 * Math.abs(i) : 19;
                this.tokens.push({ x: middle + i * stride, y: GROUND - lift, r: 13 });
            }
            return obstacle.w;
        }

        placePattern(type, x, speed) {
            let last;
            for (const [shape, seconds, count = 1] of PATTERNS[type].steps) {
                if (last && last.kind === "rock") {
                    // Low token marks a clear landing after the whole jump.
                    this.tokens.push({ x: last.x + last.w / 2 + speed * .18, y: GROUND - 21, r: 13 });
                }
                for (let i = 0; i < count; i++) {
                    const obstacle = makeObstacle(shape, x, speed);
                    if (last) {
                        const stride = i === 0 ? speed * seconds : 145;
                        obstacle.x = last.x + (last.w - obstacle.w) / 2 + stride;
                    }
                    const lift = shape === "bird" ? 19 : 134 - 10 * Math.abs(i - (count - 1) / 2);
                    this.obstacles.push(obstacle);
                    this.tokens.push({ x: obstacle.x + obstacle.w / 2, y: GROUND - lift, r: 13 });
                    last = obstacle;
                }
            }
            return last.x + last.w - x;
        }

        placeDropPair(x, speed) {
            // Scale the gap with speed so two ordinary jumps work even at the cap.
            const separation = speed * (.77 + .03 * this.random());
            for (const left of [x, x + separation]) {
                this.obstacles.push(makeObstacle("large", left, speed));
            }
            const width = ROCK_SIZES.large[0];
            const first = x + width / 2, second = first + separation;
            for (const [center, lift] of [[first - speed * .16, 117], [first, 134],
                [first + separation * .4, 21], [second, 134], [second + speed * .16, 117]]) {
                this.tokens.push({ x: center, y: GROUND - lift, r: 13 });
            }
            return separation + width;
        }

        choosePattern(metres) {
            const available = Object.keys(PATTERNS).filter(type => PATTERNS[type].metres <= metres);
            let choice;
            if (available.length > this.unlockedPatterns) {
                choice = available[available.length - 1];
                this.unlockedPatterns = available.length;
            } else {
                const others = available.filter(type => type !== this.lastPattern);
                choice = others.length ? others[Math.floor(this.random() * others.length)] : available[0];
            }
            this.lastPattern = choice;
            return choice;
        }

        extendCourse() {
            while (this.nextObstacleAt - this.travel <= WIDTH + 120) {
                const x = this.nextObstacleAt - this.travel;
                const at = this.nextObstacleAt - PLAYER_X;
                const speed = speedAt(at);
                const difficulty = Math.min(1, at / MAX_SPEED_DISTANCE);
                const index = this.obstacleCount++;
                let width;
                if (index >= ENCOUNTERS.length && this.nextObstacleAt >= this.nextPairAt) {
                    width = this.placeDropPair(x, speed);
                    this.obstacleCount++;
                    this.closeGapsLeft = 0;
                    this.nextPairAt = this.nextObstacleAt + width + speed * (12 - 5 * difficulty + this.random() * 5);
                } else if (index >= ENCOUNTERS.length && this.nextObstacleAt >= this.nextPatternAt) {
                    const first = this.obstacles.length;
                    width = this.placePattern(this.choosePattern(at / METRE), x, speed);
                    this.obstacleCount += this.obstacles.length - first - 1;
                    this.nextPatternAt = this.nextObstacleAt + width + speed * (9 - 3 * difficulty + this.random() * 3);
                    this.closeGapsLeft = 0;
                } else {
                    const type = index < ENCOUNTERS.length ? ENCOUNTERS[index] :
                        ENCOUNTERS[Math.floor(this.random() * ENCOUNTERS.length)];
                    width = this.placeObstacle(type, x, speed);
                }
                let gap;
                if (index < ENCOUNTERS.length - 1) {
                    gap = 1.05 + this.random() * .38;
                } else if (this.closeGapsLeft === 0) {
                    // A breathing space separates clusters of varying length.
                    gap = 1.40 + this.random() * .65;
                    this.closeGapsLeft = 2 + Math.floor(this.random() * (3 + difficulty));
                } else {
                    this.closeGapsLeft--;
                    // Leaving a crouch takes less time than landing from a full jump.
                    const last = this.obstacles[this.obstacles.length - 1];
                    const minimum = last.kind === "rock" ? .78 : .55;
                    gap = minimum - .05 * difficulty + this.random() * .20;
                }
                if (this.nextObstacleAt + width + speed * gap >= this.nextPatternAt) {
                    // Leave time to read the first shape and its coin trail.
                    gap = Math.max(gap, 1);
                }
                this.nextObstacleAt += width + speed * gap;
            }
        }

        tick(seconds) {
            const events = [];
            if (this.phase !== "running" || !Number.isFinite(seconds) || seconds <= 0) return events;
            // Discard long stalls instead of fast-forwarding into an unseen obstacle.
            this.accumulator += Math.min(seconds, 0.25);
            while (this.accumulator >= STEP && this.phase === "running") {
                this.accumulator -= STEP;
                this.advance(events);
            }
            return events;
        }

        collectTokens(body, events) {
            this.tokens = this.tokens.filter(token => {
                if (!touchesToken(body, token)) return token.x + token.r >= 0;
                this.coins++;
                events.push({ type: "coin", x: token.x, y: token.y });
                return false;
            });
        }

        drop(events) {
            // The press lands at the beginning of this physics step. Sweep
            // the upright airborne body down, stopping at the first solid.
            const player = this.player;
            const sweep = playerBounds(player);
            sweep.bottom = GROUND - 3;
            const hit = firstContactTop(sweep, this.obstacles);
            player.y = Math.min(GROUND, Math.max(player.y, hit + 3));
            sweep.bottom = player.y - 3;
            this.collectTokens(sweep, events);
            this.velocityY = 0;
            player.grounded = hit === Infinity;
            player.ducking = player.grounded && this.duckHeld;
            if (!player.grounded) this.phase = "over";
        }

        advance(events) {
            if (this.dropRequested) {
                this.dropRequested = false;
                this.drop(events);
                // A second key press can arrive before the fixed step consumes
                // the drop. Launch it now only if the descent actually landed.
                if (this.player.grounded && this.jumpAfterDrop) {
                    this.jump();
                    this.velocityY = -this.jumpAfterDrop;
                }
                this.jumpAfterDrop = 0;
                if (this.phase === "over") return;
            }
            const movement = this.speed * STEP;
            this.travel += movement;
            this.speed = speedAt(this.travel);
            this.distance = Math.floor(this.travel / METRE);
            if (this.distance >= this.nextEnvironmentAt) this.updateEnvironment();

            const player = this.player;
            if (!player.grounded) {
                this.velocityY += GRAVITY * STEP;
                player.y += this.velocityY * STEP;
                if (player.y >= GROUND) {
                    player.y = GROUND;
                    player.grounded = true;
                    this.velocityY = 0;
                }
            }
            player.ducking = player.grounded && this.duckHeld;
            const body = playerBounds(player);
            for (const obstacle of this.obstacles) obstacle.x -= movement;
            for (const token of this.tokens) token.x -= movement;

            if (firstContactTop(body, this.obstacles) !== Infinity) {
                this.phase = "over";
                return;
            }

            this.collectTokens(body, events);
            this.obstacles = this.obstacles.filter(obstacle => obstacle.x + obstacle.w >= 0);
            this.extendCourse();
        }
    }

    const api = { Game, WIDTH, HEIGHT, GROUND, PLAYER_X };
    if (typeof module !== "undefined" && module.exports) module.exports = api;
    else window.KanshanRun = api;
})();
