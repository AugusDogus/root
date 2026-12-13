import { bench, cli } from "@hona/strobe";

// A cold Proton and Unity start can exceed the default minute on software rendering.
export default bench({
  targets: { studio: cli("bun tools/playtest/smoke.ts", { env: { ROOT_TEST_BENCH_CPU: "single" } }) },
  cases: {
    "native setup and lineup": {
      timeout: 420_000,
      primary: "run.duration",
      metrics: ["cpu.work", "memory.peak", "metric.setup.median", "metric.setup.p95"],
      run: (ctx) => ctx.exec(),
    },
  },
});
