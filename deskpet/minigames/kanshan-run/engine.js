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

    function speedAt(travel) {
        return Math.min(510, 252 + travel * 0.013);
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

    function hitsObstacle(body, obstacle) {
        return body.right > obstacle.x + 5 && body.left < obstacle.x + obstacle.w - 5 &&
            body.bottom > obstacle.y + 5 && body.top < obstacle.y + obstacle.h - 4;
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
            this.duckHeld = Boolean(held);
            if (this.phase === "running") this.player.ducking = this.duckHeld && this.player.grounded;
        }

        pause() {
            if (this.phase === "running") this.phase = "paused";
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
                const flying = index === 2 || (index > 2 && this.random() < 0.32);
                const w = flying ? 59 : 40 + (index > 0 ? Math.floor(this.random() * 15) : 0);
                const h = flying ? 27 : 35 + (index > 0 ? Math.floor(this.random() * 13) : 0);
                const y = GROUND - h - (flying ? BIRD_CLEARANCE : 0);
                this.obstacles.push({ kind: flying ? "bird" : "rock", x, y, w, h });

                const middle = x + w / 2;
                const stride = speedAt(this.nextObstacleAt) * 0.16;
                for (let i = -1; i <= 1; i++) {
                    const lift = flying ? 19 : 134 - 17 * Math.abs(i);
                    this.tokens.push({ x: middle + i * stride, y: GROUND - lift, r: 13 });
                }

                // Express the gap in seconds so even at top speed there is time
                // to land, then choose a fresh jump or duck for the next hazard.
                this.nextObstacleAt += w + speedAt(this.nextObstacleAt) * (1.45 + this.random() * 0.72);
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

        advance(events) {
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

            if (this.obstacles.some(obstacle => hitsObstacle(body, obstacle))) {
                this.phase = "over";
                return;
            }

            this.tokens = this.tokens.filter(token => {
                if (!touchesToken(body, token)) return token.x + token.r >= 0;
                this.coins++;
                events.push({ type: "coin", x: token.x, y: token.y });
                return false;
            });
            this.obstacles = this.obstacles.filter(obstacle => obstacle.x + obstacle.w >= 0);
            this.extendCourse();
        }
    }

    const api = { Game, WIDTH, HEIGHT, GROUND, PLAYER_X };
    if (typeof module !== "undefined" && module.exports) module.exports = api;
    else window.KanshanRun = api;
})();
