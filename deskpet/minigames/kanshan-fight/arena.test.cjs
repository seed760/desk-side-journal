const assert = require("node:assert/strict");
const test = require("node:test");
const { Game, WIDTH, EDGE, STANDING_HEIGHT, CROUCH_HEIGHT, LOW_LANE, HIGH_LANE } = require("./engine.js");
const { frameCamera, backdropRect, walkFrame, FightArena } = require("./arena.js");

const wide = 370 / 960;
const narrow = 1 / 1.72;
const dt = 1 / 60;
const near = (actual, expected) => assert.ok(Math.abs(actual - expected) < .00001, actual + " vs " + expected);
function actor(id, x, lift = 0, pose = "idle") {
    return { x, lift, fighter: { id, pose, crouching: pose === "crouch" } };
}
function pair(left, right) { return [actor("player", left), actor("cpu", right)]; }

test("keep the original 960-unit close shot, ease apart/back and pan to either end", () => {
    let camera = frameCamera(null, pair(602, 1030), wide, 0);
    near(camera.span, 960);
    near(camera.left + 480, WIDTH / 2);
    near(camera.floor, 370 * .90);
    const spread = pair(400, 1232);
    const goal = frameCamera(null, spread, wide, 0);
    camera = frameCamera(camera, spread, wide, dt);
    assert.ok(camera.span > 960 && camera.span < goal.span);
    for (let i = 0; i < 240; i++) camera = frameCamera(camera, spread, wide, dt);
    near(camera.span, goal.span);
    const close = frameCamera(camera, pair(602, 1030), wide, dt);
    assert.ok(close.span < camera.span && close.span > 960);
    for (const side of [-1, 1]) {
        const wall = side < 0 ? pair(EDGE, EDGE + 80) : pair(WIDTH - EDGE - 80, WIDTH - EDGE);
        const end = frameCamera(null, wall, wide, 0);
        near(end.left, side < 0 ? 0 : WIDTH - 960);
        near(end.span, 960);
    }
});

test("both walls, crossing fighters, jump apex, shadows and warning fit inside the painted scene", () => {
    for (const aspect of [wide, narrow]) {
        const end = frameCamera(null, pair(EDGE, WIDTH - EDGE), aspect, 0);
        near(end.left, 0); near(end.span, WIDTH);
        let cam;
        for (let t = 0; t <= 1.5; t += dt) {
            const travel = Math.min(1, t);
            const a = actor("player", EDGE + travel * (WIDTH - 2 * EDGE), 214 * Math.sin(travel * Math.PI));
            const b = actor("cpu", WIDTH - EDGE - travel * (WIDTH - 2 * EDGE), 0, "windup");
            cam = frameCamera(cam, [a, b], aspect, dt);
            for (const person of [a, b]) {
                assert.ok(person.x - EDGE >= cam.left - .001);
                assert.ok(person.x + EDGE <= cam.left + cam.span + .001);
                assert.ok(cam.floor >= person.lift + STANDING_HEIGHT + (person === b ? 44 : 12) - .001);
            }
            assert.ok(cam.floor + 8 <= cam.height);
            for (const [width, height] of [[1600, 900], [2880, 1000]]) {
                const bg = backdropRect({ width, height }, aspect);
                near(bg.width / bg.height, width / height);
                assert.ok(bg.x <= cam.left + .001 && bg.x + bg.width >= cam.left + cam.span - .001);
                assert.ok(bg.y <= -cam.floor && bg.y + bg.height >= cam.height - cam.floor);
            }
        }
    }
});

test("walking follows signed ground distance, including backing up, turning and stopping at a wall", () => {
    const a = Object.create(FightArena.prototype);
    a.gait = { player: { x: null, phase: 0 } };
    const game = new Game();
    const player = game.player;
    player.pose = "walk";
    const frame = () => a.actor(player, game.cpu, false).stride;
    assert.equal(frame(), "walk1");
    player.x += 28; assert.equal(frame(), "walk2");
    assert.equal(frame(), "walk2");
    player.x -= 56; assert.equal(frame(), "walk4");
    player.facing = -1;
    player.x -= 28; assert.equal(frame(), "walk1");
    player.pose = "jump"; player.x -= 140;
    frame(); player.pose = "walk";
    assert.equal(frame(), "walk1");
    assert.equal(walkFrame(112), "walk1");
});

