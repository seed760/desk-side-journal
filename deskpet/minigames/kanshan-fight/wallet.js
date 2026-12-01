(function () {
    "use strict";
    const prefix = "kanshan-fight.v1.wins.";
    const coinValue = 50;

    // Each tournament owns one three-bit scorecard. Two windows never overwrite
    // each other's balance, and receiving the same round result twice is harmless.
    class Wallet {
        constructor(storage, matchId) {
            this.storage = storage;
            this.owned = new Map();
            this.pending = new Set();
            this.otherBalance = 0;
            this.saved = true;
            this.startMatch(matchId);
        }

        startMatch(matchId) {
            this.key = prefix + matchId;
            if (!this.owned.has(this.key)) this.owned.set(this.key, 0);
            this.refresh();
        }

        get balance() {
            let total = this.otherBalance;
            for (const mask of this.owned.values()) total += this.value(mask);
            return total;
        }

        refresh() {
            try {
                let total = 0;
                for (let i = 0; i < this.storage.length; i++) {
                    const key = this.storage.key(i);
                    if (!key || !key.startsWith(prefix)) continue;
                    const mask = this.mask(this.storage.getItem(key));
                    if (this.owned.has(key)) this.owned.set(key, this.owned.get(key) | mask);
                    else total += this.value(mask);
                }
                this.otherBalance = total;
                this.flush();
            } catch (_) {
                this.saved = false;
            }
            return this.balance;
        }

        mask(raw) {
            return /^[0-7]$/.test(String(raw)) ? Number(raw) : 0;
        }

        value(raw) {
            const mask = this.mask(raw);
            return ((mask & 1) + ((mask >> 1) & 1) + ((mask >> 2) & 1)) * coinValue;
        }

        record(round, outcome) {
            if (outcome !== "win" || !Number.isInteger(round) || round < 1 || round > 3) return;
            const bit = 1 << (round - 1);
            this.owned.set(this.key, this.owned.get(this.key) | bit);
            this.pending.add(this.key);
            this.flush();
        }

        flush() {
            try {
                for (const key of this.pending) {
                    this.storage.setItem(key, String(this.owned.get(key)));
                    this.pending.delete(key);
                }
                this.saved = true;
            } catch (_) {
                this.saved = false;
            }
        }
    }

    if (typeof module !== "undefined" && module.exports) module.exports = Wallet;
    if (typeof window !== "undefined") window.FightWallet = Wallet;
})();
