import { Schema } from "effect";

export const Scenes = Schema.Literals(["home", "setup", "lineup", "history", "board"]);
export const Seats = Schema.Literals([1, 2, 3, 4, 5, 6]);
export const Sizes = Schema.Literals(["1280x800", "1280x720", "1024x768", "1920x810", "1920x1080"]);
export const Action = Schema.String.check(Schema.isMinLength(1), Schema.isMaxLength(64));

export type Request =
  | { op: "open"; scene: typeof Scenes.Type; humans: typeof Seats.Type }
  | { op: "press"; name: string }
  | { op: "resize"; width: number; height: number }
  | { op: "profile" }
  | { op: "inspect" };

const Target = Schema.Struct({
  name: Action,
  x: Schema.optionalKey(Schema.Finite),
  y: Schema.optionalKey(Schema.Finite),
  width: Schema.optionalKey(Schema.Finite),
  height: Schema.optionalKey(Schema.Finite),
});

export const Inspection = Schema.Struct({
  screen: Schema.String,
  frame: Schema.Int,
  width: Schema.Int,
  height: Schema.Int,
  actions: Schema.Array(Target),
  seats: Schema.Array(Schema.Struct({ controller: Schema.String, faction: Schema.NullOr(Schema.Int) })),
  lineup: Schema.Array(Schema.String),
  findings: Schema.Array(Schema.String),
  screenshot: Schema.String,
  profile: Schema.NullOr(Schema.JsonObject),
  board: Schema.optionalKey(Schema.Struct({
    players: Schema.Int,
    sheet: Schema.NullOr(Schema.Int),
    history: Schema.Array(Schema.Struct({ expanded: Schema.Boolean, events: Schema.NullOr(Schema.Int), rows: Schema.Int })),
    chat: Schema.Boolean,
  })),
});

export const readReply = Schema.decodeUnknownSync(Schema.fromJsonString(Schema.Union([
  Schema.Struct({ ok: Schema.Literal(true), state: Inspection }),
  Schema.Struct({ ok: Schema.Literal(false), message: Schema.String }),
])));

export function resize(size: typeof Sizes.Type): Request {
  const [width, height] = size.split("x").map(Number);
  if (width === undefined || height === undefined) throw new RangeError("Invalid studio dimensions.");
  return { op: "resize", width, height };
}
