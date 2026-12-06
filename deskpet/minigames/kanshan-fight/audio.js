(function () {
    "use strict";

    // Actual playback levels at the slider midpoint, highest combat priority first.
    const MIDPOINT_LEVELS = { break: 30, hit: 80, block: 24, wave: 9, swing: 95 };
    const VOLUME_KEY = "kanshan-fight.volumes.v2";
    const LEGACY_VOLUME_KEY = "kanshan-fight.volumes.v1";
    const PRIORITY = Object.keys(MIDPOINT_LEVELS);
    const VOICE_LIMIT = 3;
    const REPEAT_MS = 55;

    function readMix(storage, key) {
        try {
            const mix = JSON.parse(storage?.getItem(key) ?? "null");
            if (mix && typeof mix === "object" && !Array.isArray(mix)) return mix;
        } catch (_) { }
        return null;
    }

    class FightAudio {
        constructor(storage = null) {
            this.enabled = true;
            this.unlocked = false;
            this.storage = storage;
            // Store actual levels so an old mix can keep its exact sound even
            // when a percentage falls between two steps on the new slider.
            this.volumes = { ...MIDPOINT_LEVELS };
            const saved = readMix(storage, VOLUME_KEY) ?? readMix(storage, LEGACY_VOLUME_KEY);
            for (const name of PRIORITY) {
                const level = saved?.[name];
                if (Number.isFinite(level) && level >= 0 && level <= 100) this.volumes[name] = level;
            }
            this.samples = new Map();
            this.active = new Map();
            this.lastPlayed = new Map();
            this.tones = new Set();
            this.context = null;
            if (typeof globalThis.Audio !== "function") return;
            for (const name of PRIORITY) {
                const sample = new Audio("assets/audio/" + name + ".wav");
                sample.preload = "auto";
                sample.volume = this.volumes[name] / 100;
                sample.onended = () => {
                    if (sample.ended) this.active.delete(name);
                };
                sample.onerror = () => this.active.delete(name);
                this.samples.set(name, sample);
            }
        }

        volumePercent(name) {
            const level = this.levelPercent(name);
            if (level === undefined) return undefined;
            const middle = MIDPOINT_LEVELS[name];
            return Math.round(level <= middle ? 50 * level / middle : 50 + 50 * (level - middle) / (100 - middle));
        }

        levelPercent(name) {
            return PRIORITY.includes(name) ? this.volumes[name] : undefined;
        }

        setVolumePercent(name, percent) {
            if (!PRIORITY.includes(name) || !Number.isFinite(percent)) return;
            const position = Math.max(0, Math.min(100, Math.round(percent)));
            const middle = MIDPOINT_LEVELS[name];
            const level = position <= 50 ? middle * position / 50 : (50 * middle + (100 - middle) * (position - 50)) / 50;
            this.volumes[name] = level;
            const sample = this.samples.get(name);
            if (!sample) return;
            sample.volume = level / 100;
            if (level === 0 && this.active.has(name)) {
                sample.pause();
                this.active.delete(name);
            }
        }

        saveVolumes() {
            if (!this.storage) return false;
            try {
                this.storage.setItem(VOLUME_KEY, JSON.stringify(this.volumes));
                return true;
            } catch (_) { return false; }
        }

        preview(name) {
            if (!this.enabled || !this.samples.has(name)) return;
            this.stop();
            if (this.volumes[name] === 0) return;
            this.unlock();
            this.playSample(name);
        }

        unlock() {
            if (!this.enabled) return;
            this.unlocked = true;
            // HTML media elements can play local files directly. Only the
            // interface chimes require a Web Audio context.
            try {
                if (!this.context && globalThis.AudioContext) this.context = new AudioContext();
                if (this.context && this.context.state === "suspended") this.context.resume().catch(() => {});
            } catch (_) { }
        }

        playEvents(events) {
            if (!this.enabled || !this.unlocked || !events.length) return;
            const sounds = new Set(events.map(event =>
                event.type === "stagger" || (event.type === "block" && event.count === 2) ? "break" : event.type));
            const name = PRIORITY.find(candidate => sounds.has(candidate) && this.volumes[candidate] > 0);
            const sample = this.samples.get(name);
            if (!sample || sample.error || sample.readyState < 2) return;
            const now = performance.now();
            if (now - (this.lastPlayed.get(name) ?? -Infinity) < REPEAT_MS) return;

            if (!this.active.has(name) && this.active.size >= VOICE_LIMIT) {
                const weakest = PRIORITY.findLast(candidate => this.active.has(candidate));
                if (PRIORITY.indexOf(name) > PRIORITY.indexOf(weakest)) return;
                this.samples.get(weakest).pause();
                this.active.delete(weakest);
            }
            this.lastPlayed.set(name, now);
            this.playSample(name);
        }

        playSample(name) {
            const sample = this.samples.get(name);
            try {
                sample.currentTime = 0;
                const playing = sample.play();
                this.active.set(name, playing);
                if (playing) playing.catch(() => {
                    // An old, cancelled play() may reject after a new hit.
                    if (this.active.get(name) === playing) this.active.delete(name);
                });
            } catch (_) {
                this.active.delete(name);
            }
        }

        tone(from, to, length, type = "sine", delay = 0) {
            const audio = this.context;
            if (!this.enabled || !audio || audio.state !== "running") return;
            const start = audio.currentTime + delay;
            const osc = audio.createOscillator(), gain = audio.createGain();
            osc.type = type;
            osc.frequency.setValueAtTime(from, start);
            osc.frequency.exponentialRampToValueAtTime(to, start + length);
            gain.gain.setValueAtTime(.0001, start);
            gain.gain.exponentialRampToValueAtTime(.055, start + .008);
            gain.gain.exponentialRampToValueAtTime(.0001, start + length);
            osc.connect(gain); gain.connect(audio.destination);
            this.tones.add(osc);
            osc.onended = () => {
                this.tones.delete(osc);
                osc.disconnect(); gain.disconnect();
            };
            osc.start(start); osc.stop(start + length + .01);
        }

        stop() {
            for (const name of this.active.keys()) this.samples.get(name).pause();
            this.active.clear();
            this.lastPlayed.clear();
            for (const osc of this.tones) {
                osc.disconnect();
                osc.stop();
            }
            this.tones.clear();
        }

        setEnabled(enabled) {
            this.enabled = enabled;
            if (!enabled) this.stop();
        }
    }

    if (typeof module !== "undefined" && module.exports) module.exports = { FightAudio };
    if (typeof window !== "undefined") window.FightAudio = FightAudio;
})();
