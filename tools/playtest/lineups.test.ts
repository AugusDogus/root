import { afterAll, expect } from "bun:test";
import { spawn } from "node:child_process";
import { existsSync } from "node:fs";
import { resolve } from "node:path";
import { createInterface } from "node:readline";
import { gen, property } from "@anomaly/tear/pbt";
import { propTest } from "@anomaly/tear/pbt/bun";
import { Schema } from "effect";

const root = resolve(import.meta.dir, "../..");
const dll = resolve(root, "tools/steam-protocol-tests/bin/Debug/net10.0/SteamProtocolTests.dll");
if (!existsSync(dll)) throw new Error("Build tools/steam-protocol-tests before checking lineups.");
const sdk = resolve(root, ".lab/sdk/dotnet");
const planner = spawn(existsSync(sdk) ? sdk : "dotnet", [dll, "--lineup-samples"], {
  stdio: ["pipe", "pipe", "inherit"],
  env: { ...process.env, DOTNET_SYSTEM_GLOBALIZATION_INVARIANT: "1" },
});
const exit = new Promise((done) => planner.once("exit", done));
const answers = createInterface({ input: planner.stdout })[Symbol.asyncIterator]();
afterAll(async () => {
  planner.stdin.end();
  expect(await exit).toBe(0);
});

const Lineup = Schema.NullOr(Schema.Struct({ Factions: Schema.Array(Schema.Int), Reach: Schema.NullOr(Schema.Int) }));
const read = Schema.decodeUnknownSync(
  Schema.fromJsonString(Schema.Struct({ first: Lineup, next: Lineup })),
);

// Independent reference search. Enumerate seat assignments first and ask
// whether the unassigned seats admit at least one legal completion.
const reach = new Map([[0, 10], [1, 7], [2, 3], [3, 5], [5, 2], [6, 2], [7, 5], [8, 8], [9, 3], [14, 9], [15, 8]]);
const regular = Array.from(reach.keys());
type Seat = number | "guest" | readonly number[];
const ids = ([first, ...rest]: readonly number[]) => gen.constantFrom(first ?? 0, ...rest);
const mask = gen.uniqueArray(ids(regular), { maxLength: 4 });
const choice = gen.oneOf(gen.constantFrom("guest"), ids([...regular, 10]), mask, mask);
const seat = Schema.Union([Schema.Int, Schema.Literal("guest"), Schema.Array(Schema.Int)]);
const seatsOf = Schema.decodeUnknownSync(Schema.Array(seat));
const total = (picks: readonly number[]) => picks.reduce((sum, id) => sum + (reach.get(id) ?? 0), 0);
const key = (picks: readonly number[]) => picks.join(",");
const setKey = (picks: readonly number[]) => key(picks.toSorted((a, b) => a - b));

function legal(seats: readonly Seat[]) {
  const results = new Map<string, string>();
  const taken = new Set<number>();
  function complete(start: number): boolean {
    if (taken.size === 6) return taken.has(10) || total([...taken]) >= 28;
    for (const [i, id] of regular.entries()) {
      if (i < start || taken.has(id) || (id === 0 && taken.has(10)) || (id === 5 && !taken.has(3))) continue;
      taken.add(id);
      const possible = complete(i + 1);
      taken.delete(id);
      if (possible) return true;
    }
    return false;
  }
  function deal(table: number[]) {
    const s = seats[table.length];
    if (s === undefined) {
      if (taken.has(5) && !taken.has(3)) return;
      if (complete(0)) results.set(key(table), setKey(table));
      return;
    }
    if (s === "guest") return deal([...table, 4]);
    for (const id of typeof s === "number" ? [s] : s) {
      if (taken.has(id) || (id === 10 && taken.has(0)) || (id === 0 && taken.has(10))) continue;
      taken.add(id);
      deal([...table, id]);
      taken.delete(id);
    }
  }
  deal([]);
  return results;
}

propTest(
  "native planner preserves guest choice, restrictions, reach and the best possible shuffle",
  { maxRuns: 400, timeout: 30_000 },
  property(gen.array(choice, { minLength: 6, maxLength: 6 }), gen.int({ min: 0, max: 1000000 }), async (raw, seed) => {
    const seats = seatsOf(raw);
    const valid = legal(seats);
    planner.stdin.write(JSON.stringify({ seats, seed }) + "\n");
    const line = await answers.next();
    if (line.done) throw new Error("Planner stopped before answering the sample.");
    const { first, next } = read(line.value);
    if (!first || !next) {
      expect(first).toBeNull();
      expect(next).toBeNull();
      expect(valid.size).toBe(0);
      return;
    }
    for (const row of [first, next]) {
      expect(valid.has(key(row.Factions))).toBe(true);
      expect(row.Reach).toBe(row.Factions.some((id) => id === 4 || id === 10) ? null : total(row.Factions));
    }
    if (new Set(valid.values()).size > 1) expect(setKey(next.Factions)).not.toBe(setKey(first.Factions));
    if (valid.size > 1) expect(key(next.Factions)).not.toBe(key(first.Factions));
  }),
);
