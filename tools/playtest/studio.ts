import { BunRuntime, BunStdio } from "@effect/platform-bun";
import { Effect, Layer, Logger, Schema, Semaphore } from "effect";
import { McpProtocol, McpServer, Tool, Toolkit } from "effect/ai";
import { Action, Inspection, resize, Scenes, Seats, Sizes, type Request } from "./protocol.ts";
import { start, type Worker } from "./worker.ts";

const outcome = { success: Inspection, failure: Schema.String };
const tools = Toolkit.make(
  Tool.make("open_lab", {
    description: "Open the isolated Root client. Setup and lineup accept one through six humans. Board starts a private match against five AI players. History requires the paired Vagabonds fixture. Cold starts can take several minutes.",
    parameters: Schema.Struct({ scene: Scenes, humans: Schema.optionalKey(Seats) }),
    ...outcome,
  }),
  Tool.make("inspect_lab", {
    description: "Capture a private PNG, visible controls, six-seat state, board panels and layout findings.",
    ...outcome,
  }),
  Tool.make("press_control", {
    description: "Press an action by its exact name. Only allowlisted, unobstructed controls in the lab can receive input.",
    parameters: Schema.Struct({ name: Action }),
    ...outcome,
  }),
  Tool.make("resize_lab", {
    description: "Resize the isolated game and inspect the settled layout.",
    parameters: Schema.Struct({ size: Sizes }),
    ...outcome,
  }),
  Tool.make("profile_lab", {
    description: "Measure 24 rendered frames in the current scene, with timings and managed allocations per section.",
    ...outcome,
  }),
  Tool.make("close_lab", {
    description: "Stop the private session and wait for its owned game and authority to exit.",
    success: Schema.Struct({ closed: Schema.Boolean }),
    failure: Schema.String,
  }),
);

const attempt = <A>(run: () => Promise<A>) =>
  Effect.tryPromise({ try: run, catch: (error) => error instanceof Error ? error.message : "Studio command failed." });

const handlers = tools.toLayer(Effect.gen(function* () {
  let worker: Worker | undefined;
  const lock = yield* Semaphore.make(1);
  const close = () => attempt(async () => {
    const active = worker;
    worker = undefined;
    await active?.close();
    return { closed: true };
  });
  yield* Effect.addFinalizer(() => close().pipe(Effect.orDie));

  const execute = (request: Request) => lock.withPermits(1)(Effect.gen(function* () {
    if (request.op === "open") {
      if (worker) return yield* Effect.fail("Close the existing lab before opening another.");
      worker = yield* attempt(start);
    }
    const active = worker;
    if (!active) return yield* Effect.fail("Use open_lab before inspecting or changing a screen.");
    const reply = yield* attempt(() => active.send(request)).pipe(
      Effect.tapError(() => close().pipe(Effect.ignore)),
    );
    if (!reply.ok) {
      if (request.op === "open") yield* close();
      return yield* Effect.fail(reply.message);
    }
    return reply.state;
  }));

  return tools.of({
    open_lab: ({ scene, humans }) => {
      if (humans !== undefined && scene !== "setup" && scene !== "lineup")
        return Effect.fail("Human count applies to setup and lineup only.");
      return execute({ op: "open", scene, humans: humans ?? (scene === "board" ? 1 : 6) });
    },
    inspect_lab: () => execute({ op: "inspect" }),
    resize_lab: ({ size }) => execute(resize(size)),
    press_control: ({ name }) => execute({ op: "press", name }),
    profile_lab: () => execute({ op: "profile" }),
    close_lab: () => lock.withPermits(1)(close()),
  });
}));

const server = McpServer.toolkit(tools).pipe(
  Layer.provide(handlers),
  Layer.provide(McpServer.layerStdio({
    name: "root-six-player-lab",
    version: "1.0.0",
    protocols: [McpProtocol.v2025_11_25, McpProtocol.v2025_06_18, McpProtocol.v2025_03_26],
  })),
  Layer.provide(BunStdio.layer),
  Layer.provide(Layer.succeed(Logger.LogToStderr, true)),
);

const disconnected = Effect.callback<void>((resume) => {
  const end = () => resume(Effect.void);
  process.stdin.once("end", end);
  return Effect.sync(() => process.stdin.off("end", end));
});

Layer.launch(server).pipe(Effect.raceFirst(disconnected), BunRuntime.runMain);
