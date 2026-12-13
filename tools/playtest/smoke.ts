import { strict as assert } from "node:assert";
import { spawn } from "node:child_process";
import { createInterface } from "node:readline";
import { resolve } from "node:path";
import { Schema } from "effect";
import { Inspection } from "./protocol.ts";

const app = spawn(process.execPath, [resolve(import.meta.dir, "studio.ts")], {
  stdio: ["pipe", "pipe", "inherit"],
});
const lines = createInterface({ input: app.stdout })[Symbol.asyncIterator]();
const exit = new Promise((done) => app.once("exit", done));
const deadline = setTimeout(() => app.kill(), process.argv.includes("--board") ? 720_000 : 360_000);
const decode = Schema.decodeUnknownSync(Schema.fromJsonString(Schema.Struct({
  id: Schema.optionalKey(Schema.Int),
  result: Schema.optionalKey(Schema.JsonObject),
  error: Schema.optionalKey(Schema.JsonObject),
})));

let id = 0;
async function rpc(method: string, params: Schema.JsonObject) {
  app.stdin.write(JSON.stringify({ jsonrpc: "2.0", id: ++id, method, params }) + "\n");
  for (;;) {
    const line = await lines.next();
    assert.equal(line.done, false, "Server stopped while handling " + method);
    const reply = decode(line.value);
    if (reply.id === undefined) continue;
    assert.equal(reply.id, id);
    assert.ok(reply.result, JSON.stringify(reply.error));
    return reply.result;
  }
}

async function call(name: string, args: Schema.JsonObject = {}) {
  const reply = await rpc("tools/call", { name, arguments: args });
  assert.ok(!reply["isError"], JSON.stringify(reply["content"]));
  const result = Schema.decodeUnknownSync(Inspection)(reply["structuredContent"]);
  assert.deepEqual(result.findings, []);
  assert.ok(await Bun.file(result.screenshot).exists(), "Missing native capture");
  console.log(name, result.screen, result.frame, result.screenshot);
  return result;
}

async function checkSetup() {
  const setup = await call("open_lab", { scene: "setup", humans: 4 });
  assert.equal(setup.screen, "setup");
  assert.deepEqual(setup.seats.map(({ controller }) => controller), ["Human", "Human", "Human", "Human", "CPU", "CPU"]);
  const forbidden = await rpc("tools/call", { name: "press_control", arguments: { name: "Get updates" } });
  assert.equal(forbidden["isError"], true);
  const preview = await call("press_control", { name: "Lineup" });
  assert.equal(preview.lineup.filter((name) => name === "Friend chooses").length, 3);
  const small = await call("resize_lab", { size: "1024x768" });
  assert.deepEqual([small.width, small.height], [1024, 768]);
  const full = await call("press_control", { name: "Fill open seats with AI" });
  assert.equal(new Set(full.lineup).size, 6);
  await call("press_control", { name: "Keep 6" });
  const rerolled = await call("press_control", { name: "Shuffle" });
  assert.equal(rerolled.lineup[5], full.lineup[5]);
  assert.notDeepEqual(rerolled.lineup, full.lineup);
  await call("press_control", { name: "Cancel" });
  const restored = await call("inspect_lab");
  assert.deepEqual(restored.seats, setup.seats);
  const measurement = await call("profile_lab");
  const metrics = Schema.decodeUnknownSync(Schema.Struct({
    session: Schema.Struct({ medianMs: Schema.Finite, p95Ms: Schema.Finite }),
  }))(measurement.profile?.["sections"]);
  console.log("strobe:metric setup.median=" + Math.round(metrics.session.medianMs * 1000));
  console.log("strobe:metric setup.p95=" + Math.round(metrics.session.p95Ms * 1000));
}

async function checkBoard(scene: "board" | "history") {
  const playing = await call("open_lab", { scene });
  assert.equal(playing.screen, "playing");
  assert.equal(playing.board?.players, 6);
  const history = await call("press_control", { name: "History" });
  assert.ok(history.board?.history.some((log) => log.expanded));
  const chat = await call("press_control", { name: "Chat" });
  assert.equal(chat.board?.chat, true);
  assert.ok(chat.board?.history.every((log) => !log.expanded));
  await call("press_control", { name: "Close chat" });
  const table = await call("press_control", { name: "Match" });
  assert.equal(table.screen, "match");
  assert.equal(table.actions.filter((row) => row.name.startsWith("Inspect ")).length, 6);
  const sheet = await call("press_control", { name: "Inspect 6" });
  assert.equal(typeof sheet.board?.sheet, "number");
  const returned = await call("press_control", { name: "Close sheet" });
  assert.equal(returned.board?.sheet, null);
  assert.ok(returned.actions.some((row) => row.name === "Match"));
}

try {
  const init = await rpc("initialize", {
    protocolVersion: "2025-11-25", capabilities: {}, clientInfo: { name: "studio-smoke", version: "1" },
  });
  assert.equal(init["protocolVersion"], "2025-11-25");
  app.stdin.write('{"jsonrpc":"2.0","method":"notifications/initialized"}\n');
  const listed = await rpc("tools/list", {});
  const tools = Schema.decodeUnknownSync(Schema.Array(Schema.Struct({ name: Schema.String })))(listed["tools"]);
  assert.equal(tools.length, 6);
  const closed = await rpc("tools/call", { name: "inspect_lab", arguments: {} });
  assert.equal(closed["isError"], true);
  const illegal = await rpc("tools/call", { name: "open_lab", arguments: { scene: "board", humans: 3 } });
  assert.equal(illegal["isError"], true);
  if (process.argv.includes("--history")) await checkBoard("history");
  else if (process.argv.includes("--board")) await checkBoard("board");
  else await checkSetup();
  if (process.argv.includes("--disconnect")) {
    app.stdin.end();
  } else {
    const stopped = await rpc("tools/call", { name: "close_lab", arguments: {} });
    assert.deepEqual(stopped["structuredContent"], { closed: true });
  }
} finally {
  if (!app.stdin.writableEnded) app.stdin.end();
  const code = await exit;
  clearTimeout(deadline);
  assert.equal(code, 0);
}
console.log("Native MCP lifecycle passed.");