test("render both sprites, backdrop, shadows, high wave, sparks and tell in a single camera transform", () => {
    const operations = [];
    const ctx = new Proxy({}, { get(obj, name) {
        if (name in obj) return obj[name];
        return (...args) => operations.push([name, ...args]);
    } });
    global.window = { devicePixelRatio: 1, matchMedia: () => ({ matches: true }) };
    try {
        const renderer = new FightArena({ clientWidth: 960, clientHeight: 370, getContext: () => ctx });
        renderer.backdrop = { width: 1600, height: 900 };
        const sprite = {};
        renderer.frames = { player: { crouch: sprite }, cpu: { idle: sprite } };
        const game = new Game();
        game.startRound();
        Object.assign(game.player, { pose: "guard", crouching: true, guarding: true, x: EDGE });
        Object.assign(game.cpu, { pose: "windup", x: WIDTH - EDGE,
            attack: { kind: "punch", lane: "high", elapsed: .02, windup: .2 } });
        game.waves = [{ owner: "cpu", id: 4, x: 901, facing: -1, lane: "high" }];
        renderer.draw(game, dt, [{ type: "swing", owner: "cpu", facing: -1, lane: "high" }]);
        const cuts = operations.filter(op => op[0] === "setTransform");
        assert.equal(cuts.length, 2); near(cuts[1][1], 960 / WIDTH);
        assert.equal(operations.filter(op => op[0] === "drawImage" && op[1] === sprite).length, 2);
        assert.ok(operations.findIndex(op => op[0] === "drawImage" && op[1] === renderer.backdrop) > operations.indexOf(cuts[1]));
        assert.ok(operations.some(op => op[0] === "ellipse" && op[1] === EDGE));
        assert.ok(operations.some(op => op[0] === "translate" && op[1] === 901 && op[2] === -HIGH_LANE));
        assert.ok(operations.some(op => op[0] === "translate" && op[1] === WIDTH - EDGE && op[2] < -STANDING_HEIGHT));
        assert.ok(operations.some(op => op[0] === "translate" && op[1] === WIDTH - EDGE - 82 && op[2] === -HIGH_LANE));
        const scales = operations.filter(op => op[0] === "scale" && op[1] === .51);
        assert.deepEqual(scales, [["scale", .51, .51], ["scale", .51, .51]]);
        assert.equal(HIGH_LANE, 113);
        assert.ok(LOW_LANE < HIGH_LANE && HIGH_LANE < CROUCH_HEIGHT && HIGH_LANE < STANDING_HEIGHT);
    } finally { delete global.window; }
});

test("each fighter releases the guard at low startup, throughout release and until guarding resumes", () => {
    const operations = [];
    const ctx = new Proxy({}, { get(obj, name) {
        return (...args) => operations.push([name, ...args]);
    } });
    const arena = Object.create(FightArena.prototype);
    Object.assign(arena, { ctx, reduceMotion: true, frames: {} });
    const game = new Game();
    game.startRound();
    for (const who of [game.player, game.cpu]) {
        arena.frames[who.id] = { idle: "idle", crouch: "guard", low: "low", wave: "wave", punch: "punch" };
        const pose = () => {
            operations.length = 0;
            arena.drawFighter({ fighter: who, x: who.x, lift: 0 }, 0, false, 0);
            return operations.find(op => op[0] === "drawImage")[1];
        };
        for (const kind of ["punch", "wave"]) {
            Object.assign(who, { pose: "guard", guarding: true, crouching: true, attack: null });
            assert.equal(pose(), "guard");
            Object.assign(who, { pose: "windup", guarding: false, attack: { kind, lane: "low",
                windup: .12, duration: .43, elapsed: .001, fired: false } });
            assert.equal(pose(), "low");
            who.pose = "attack";
            Object.assign(who.attack, { fired: true, elapsed: .42 });
            assert.equal(pose(), "low");
            Object.assign(who, { pose: "guard", guarding: true, attack: null });
            assert.equal(pose(), "guard");
            Object.assign(who, { pose: "windup", guarding: false, crouching: false,
                attack: { kind, lane: "high", windup: .12, elapsed: .119, duration: .43, fired: false } });
            assert.equal(pose(), "idle");
            who.pose = "attack"; who.attack.fired = true;
            assert.equal(pose(), kind);
        }
    }
});

