(function () {
    "use strict";

    const WIDTH = 1632;
    const STEP = 1 / 120;
    const EDGE = 98.6;
    const SPACING = 64;
    const REACH = 132;
    const MAGAZINE = 6;
    const RECHARGE = 6;
    const ROUND_REWARD = 50;
    const WAVE_RADIUS = 27;
    const STANDING_HEIGHT = 158;
    const CROUCH_HEIGHT = 134;
    const GUARD_HEIGHT = 148;
    const HIGH_LANE = 113;
    const LOW_LANE = 27;
    const HIGH_RADIUS = 9;
    const JUMP_SPEED = 870;
    const GRAVITY = 1740;
    const AIR_SPEED = 368;
    const WALK_SPEED = 278;
    const STAGGER_TIME = 1.5;

    // Think intervals, attack windups and gaps are in seconds. Both fighters
    // have the same health, magazine and damage throughout the tournament.
    const OPPONENTS = [
        { think: .30, notice: .24, dodge: .12, aim: .12, read: 0, speed: 170, punch: .44, wave: .58, gap: 1.0, waveSpeed: 344 },
        { think: .105, notice: .10, dodge: .64, aim: .64, read: .64, speed: 232, punch: .155, wave: .265, gap: .19, waveSpeed: 397 },
        { think: .08, notice: .07, dodge: .88, aim: .88, read: .92, speed: 271, punch: .14, wave: .23, gap: .12, waveSpeed: 449 }
    ];

    function fighter(id, x, facing) {
        return {
            id, x, y: 0, vy: 0, facing, hp: 10, ammo: MAGAZINE, recharge: 0,
            pose: "idle", attack: null, crouching: false, moving: false, hurt: 0,
            knockback: 0, guarding: false, guardHits: 0, stagger: 0
        };
    }

    function clampX(x) { return Math.max(EDGE, Math.min(WIDTH - EDGE, x)); }
    function countdown(seconds) { return seconds <= STEP + 1e-9 ? 0 : seconds - STEP; }
    function dodges(target, lane, originY = 0) {
        if (lane === "low") return target.y > 0;
        const height = originY + HIGH_LANE;
        return target.y > height + HIGH_RADIUS || target.y + STANDING_HEIGHT < height - HIGH_RADIUS;
    }

    class Game {
        constructor({ random = Math.random } = {}) {
            this.random = random;
            this.phase = "ready";
            this.round = 0;
            this.difficulty = 1;
            this.results = [];
            this.setupArena();
        }

        setupArena() {
            this.player = fighter("player", WIDTH / 2 - 214, 1);
            this.cpu = fighter("cpu", WIDTH / 2 + 214, -1);
            this.waves = [];
            this.clock = 0;
            this.accumulator = 0;
            this.pending = {};
            this.nextId = 1;
            this.brain = {
                nextThink: .42, nextAttack: .75, move: 0, duckUntil: 0,
                lastThreat: 0, jump: false, attack: null,
                observed: 0, lastLane: null, guardLane: null, guardUntil: 0, lastCrouch: -1
            };
        }

        get nextDifficulty() {
            return Math.min(OPPONENTS.length, 1 + this.results.filter(result => result.outcome === "win").length);
        }

        startRound() {
            if (this.phase !== "ready" && this.phase !== "between") return false;
            this.setupArena();
            this.round++;
            this.difficulty = this.nextDifficulty;
            this.opponent = OPPONENTS[this.difficulty - 1];
            this.phase = "fighting";
            return true;
        }

        // Buffer a tap even if a high-refresh display has not accumulated a tick yet.
        step(dt, input = {}) {
            const events = [];
            if (this.phase !== "fighting" || !Number.isFinite(dt) || dt <= 0) return events;
            for (const key of ["jump", "punch", "wave"]) {
                if (input[key]) this.pending[key] = true;
            }
            if (input.punch || input.wave) this.pending.aimLow = !!input.crouch;
            this.accumulator += dt;
            while (this.accumulator + 1e-10 >= STEP && this.phase === "fighting") {
                this.accumulator -= STEP;
                this.tick({
                    move: Math.sign(input.move || 0), crouch: !!input.crouch,
                    aimLow: this.pending.aimLow,
                    jump: this.pending.jump, punch: this.pending.punch || input.punch,
                    wave: this.pending.wave || input.wave
                }, events);
                this.pending = {};
            }
            return events;
        }

        perceiveThreat() {
            const cpu = this.cpu;
            let threat = null;
            let soonest = Infinity;
            for (const wave of this.waves) {
                if (wave.owner === "cpu") continue;
                const travel = ((cpu.x - wave.x) * wave.facing - WAVE_RADIUS) / wave.speed;
                const horizon = wave.lane === "low" && this.difficulty === 3 ? .20 : .41;
                if (travel < -.07 || travel > horizon || travel >= soonest) continue;
                threat = wave;
                soonest = travel;
            }
            const strike = this.player.attack;
            if (strike && strike.kind === "punch" && strike.elapsed >= this.opponent.notice &&
                !strike.resolved && Math.abs(cpu.x - this.player.x) <= REACH + 14 &&
                strike.windup - strike.elapsed < soonest) return strike;
            return threat;
        }

        think() {
            const brain = this.brain, spec = this.opponent;
            const cpu = this.cpu, player = this.player;
            const gap = Math.abs(player.x - cpu.x);
            brain.nextThink = this.clock + spec.think * (.8 + this.random() * .4);
            // A crouching opponent cannot chase. Keep room for a grounded low wave
            // instead of trading directly into a stream of low punches.
            if (player.guarding) brain.lastCrouch = this.clock;
            const holdingLow = player.guarding || (player.hurt && this.clock - brain.lastCrouch < .22);
            const repeatingHigh = brain.guardLane === "high" && this.clock < brain.guardUntil;
            const zone = this.difficulty > 1 &&
                (holdingLow || (player.attack && player.attack.lane === "low") || (repeatingHigh && cpu.ammo));
            const desiredGap = zone ? REACH + 125 : REACH - 20;
            const toward = Math.sign(player.x - cpu.x);
            brain.move = gap > desiredGap ? toward : (zone && gap < desiredGap - 45 ? -toward : 0);
            // Learn a repeated lane from visible moves. Switching lanes breaks the read.
            const seen = player.attack;
            if (seen && seen.id !== brain.observed && seen.elapsed >= spec.notice) {
                brain.observed = seen.id;
                brain.guardLane = seen.lane === brain.lastLane && this.random() < spec.read ? seen.lane : null;
                brain.guardUntil = this.clock + .91;
                brain.lastLane = seen.lane;
            }
            if (gap < REACH + 50 && this.clock < brain.guardUntil) {
                if (brain.guardLane === "high") brain.duckUntil = this.clock + .18;
                if (brain.guardLane === "low" && !cpu.y && !cpu.attack) brain.jump = true;
            }
            const threat = this.perceiveThreat();
            if (threat && brain.lastThreat !== threat.id) {
                brain.lastThreat = threat.id;
                if (this.random() < spec.dodge && !dodges(cpu, threat.lane)) {
                    if (threat.lane === "high") brain.duckUntil = this.clock + .49;
                    else brain.jump = true;
                }
            }
            // Guard through the predicted contact. Once a high has been blocked,
            // use the opponent's visible recovery to counter, or take off if the
            // next upper attack is imminent instead of absorbing a second one.
            const recovering = seen && seen.fired && seen.kind === "punch" &&
                seen.elapsed >= seen.windup + seen.active;
            if (cpu.guardHits && recovering && this.difficulty > 1) {
                brain.duckUntil = 0;
                brain.guardUntil = 0;
                brain.nextAttack = Math.min(brain.nextAttack, this.clock);
            } else if (cpu.guardHits && threat && threat.lane === "high" &&
                this.difficulty > 1 && !cpu.y && !cpu.attack) {
                brain.jump = true;
                brain.duckUntil = 0;
            }
            if (cpu.attack || cpu.hurt || cpu.stagger || this.clock < brain.nextAttack) return;
            if (this.clock < brain.duckUntil && threat && threat.lane === "high" && !cpu.guardHits) return;
            let kind;
            if (gap <= REACH + 2) kind = "punch";
            else if (cpu.ammo > 0 && gap < 670 && this.random() < .68) kind = "wave";
            else return;

            let low = this.random() < .44;
            if (player.stagger > 0 || (player.attack && player.attack.lane === "low")) low = false;
            else if (this.random() < spec.aim) {
                if (holdingLow) low = true;
                else if (player.y > 0) low = false;
            }
            if (low && (cpu.y > 0 || brain.jump) && holdingLow) return;
            brain.attack = { kind, low };
            brain.nextAttack = this.clock + spec[kind] + .28 + spec.gap * (.72 + this.random() * .63);
        }

        cpuInput() {
            const brain = this.brain;
            if (this.clock >= brain.nextThink) this.think();
            const attack = brain.attack;
            const input = {
                move: brain.move, crouch: this.clock < brain.duckUntil || (attack && attack.low),
                jump: brain.jump, punch: attack && attack.kind === "punch", wave: attack && attack.kind === "wave"
            };
            brain.jump = false;
            brain.attack = null;
            return input;
        }

        control(who, input, speed) {
            who.hurt = countdown(who.hurt);
            who.stagger = countdown(who.stagger);
            if (who.recharge > 0) {
                who.recharge = countdown(who.recharge);
                if (who.recharge === 0) who.ammo = MAGAZINE;
            }
            const locked = who.hurt > 0 || who.stagger > 0;
            if (input.jump && who.y === 0 && !who.attack && !locked) who.vy = JUMP_SPEED;
            if (who.y > 0 || who.vy > 0) {
                who.vy -= GRAVITY * STEP;
                who.y = Math.max(0, who.y + who.vy * STEP);
                if (who.y === 0) who.vy = 0;
            }
            who.crouching = who.y === 0 && !locked &&
                (who.attack ? who.attack.lane === "low" : !!input.crouch);

            if (!who.attack && !locked) {
                const kind = input.punch ? "punch" : (input.wave && who.ammo ? "wave" : null);
                const aimLow = input.aimLow === undefined ? input.crouch : input.aimLow;
                if (kind) {
                    who.crouching = who.y === 0 && !!aimLow;
                    this.beginAttack(who, kind, who.crouching ? "low" : "high");
                }
            }
            who.guarding = who.crouching && !who.attack;
            if (!who.guarding) who.guardHits = 0;
            const pace = who.crouching ? 0 : (who.attack ? .16 : 1);
            who.moving = !!input.move && !!pace && !locked;
            const velocity = who.moving ? input.move * (who.y > 0 ? AIR_SPEED : speed) * pace : 0;
            who.x = clampX(who.x + (velocity + who.knockback) * STEP);
            who.knockback *= .87;
        }

        beginAttack(who, kind, lane) {
            const windup = who.id === "cpu" ? this.opponent[kind] : (kind === "punch" ? .12 : .17);
            who.attack = {
                kind, id: this.nextId++, lane, facing: who.facing,
                elapsed: 0, windup, active: kind === "punch" ? .095 : STEP,
                duration: windup + (kind === "punch" ? .285 : .36), fired: false, resolved: false
            };
        }

        separate(previousSide) {
            const a = this.player, b = this.cpu;
            const gap = (b.x - a.x) * previousSide;
            if (gap >= SPACING) return;
            if (a.y !== b.y) {
                const lower = a.y < b.y ? a : b, upper = lower === a ? b : a;
                const height = lower.guarding ? GUARD_HEIGHT : lower.crouching ? CROUCH_HEIGHT : STANDING_HEIGHT;
                if (upper.y - lower.y >= height) return;
                // Slide the airborne fighter along the body until its feet clear
                // the head; jumping into someone must not drag them sideways.
                const side = upper === b ? previousSide : -previousSide;
                upper.x = clampX(lower.x + side * SPACING);
                lower.x = upper.x - side * SPACING;
                return;
            }
            const center = Math.max(EDGE + SPACING / 2, Math.min(WIDTH - EDGE - SPACING / 2, (a.x + b.x) / 2));
            a.x = center - previousSide * SPACING / 2;
            b.x = center + previousSide * SPACING / 2;
        }

        resolveAttack(who, other, hits, events) {
            const attack = who.attack;
            if (!attack) return;
            attack.elapsed += STEP;
            if (attack.elapsed + 1e-9 >= attack.windup) {
                if (!attack.fired) {
                    attack.fired = true;
                    const x = who.x + attack.facing * 34;
                    events.push({ type: attack.kind === "wave" ? "wave" : "swing",
                        owner: who.id, lane: attack.lane, facing: attack.facing, x });
                    if (attack.kind === "wave") {
                        who.ammo--;
                        if (!who.ammo) who.recharge = RECHARGE;
                        this.waves.push({ id: attack.id, owner: who.id, facing: attack.facing,
                            kind: "wave", lane: attack.lane, x, speed: who.id === "cpu" ? this.opponent.waveSpeed : 427 });
                    }
                }
                const toTarget = (other.x - who.x) * attack.facing;
                if (attack.kind === "punch" && !attack.resolved && attack.elapsed <= attack.windup + attack.active &&
                    toTarget >= 0 && toTarget <= REACH && !dodges(other, attack.lane, who.y)) {
                    attack.resolved = true;
                    hits.push({ target: other, attack });
                }
            }
            if (attack.elapsed >= attack.duration) who.attack = null;
        }

        moveWaves(hits) {
            this.waves = this.waves.filter(wave => {
                const target = wave.owner === "player" ? this.cpu : this.player;
                const previous = wave.x;
                wave.x += wave.facing * wave.speed * STEP;
                if (Math.min(previous, wave.x) <= target.x + WAVE_RADIUS &&
                    Math.max(previous, wave.x) >= target.x - WAVE_RADIUS && !dodges(target, wave.lane)) {
                    hits.push({ target, attack: wave });
                    return false;
                }
                return wave.x >= -WAVE_RADIUS && wave.x <= WIDTH + WAVE_RADIUS;
            });
        }

        hit({ target, attack }, events) {
            const contact = { target: target.id, owner: target === this.cpu ? "player" : "cpu",
                kind: attack.kind, lane: attack.lane, facing: attack.facing, x: target.x };
            if (target.guarding && attack.lane === "high") {
                target.guardHits++;
                events.push({ type: "block", ...contact, count: target.guardHits });
                if (target.guardHits === 2) {
                    target.stagger = STAGGER_TIME;
                    target.guarding = target.crouching = false;
                    target.guardHits = 0;
                    events.push({ type: "stagger", ...contact, duration: STAGGER_TIME });
                }
                return;
            }
            target.guardHits = 0;
            target.guarding = target.crouching = false;
            target.hp = Math.max(0, target.hp - 1);
            target.hurt = .16;
            target.knockback = attack.facing * 212;
            // Attacks still winding up can be interrupted; already emitted waves keep travelling.
            if (target.attack && !target.attack.fired) target.attack = null;
            events.push({ type: "hit", ...contact });
        }

        updatePose(who) {
            if (!who.hp) who.pose = "ko";
            else if (who.stagger) who.pose = "stagger";
            else if (who.hurt) who.pose = "hurt";
            else if (who.attack) who.pose = who.attack.fired ? "attack" : "windup";
            else if (who.y > 0) who.pose = "jump";
            else if (who.guarding) who.pose = "guard";
            else who.pose = who.moving ? "walk" : "idle";
        }

        tick(input, events) {
            this.clock += STEP;
            const a = this.player, b = this.cpu;
            const side = Math.sign(b.x - a.x) || a.facing;
            a.facing = a.attack ? a.attack.facing : side;
            b.facing = b.attack ? b.attack.facing : -side;
            const cpuInput = this.cpuInput();
            this.control(a, input, WALK_SPEED);
            this.control(b, cpuInput, this.opponent.speed);
            this.separate(side);
            const hits = [];
            this.resolveAttack(a, b, hits, events);
            this.resolveAttack(b, a, hits, events);
            this.moveWaves(hits);
            for (const hit of hits) this.hit(hit, events);
            this.updatePose(a);
            this.updatePose(b);
            if (!a.hp || !b.hp) {
                const outcome = a.hp > 0 ? "win" : b.hp > 0 ? "loss" : "draw";
                const result = { round: this.round, difficulty: this.difficulty, outcome, reward: outcome === "win" ? ROUND_REWARD : 0 };
                this.results.push(result);
                this.phase = this.round === 3 ? "finished" : "between";
                events.push({ type: "roundEnd", ...result });
            }
        }
    }

    const api = { Game, WIDTH, EDGE, STEP, REACH, MAGAZINE, RECHARGE, ROUND_REWARD,
        STANDING_HEIGHT, CROUCH_HEIGHT, GUARD_HEIGHT, HIGH_LANE, LOW_LANE, STAGGER_TIME };
    if (typeof module !== "undefined" && module.exports) module.exports = api;
    if (typeof window !== "undefined") window.KanshanFight = api;
})();
