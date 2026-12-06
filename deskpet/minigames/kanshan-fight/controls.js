(function () {
    "use strict";
    const keyMap = {
        ArrowLeft: "left", KeyA: "left", ArrowRight: "right", KeyD: "right",
        ArrowUp: "jump", KeyW: "jump", Space: "jump",
        ArrowDown: "crouch", KeyS: "crouch", ShiftLeft: "crouch", ShiftRight: "crouch",
        KeyJ: "punch", KeyK: "wave"
    };

    function bindFightControls(world, buttons, enabled, focusArena) {
        const view = world.ownerDocument.defaultView;
        const held = new Map(), taps = new Set();
        let tapLow = false;

        function refreshKeys() {
            const active = new Set(held.values());
            buttons.forEach(button => button.classList.toggle("pressed", active.has(button.dataset.key)));
        }
        function clear() {
            held.clear(); taps.clear(); tapLow = false; refreshKeys();
        }
        function press(source, key) {
            if (held.has(source) || !enabled()) return;
            held.set(source, key);
            if (key === "jump" || key === "punch" || key === "wave") {
                taps.add(key);
                if (key !== "jump" && Array.from(held.values()).includes("crouch")) tapLow = true;
            }
            refreshKeys();
        }
        function release(source) {
            if (held.delete(source)) refreshKeys();
        }
        function read() {
            const active = new Set(held.values());
            const input = {
                move: Number(active.has("right")) - Number(active.has("left")),
                crouch: active.has("crouch") || tapLow, jump: taps.has("jump"),
                punch: active.has("punch") || taps.has("punch"), wave: active.has("wave") || taps.has("wave")
            };
            taps.clear(); tapLow = false;
            return input;
        }

        view.addEventListener("keydown", event => {
            if (!enabled() || event.ctrlKey || event.metaKey || event.altKey || !keyMap[event.code]) return;
            event.preventDefault();
            if (!event.repeat) press(event.code, keyMap[event.code]);
        });
        view.addEventListener("keyup", event => release(event.code));
        // Mouse events expose each change in a left/right chord, even on one pointer.
        world.addEventListener("mousedown", event => {
            if (!enabled() || (event.button !== 0 && event.button !== 2)) return;
            if (event.sourceCapabilities && event.sourceCapabilities.firesTouchEvents) return;
            event.preventDefault();
            focusArena();
            press("mouse-" + event.button, event.button === 0 ? "punch" : "wave");
        });
        world.addEventListener("contextmenu", event => event.preventDefault());
        view.addEventListener("mouseup", event => release("mouse-" + event.button));
        view.addEventListener("mousemove", event => {
            if (!(event.buttons & 1)) release("mouse-0");
            if (!(event.buttons & 2)) release("mouse-2");
        });

        buttons.forEach(button => {
            button.addEventListener("pointerdown", event => {
                if (event.button !== 0 || !enabled()) return;
                event.preventDefault();
                button.setPointerCapture(event.pointerId);
                press(event.pointerId, button.dataset.key);
            });
            for (const type of ["pointerup", "pointercancel", "lostpointercapture"]) {
                button.addEventListener(type, event => release(event.pointerId));
            }
            // A keyboard or assistive-technology click has no pointer events.
            button.addEventListener("click", event => {
                if (event.detail === 0) {
                    press(button, button.dataset.key);
                    view.requestAnimationFrame(() => release(button));
                }
            });
        });
        return { read, clear };
    }
    if (typeof module !== "undefined" && module.exports) module.exports = bindFightControls;
    if (typeof window !== "undefined") window.bindFightControls = bindFightControls;
})();
