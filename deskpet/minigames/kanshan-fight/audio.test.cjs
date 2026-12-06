const { test } = require("node:test");
const assert = require("node:assert/strict");
const fs = require("node:fs");
const path = require("node:path");
const { FightAudio } = require("./audio.js");

const cues = ["swing", "hit", "block", "break", "wave"];
const legacyKey = "kanshan-fight.volumes.v1";
const mixKey = "kanshan-fight.volumes.v2";

function checkGains(voices, expected) {
    cues.forEach((cue, index) => {
        const actual = voices.find(voice => voice.cue === cue).volume;
        assert.ok(Math.abs(actual - expected[index]) < 1e-8, cue + " expected " + expected[index] + ", got " + actual);
    });
}

function memoryStorage() {
    const data = new Map();
    return { getItem: key => data.get(key) ?? null, setItem: (key, value) => data.set(key, value) };
}

function replaceGlobal(t, key, value) {
    const previous = Object.getOwnPropertyDescriptor(globalThis, key);
    Object.defineProperty(globalThis, key, { configurable: true, value });
    t.after(() => {
        if (previous) Object.defineProperty(globalThis, key, previous);
        else delete globalThis[key];
    });
}

function setup(t, storage) {
    let now = 1000;
    const voices = [], plays = [];
    class FakeAudio {
        constructor(src) {
            Object.assign(this, { src, readyState: 4, paused: true, ended: false, currentTime: 0 });
            voices.push(this);
        }
        get cue() { return path.basename(this.src, ".wav"); }
        play() {
            if (this.rejectPlay) return Promise.reject(new Error("media playback blocked"));
            this.paused = false;
            this.ended = false;
            plays.push(this.cue);
            return Promise.resolve();
        }
        pause() { this.paused = true; }
    }
    replaceGlobal(t, "Audio", FakeAudio);
    t.mock.method(performance, "now", () => now);
    const sound = new FightAudio(storage);
    return {
        sound, voices, plays,
        voice: cue => voices.find(voice => voice.cue === cue),
        active: () => voices.filter(voice => !voice.paused && !voice.ended).map(voice => voice.cue).sort(),
        advance(ms) { now += ms; },
        send(...types) { sound.playEvents(types.map(type => ({ type }))); }
    };
}

test("five centered sliders play the chosen mix and cover silence through full volume", t => {
    const h = setup(t);
    assert.deepEqual(cues.map(cue => h.sound.volumePercent(cue)), [50, 50, 50, 50, 50]);
    checkGains(h.voices, [.95, .80, .24, .30, .09]);
    for (const [position, expected] of [
        [0, [0, 0, 0, 0, 0]],
        [25, [.475, .40, .12, .15, .045]],
        [50, [.95, .80, .24, .30, .09]],
        [75, [.975, .90, .62, .65, .545]],
        [100, [1, 1, 1, 1, 1]]
    ]) {
        cues.forEach(cue => h.sound.setVolumePercent(cue, position));
        checkGains(h.voices, expected);
        assert.deepEqual(cues.map(cue => h.sound.levelPercent(cue)), expected.map(gain => Math.round(gain * 10000) / 100));
    }
});

test("each action has an independent live gain and the whole mix can be saved as the next default", t => {
    const storage = memoryStorage();
    const h = setup(t, storage);
    const levels = [100, 82, 0, 17, 65];
    const gains = [1, .928, 0, .102, .363];
    cues.forEach((cue, i) => h.sound.setVolumePercent(cue, levels[i]));
    checkGains(h.voices, gains);
    assert.equal(storage.getItem(mixKey), null);
    assert.equal(h.sound.saveVolumes(), true);
    assert.ok(storage.getItem(mixKey));
    h.sound.setVolumePercent("swing", 3);
    const reopened = new FightAudio(storage);
    assert.deepEqual(cues.map(cue => reopened.volumePercent(cue)), levels);
    checkGains(h.voices.slice(5), gains);
});

test("legacy absolute volumes keep the original sound when loading, saving and reopening", t => {
    const storage = memoryStorage();
    storage.setItem(legacyKey, JSON.stringify({ swing: 95, hit: 80, block: 24, break: 30, wave: 9 }));
    const h = setup(t, storage);
    assert.deepEqual(cues.map(cue => h.sound.volumePercent(cue)), [50, 50, 50, 50, 50]);
    checkGains(h.voices, [.95, .80, .24, .30, .09]);

    storage.setItem(legacyKey, JSON.stringify({ swing: 34, hit: 50, block: 0, break: 30, wave: 19 }));
    const personal = new FightAudio(storage);
    assert.deepEqual(cues.map(cue => personal.volumePercent(cue)), [18, 31, 0, 50, 55]);
    assert.deepEqual(cues.map(cue => personal.levelPercent(cue)), [34, 50, 0, 30, 19]);
    checkGains(h.voices.slice(5), [.34, .50, 0, .30, .19]);
    personal.setVolumePercent("hit", 75);
    assert.equal(personal.saveVolumes(), true);
    assert.deepEqual(JSON.parse(storage.getItem(mixKey)), { swing: 34, hit: 90, block: 0, break: 30, wave: 19 });
    const reopened = new FightAudio(storage);
    assert.deepEqual(cues.map(cue => reopened.volumePercent(cue)), [18, 75, 0, 50, 55]);
    checkGains(h.voices.slice(10), [.34, .90, 0, .30, .19]);
});

