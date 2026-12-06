const { test } = require("node:test");
const assert = require("node:assert/strict");
const bindFightControls = require("./controls.js");

function setup() {
    const view = new EventTarget(), world = new EventTarget();
    world.ownerDocument = { defaultView: view };
    let enabled = true, focused = 0;
    const pad = new EventTarget();
    let captured, lit;
    pad.dataset = { key: "crouch" };
    pad.classList = { toggle(name, active) { lit = active; } };
    pad.setPointerCapture = id => { captured = id; };
    const controls = bindFightControls(world, [pad], () => enabled, () => focused++);
    function send(target, type, init) {
        const event = Object.assign(new Event(type, { cancelable: true }), init);
        target.dispatchEvent(event);
        return event.defaultPrevented;
    }
    return {
        ...controls,
        key: (type, code, extra = {}) => send(view, type, { code, ...extra }),
        down: (button, extra = {}) => send(world, "mousedown", { button, ...extra }),
        up: button => send(view, "mouseup", { button }),
        move: buttons => send(view, "mousemove", { buttons }),
        menu: () => send(world, "contextmenu", {}),
        pad: (type, id) => send(pad, type, { pointerId: id, button: 0 }),
        padState: () => [captured, lit],
        enable(value) { enabled = value; }, focused: () => focused
    };
}

test("Space jumps once and both Shifts share crouch with the existing keyboard bindings", () => {
    const c = setup();
    assert.ok(c.key("keydown", "Space"));
    assert.ok(c.read().jump);
    c.key("keydown", "Space", { repeat: true });
    assert.equal(c.read().jump, false);
    c.key("keyup", "Space");
    for (const code of ["ShiftLeft", "ShiftRight", "KeyS", "ArrowDown"]) c.key("keydown", code);
    for (const code of ["ShiftRight", "KeyS", "ArrowDown"]) c.key("keyup", code);
    assert.ok(c.read().crouch);
    c.key("keyup", "ShiftLeft");
    assert.equal(c.read().crouch, false);
    for (const code of ["ArrowUp", "KeyW", "Space"]) {
        c.key("keydown", code);
        c.key("keyup", code);
        assert.ok(c.read().jump);
    }
});

test("mouse buttons can overlap and release outside the canvas without cancelling keyboard input", () => {
    const c = setup();
    c.down(0); c.down(2);
    assert.deepEqual(c.read(), { move: 0, crouch: false, jump: false, punch: true, wave: true });
    c.key("keydown", "KeyJ");
    c.up(0);
    const chord = c.read();
    assert.ok(chord.punch && chord.wave);
    c.key("keyup", "KeyJ");
    assert.equal(c.read().punch, false);
    c.move(0);
    assert.equal(c.read().wave, false);
    assert.equal(c.focused(), 2);
    assert.ok(c.menu());
});

test("a quick Shift + right click still produces a low wave, and Shift + left produces a low punch", () => {
    for (const [button, action] of [[0, "punch"], [2, "wave"]]) {
        const c = setup();
        c.key("keydown", "ShiftRight");
        c.down(button); c.up(button);
        c.key("keyup", "ShiftRight");
        const input = c.read();
        assert.ok(input.crouch && input[action]);
        const next = c.read();
        assert.ok(!next.crouch && !next[action]);
    }
});

test("pausing clears held actions; clicks with a dialog open and touch-generated mouse events are ignored", () => {
    const c = setup();
    c.key("keydown", "KeyD"); c.key("keydown", "ShiftLeft"); c.down(2);
    c.clear(); c.enable(false);
    assert.equal(c.down(0), false);
    assert.equal(c.key("keydown", "Space"), false);
    assert.deepEqual(c.read(), { move: 0, crouch: false, jump: false, punch: false, wave: false });
    c.enable(true);
    assert.equal(c.down(0, { sourceCapabilities: { firesTouchEvents: true } }), false);
    assert.equal(c.down(1), false);
    assert.equal(c.read().punch, false);
    c.pad("pointerdown", 4);
    assert.ok(c.read().crouch);
    assert.deepEqual(c.padState(), [4, true]);
    c.pad("pointercancel", 4);
    assert.equal(c.read().crouch, false);
});
