const assert = require("node:assert/strict");
const Wallet = require("./wallet.js");

class Store extends Map {
    get length() { return this.size; }
    key(index) { return Array.from(this.keys())[index]; }
    getItem(key) { return this.get(key) ?? null; }
    setItem(key, value) { this.set(key, value); }
}
const store = new Store([["unrelated", "7"], ["kanshan-fight.v1.wins.junk", "-1"]]);
const first = new Wallet(store, "match-1");
const second = new Wallet(store, "match-2");
first.record(1, "win");
first.record(1, "win");
first.record(2, "loss");
first.record(3, "draw");
first.record(4, "win");
assert.equal(first.balance, 50);
second.record(3, "win");
assert.equal(first.refresh(), 100);
assert.equal(second.refresh(), 100);
first.record(2, "win");
first.record(3, "win");
const reload = new Wallet(store, "match-1");
reload.record(1, "win");
assert.equal(reload.balance, 200);
assert.equal(new Wallet(store, "new").balance, 200);

const disabled = new Wallet(null, "private");
disabled.record(1, "win");
disabled.record(1, "win");
assert.equal(disabled.balance, 50);
assert.equal(disabled.saved, false);
const full = new Store(store);
const limited = new Wallet(full, "limited");
full.setItem = () => { throw Error("quota"); };
limited.record(3, "win");
assert.equal(limited.saved, false);
assert.equal(limited.refresh(), 250);
delete full.setItem;
limited.record(3, "win");
assert.equal(limited.saved, true);
assert.equal(limited.refresh(), 250);
console.log("Kanshan Fight wallet passed");