test("an unreadable new mix falls back to v1 while a damaged field in v2 uses its calibrated default", t => {
    const storage = memoryStorage();
    storage.setItem(legacyKey, JSON.stringify({ swing: 34, hit: 50, block: 0, break: 30, wave: 19 }));
    storage.setItem(mixKey, "{");
    const h = setup(t, storage);
    checkGains(h.voices, [.34, .50, 0, .30, .19]);
    storage.setItem(mixKey, JSON.stringify({ swing: 100, hit: 101, block: 23.04, break: -1, wave: "40" }));
    const reopened = new FightAudio(storage);
    checkGains(h.voices.slice(5), [1, .80, .2304, .30, .09]);
    assert.deepEqual(cues.map(cue => reopened.volumePercent(cue)), [100, 50, 48, 50, 50]);
});

test("corrupt values and unavailable storage leave the mixer usable", t => {
    let record = "{";
    const storage = {
        getItem(key) { return key === legacyKey ? record : null; },
        setItem() { throw new Error("storage full"); }
    };
    const h = setup(t, storage);
    assert.equal(h.sound.volumePercent("swing"), 50);
    record = JSON.stringify({ swing: -5, hit: 101, block: 0, break: "40", wave: 80 });
    const partial = new FightAudio(storage);
    assert.deepEqual(cues.map(cue => partial.volumePercent(cue)), [50, 50, 0, 50, 89]);
    partial.setVolumePercent("hit", NaN);
    assert.equal(partial.volumePercent("hit"), 50);
    partial.setVolumePercent("wave", 72.4);
    partial.setVolumePercent("hit", 150);
    partial.setVolumePercent("swing", -12);
    assert.deepEqual(cues.map(cue => partial.volumePercent(cue)), [0, 100, 0, 50, 72]);
    assert.equal(partial.saveVolumes(), false);
    assert.equal(partial.volumePercent("hit"), 100);
    assert.equal(new FightAudio().saveVolumes(), false);
    const blocked = new FightAudio({ getItem() { throw new Error("storage blocked"); } });
    assert.equal(blocked.volumePercent("wave"), 50);
});

test("preview repeats the chosen combat sample at its current gain and respects mute", t => {
    const h = setup(t);
    h.sound.setVolumePercent("hit", 75);
    h.sound.preview("hit");
    assert.equal(h.voice("hit").volume, .90);
    h.voice("hit").currentTime = .1;
    h.sound.preview("hit");
    assert.equal(h.voice("hit").currentTime, 0);
    h.sound.preview("swing");
    assert.deepEqual(h.plays, ["hit", "hit", "swing"]);
    assert.deepEqual(h.active(), ["swing"]);
    h.sound.setEnabled(false);
    h.sound.preview("wave");
    assert.deepEqual(h.active(), []);
    assert.equal(h.plays.length, 3);
    h.sound.setEnabled(true);
    h.send("hit");
    assert.deepEqual(h.active(), ["hit"]);
    assert.equal(h.voice("hit").volume, .90);
});

test("zero volume stops a voice, frees its slot and lets audible events win priority", t => {
    const h = setup(t);
    h.sound.unlock();
    h.send("block");
    h.send("hit");
    h.send("stagger");
    h.sound.setVolumePercent("hit", 0);
    assert.deepEqual(h.active(), ["block", "break"]);
    h.send("hit", "wave");
    assert.deepEqual(h.active(), ["block", "break", "wave"]);
    h.sound.preview("hit");
    assert.deepEqual(h.active(), []);
    assert.deepEqual(h.plays, ["block", "hit", "break", "wave"]);
});

test("sound requires a gesture and muting cuts off combat playback immediately", t => {
    const h = setup(t);
    assert.deepEqual(h.voices.map(v => v.src).sort(), cues.map(cue => "assets/audio/" + cue + ".wav").sort());
    assert.ok(h.voices.every(v => v.preload === "auto"));
    h.send("swing");
    assert.deepEqual(h.plays, []);
    h.sound.unlock();
    h.send("swing");
    assert.deepEqual(h.active(), ["swing"]);
    h.sound.setEnabled(false);
    assert.deepEqual(h.active(), []);
    h.advance(100);
    h.sound.unlock();
    h.send("hit");
    assert.deepEqual(h.plays, ["swing"]);
    h.sound.setEnabled(true);
    h.sound.unlock();
    h.send("block");
    assert.deepEqual(h.active(), ["block"]);
});

test("a resolved contact is heard once even when attack and guard events share a frame", t => {
    const h = setup(t);
    h.sound.unlock();
    for (const [events, expected] of [
        [["swing", "block"], "block"],
        [["hit", "wave"], "hit"],
        [["roundEnd"], undefined]
    ]) {
        h.sound.stop();
        h.plays.length = 0;
        h.send(...events);
        assert.deepEqual(h.plays, expected ? [expected] : []);
    }
    const contact = { target: "player", owner: "cpu", kind: "punch", lane: "high" };
    h.sound.playEvents([{ ...contact, type: "block", count: 2 }, { ...contact, type: "stagger", duration: 1.5 }]);
    assert.deepEqual(h.plays, ["break"]);
});

