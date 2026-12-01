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

    function speedAt(travel) {
        return Math.min(510, START_SPEED + travel * 0.013);
    }

    function makeObstacle(type, x) {
        if (type === "bird") return { kind: type, x, y: GROUND - BIRD_CLEARANCE - 27, w: 59, h: 27 };
        if (type === "flock") {
            // Both birds carry the same trail banner. The actual rectangles
            // overlap at the ties, and their common span exceeds a full jump
            // at this height even at top speed.
            return {
                kind: type, x, y: GROUND - BIRD_CLEARANCE - 34, w: 336, h: 34,
                birds: [{ x: 0, y: 0, w: 70, h: 34 }, { x: 266, y: 0, w: 70, h: 34 }],
                banner: { x: 57, y: 5, w: 222, h: 28 }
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
        const left = body.left - rock.x, right = body.right - rock.x;
        let top = Infinity;
        for (let i = 1; i < edge.length; i++) {
            const [x0, y0] = edge[i - 1], [x1, y1] = edge[i];
            if (right <= x0 || left >= x1) continue;
            // The higher end of the overlapping segment is the first point hit on a drop.
            const x = y0 < y1 ? Math.max(left, x0) : Math.min(right, x1);
            top = Math.min(top, rock.y + y0 + (x - x0) * (y1 - y0) / (x1 - x0));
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

    class Game {
        constructor(random = Math.random) {
            this.random = random;
            this.reset("ready");
        }

        reset(phase) {
            this.phase = phase;
            this.travel = 0;
            this.distance = 0;
            this.coins = 0;
            this.speed = speedAt(0);
            this.player = { x: PLAYER_X, y: GROUND, grounded: true, ducking: false };
            this.velocityY = 0;
            this.duckHeld = false;
            this.dropRequested = false;
            this.accumulator = 0;
            this.obstacles = [];
            this.tokens = [415, 465, 515].map(x => ({ x, y: GROUND - 33, r: 13 }));
            this.obstacleCount = 0;
            this.nextObstacleAt = 790;
            this.extendCourse();
        }

        start() {
            this.reset("running");
        }

        jump() {
            if (this.phase !== "running" || !this.player.grounded) return;
            this.velocityY = -JUMP_SPEED;
            this.player.grounded = false;
            this.player.ducking = false;
        }

        releaseJump() {
            if (this.phase === "running") this.velocityY = Math.max(-TAP_SPEED, this.velocityY);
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
                this.phase = "paused";
            }
        }

        resume() {
            if (this.phase !== "paused") return;
            this.phase = "running";
            this.player.ducking = this.duckHeld && this.player.grounded;
        }

        extendCourse() {
            while (this.nextObstacleAt - this.travel <= WIDTH + 120) {
                const index = this.obstacleCount++;
                const x = this.nextObstacleAt - this.travel;
                const type = index < ENCOUNTERS.length ? ENCOUNTERS[index] :
                    ENCOUNTERS[Math.floor(this.random() * ENCOUNTERS.length)];
                const obstacle = makeObstacle(type, x);
                this.obstacles.push(obstacle);

                const middle = x + obstacle.w / 2;
                const stride = type === "flock" ? 116 : speedAt(this.nextObstacleAt) * 0.16;
                for (let i = -1; i <= 1; i++) {
                    const lift = obstacle.kind === "rock" ? 134 - 17 * Math.abs(i) : 19;
                    this.tokens.push({ x: middle + i * stride, y: GROUND - lift, r: 13 });
                }

                // Express the gap in seconds so even at top speed there is time
                // to land, then choose a fresh jump or duck for the next hazard.
                this.nextObstacleAt += obstacle.w + speedAt(this.nextObstacleAt) * (1.45 + this.random() * 0.72);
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
                if (this.phase === "over") return;
            }
            this.speed = speedAt(this.travel);
            const movement = this.speed * STEP;
            this.travel += movement;
            this.distance = Math.floor(this.travel / 16);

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
