import { randomUUID } from "node:crypto";
import { once } from "node:events";
import { existsSync } from "node:fs";
import { mkdir, readFile, rm } from "node:fs/promises";
import { connect } from "node:net";
import { join, resolve } from "node:path";
import { createInterface } from "node:readline";
import { setTimeout as delay } from "node:timers/promises";
import { readReply, type Request } from "./protocol.ts";

const root = resolve(import.meta.dir, "../..");

// Smoke tests already run inside the service. The Python worker independently
// verifies cgroup membership, memory limits and desktop reserve at startup.
async function command(name: string) {
  const group = await readFile("/proc/self/cgroup", "utf8");
  const inside = process.env["ROOT_TEST_RUN_DIR"] && group.trim().endsWith("/root-private-test.service");
  const worker = ["python3", "scripts/studio.py", name];
  return inside ? worker : ["python3", "scripts/safe-test.py", ...worker];
}

async function launch(argv: string[], dir: string) {
  await mkdir(dir, { mode: 0o700 });
  try {
    return Bun.spawn(argv, { cwd: root, stdin: "ignore", stdout: "ignore", stderr: "inherit" });
  } catch (error) {
    await rm(dir, { recursive: true, force: true });
    throw error;
  }
}

export async function start() {
  const name = "studio-" + randomUUID().replaceAll("-", "");
  const dir = join(root, ".lab", name);
  const path = join(dir, "control.sock");
  if (!existsSync(join(root, ".lab/native-launcher-build/lab-client"))) {
    throw new Error("Build the isolated lab client before starting the studio.");
  }
  const child = await launch(await command(name), dir);
  const release = async () => {
    const code = await child.exited;
    await rm(dir, { recursive: true, force: true });
    if (code !== 0) throw new Error("The lab worker stopped. Check the private test log and available memory.");
  };
  try {
    const until = Date.now() + 25_000;
    while (!existsSync(path)) {
      if (child.exitCode !== null || Date.now() > until)
        throw new Error("The lab could not start. Check the test service and its log.");
      await delay(80);
    }
    const socket = connect(path);
    await once(socket, "connect");
    socket.setTimeout(600_000, () => socket.destroy());
    const input = createInterface({ input: socket });
    const replies = input[Symbol.asyncIterator]();
    socket.on("close", () => input.close());
    socket.on("error", () => socket.destroy());
    input.on("error", () => socket.destroy());
    return {
      async send(request: Request) {
        if (socket.destroyed) throw new Error("The lab closed. Reopen it to continue.");
        socket.write(JSON.stringify(request) + "\n");
        const line = await replies.next();
        if (line.done) throw new Error("The lab closed before replying. Check the isolated test log.");
        try {
          return readReply(line.value);
        } catch {
          throw new Error("Invalid response from the lab. Check the private test log.");
        }
      },
      async close() {
        if (!socket.destroyed) socket.end('{"op":"close"}\n');
        await release();
      },
    };
  } catch (error) {
    await release();
    throw error;
  }
}

export type Worker = Awaited<ReturnType<typeof start>>;