test("rapid repeats reuse voices and a guard break can displace a quieter cue", t => {
    const h = setup(t);
    h.sound.unlock();
    h.send("swing");
    h.advance(54);
    h.send("swing");
    assert.deepEqual(h.plays, ["swing"]);
    h.advance(1);
    h.send("swing");
    assert.deepEqual(h.plays, ["swing", "swing"]);
    assert.deepEqual(h.active(), ["swing"]);
    for (const cue of ["wave", "block", "stagger"]) {
        h.advance(100);
        h.send(cue);
    }
    assert.deepEqual(h.active(), ["block", "break", "wave"]);
    h.advance(100);
    h.send("swing");
    assert.deepEqual(h.active(), ["block", "break", "wave"]);
    h.voice("block").ended = true;
    h.voice("block").onended();
    h.send("swing");
    assert.deepEqual(h.active(), ["break", "swing", "wave"]);
    h.sound.stop();
    h.send("swing");
    assert.deepEqual(h.active(), ["swing"], "stop should clear the last swing's cooldown");
});

test("an unavailable sample or rejected play never blocks later combat cues", async t => {
    const h = setup(t);
    h.sound.unlock();
    h.voice("wave").readyState = 0;
    h.send("wave");
    assert.deepEqual(h.plays, []);
    h.voice("block").rejectPlay = true;
    h.advance(100);
    h.send("block");
    await new Promise(resolve => setImmediate(resolve));
    h.advance(100);
    h.send("hit");
    assert.deepEqual(h.active(), ["hit"]);
    h.voice("block").rejectPlay = false;
    h.advance(100);
    h.send("block");
    assert.deepEqual(h.active(), ["block", "hit"]);
});

test("muting also cancels a round-end chime scheduled to start later", t => {
    const h = setup(t);
    const gainParam = { setValueAtTime() {}, exponentialRampToValueAtTime() {} };
    const oscillator = {
        frequency: gainParam,
        connect() {}, disconnect() {},
        start: t.mock.fn(), stop: t.mock.fn()
    };
    class FakeContext {
        state = "running";
        currentTime = 1;
        createGain() { return { gain: gainParam, connect() {}, disconnect() {} }; }
        createOscillator() { return oscillator; }
    }
    replaceGlobal(t, "AudioContext", FakeContext);
    h.sound.unlock();
    h.sound.tone(630, 780, .23, "triangle", .15);
    assert.deepEqual(oscillator.start.mock.calls[0].arguments, [1.15]);
    h.sound.setEnabled(false);
    assert.deepEqual(oscillator.stop.mock.calls.at(-1).arguments, [], "mute must override the future stop time");
    h.sound.tone(300, 400, .1);
    assert.equal(oscillator.start.mock.callCount(), 1);
});

test("all five offline combat cues are distinct PCM clips and each stays below full scale at its midpoint", t => {
    const h = setup(t);
    const payloads = [];
    for (const cue of cues) {
        const wave = fs.readFileSync(path.join(__dirname, "assets", "audio", cue + ".wav"));
        assert.equal(wave.toString("ascii", 0, 4), "RIFF", cue);
        assert.equal(wave.readUInt32LE(4) + 8, wave.length, cue);
        assert.equal(wave.toString("ascii", 8, 12), "WAVE", cue);
        const chunks = new Map();
        for (let at = 12; at + 8 <= wave.length;) {
            const size = wave.readUInt32LE(at + 4), start = at + 8, end = start + size;
            assert.ok(end <= wave.length, cue + " has a truncated RIFF chunk");
            chunks.set(wave.toString("ascii", at, at + 4), wave.subarray(start, end));
            at = end + (size % 2);
        }
        const fmt = chunks.get("fmt "), pcm = chunks.get("data");
        assert.ok(fmt && fmt.length >= 16 && pcm && pcm.length > 0, cue);
        assert.equal(fmt.readUInt16LE(0), 1, cue + " PCM format");
        assert.equal(fmt.readUInt16LE(2), 1, cue + " mono channel");
        assert.equal(fmt.readUInt32LE(4), 44100, cue + " sample rate");
        assert.equal(fmt.readUInt16LE(14), 16, cue + " sample size");
        assert.equal(pcm.length % 2, 0, cue);
        let peak = 0;
        for (let i = 0; i < pcm.length; i += 2) peak = Math.max(peak, Math.abs(pcm.readInt16LE(i)));
        assert.ok(peak > 100, cue + " should contain audible samples");
        assert.ok(h.voice(cue).volume > 0, cue + " needs audible in-game gain");
        assert.ok(peak / 32768 * h.voice(cue).volume < 1, cue + " needs headroom at the midpoint");
        assert.ok(!payloads.some(previous => previous.equals(pcm)), cue + " duplicates another combat sound");
        payloads.push(pcm);
    }
});