test("both guards raise, catch and settle on the render clock, and discard interrupted cels", () => {
    const drawn = [];
    const ctx = new Proxy({ drawImage(image) { drawn.push(image); } }, {
        get(obj, name) { return name in obj ? obj[name] : () => {}; }
    });
    global.window = { devicePixelRatio: 1, matchMedia: () => ({ matches: false }) };
    try {
        for (const targetId of ["player", "cpu"]) {
            const arena = new FightArena({ clientWidth: 960, clientHeight: 370, getContext: () => ctx });
            for (const pose of ["idle", "low", "crouch", "guard-raise", "guard-impact"]) {
                arena.frames[targetId][pose] = pose;
            }
            const game = new Game();
            game.startRound();
            const opponent = targetId === "player" ? "cpu" : "player";
            const hold = { crouch: true };
            const draw = (elapsed, input = hold) => {
                game.cpuInput = () => targetId === "cpu" ? input : {};
                const events = game.step(elapsed, targetId === "player" ? input : {});
                drawn.length = 0;
                arena.draw(game, elapsed, events);
                assert.equal(drawn.length, 1);
                return drawn[0];
            };
            const waveAt = (target, source, lane) => game.waves.push({
                id: game.nextId++, kind: "wave", lane, x: game[target].x,
                owner: source, facing: game[source].facing, speed: 400
            });

            assert.equal(draw(dt), "guard-raise");
            assert.equal(draw(.06), "guard-raise");
            assert.equal(draw(0), "guard-raise");
            assert.equal(draw(.02), "crouch");
            waveAt(targetId, opponent, "high");
            assert.equal(draw(dt), "guard-impact");
            assert.equal(draw(.1), "guard-impact");
            assert.equal(draw(0), "guard-impact");
            assert.equal(draw(.03), "crouch");
            assert.equal(draw(dt, {}), "idle");
            waveAt(targetId, opponent, "high");
            assert.equal(draw(dt), "guard-impact"); // Catch immediately during entry.
            assert.equal(draw(dt, {}), "idle");
            assert.equal(draw(dt), "guard-raise"); // A previous impact cannot replay.
            // The opponent gets hit at the same time. Its hit stop must not
            // freeze the defender's old gloves over an immediate low counter.
            waveAt(opponent, targetId, "low");
            waveAt(targetId, opponent, "high");
            assert.equal(draw(dt), "guard-impact");
            assert.equal(draw(dt, { crouch: true, punch: true }), "low");

            for (let i = 0; i < 10; i++) draw(.1);
            assert.equal(draw(dt), "crouch");
            waveAt(targetId, opponent, "high");
            assert.equal(draw(dt), "guard-impact");
            waveAt(targetId, opponent, "high");
            assert.equal(draw(dt), "idle");
            assert.equal(game[targetId].pose, "stagger");

            // A first-frame catch can coincide with the hit that ends a round.
            for (let i = 0; i < 16; i++) draw(.1, {});
            game[opponent].hp = 1;
            waveAt(opponent, targetId, "low");
            waveAt(targetId, opponent, "high");
            assert.equal(draw(dt), "guard-impact");
            assert.ok(game.startRound());
            assert.equal(draw(dt), "guard-raise");
            arena.reduceMotion = true;
            waveAt(targetId, opponent, "high");
            assert.equal(draw(dt), "crouch");
            assert.equal(game[targetId].guardHits, 1);
        }
    } finally { delete global.window; }
});

test("block marks stay on the incoming side of the gloves and stagger remains readable for its entire timer", () => {
    const ops = [];
    const ctx = new Proxy({}, { get(object, name) {
        if (name in object) return object[name];
        return (...args) => ops.push([name, ...args]);
    } });
    global.window = { devicePixelRatio: 1, matchMedia: () => ({ matches: true }) };
    try {
        const renderer = new FightArena({ clientWidth: 960, clientHeight: 370, getContext: () => ctx });
        renderer.frames = { player: { idle: "left", crouch: "guard" }, cpu: { idle: "right", crouch: "guard" } };
        const game = new Game(); game.startRound();
        for (const [target, other] of [[game.player, game.cpu], [game.cpu, game.player]]) {
            Object.assign(target, { pose: "guard", guarding: true, crouching: true });
            // Test an old wave from the opposite direction of the current challenger.
            const blow = { type: "block", target: target.id, owner: other.id, facing: target.facing,
                lane: "high", kind: "wave", count: 1 };
            renderer.draw(game, dt, [blow]);
            const block = renderer.effects[renderer.effects.length - 1];
            const rear = target.id === "player" ? [193, 184] : [199, 212];
            const leading = target.id === "player" ? [256, 224] : [250, 231];
            const checkContact = (fx, [px, py]) => {
                near(fx.x, target.x + target.facing * (px - 192) * .51);
                near(fx.height, (318 - py) * .51);
                renderer.drawEffect(fx, 0);
                assert.ok(ops.some(op => op[0] === "translate" && op[1] === fx.x && op[2] === -fx.height));
            };
            checkContact(block, rear);
            renderer.draw(game, dt, [{ ...blow, facing: -target.facing }]);
            const front = renderer.effects[renderer.effects.length - 1];
            checkContact(front, leading);
            assert.ok(renderer.effects.every(fx => fx.type !== "hit"));
            const geometry = (effect) => {
                ops.length = 0; renderer.drawEffect(effect, 0);
                return ops.filter(op => op[0] === "quadraticCurveTo");
            };
            assert.equal(geometry(block).length, 2);
            assert.equal(geometry({ ...block, count: 2 }).length, 0);
            Object.assign(target, { pose: "stagger", guarding: false, crouching: false });
            for (const remaining of [1.5, .75, .008]) {
                target.stagger = remaining; ops.length = 0;
                renderer.draw(game, dt, []);
                assert.ok(ops.some(op => op[0] === "fillText" && op[1] === "失衡"));
                const timerBar = ops.find(op => op[0] === "fillRect" && op[1] === -26);
                near(timerBar[3], 52 * remaining / 1.5);
                assert.ok(ops.some(op => op[0] === "rotate" && op[1] < -.14));
            }
            target.pose = "hurt"; target.stagger = 0; target.hurt = .16;
            ops.length = 0; renderer.draw(game, dt, []);
            assert.ok(!ops.some(op => op[0] === "fillText" && op[1] === "失衡"));
            Object.assign(target, { pose: "idle", hurt: 0 });
        }
    } finally { delete global.window; }
});
