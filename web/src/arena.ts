import { t } from "./i18n";

// Helpers shared by every game: clocks, models, seat colours, pixel art.

export function formatClock(ms: number) {
  const total = Math.max(0, Math.floor(ms / 1000));
  return `${Math.floor(total / 60)}:${String(total % 60).padStart(2, "0")}`;
}

/** Short model label: "anthropic:claude-haiku-5-5" -> "claude-haiku-5-5". */
export function shortModel(model: string) {
  return model === "random" ? t().simulated : model.slice(model.indexOf(":") + 1);
}

/** Avatar color of a seat: players stay easy to tell apart even when they share a model. */
const seatPalette = ["#e0484d", "#f08c2e", "#e8c547", "#4cc36b", "#2ec4a6", "#3a8dde", "#7b6cf0", "#d45ad6"];
export function seatColor(seat: number) {
  return seatPalette[seat % seatPalette.length];
}

// Pixel art generated for AI Arena with PixelLab, served from web/public/pixel.
// Relative to where the app is served: the site's root, or the Twitch extension's folder.
const pixelBase = `${import.meta.env.BASE_URL}pixel/`;
/** Bump when a pixel image is redrawn, so browsers drop the cached copy. */
const pixelVersion = "?v=2";

/** A pixel image of web/public/pixel, by file name without extension. */
export function pixelArt(file: string) {
  return `${pixelBase}${file}.png${pixelVersion}`;
}

/** A small pixel icon of web/public/pixel (icon-<name>.png). */
export function pixelIcon(icon: string) {
  return pixelArt(`icon-${icon}`);
}

// Icon of the AI behind a seat, by provider; OpenRouter models by vendor.
const providerIcons: Record<string, string> = {
  anthropic: "anthropic",
  openai: "openai",
  gemini: "gemini",
  google: "gemini",
  deepseek: "deepseek",
  mistral: "mistral",
  mistralai: "mistral",
  meta: "llama",
  "meta-llama": "llama",
  xai: "xai",
  "x-ai": "xai",
  qwen: "qwen",
  alibaba: "qwen",
};
/**
 * Official logos (Simple Icons, CC0; the brands belong to their owners), in /logos. Providers
 * without one keep their pixel icon.
 */
const providerLogos = new Set(["anthropic", "openai", "gemini", "deepseek", "mistral", "llama", "qwen"]);

export function modelIcon(model: string) {
  if (model === "random") return `${pixelBase}ai-random.png`;
  const colon = model.indexOf(":");
  const provider = model.slice(0, colon).toLowerCase();
  const vendor = provider === "openrouter" ? model.slice(colon + 1).split("/")[0].toLowerCase() : provider;
  const icon = providerIcons[vendor] ?? "unknown";
  return providerLogos.has(icon) ? `${import.meta.env.BASE_URL}logos/${icon}.svg` : `${pixelBase}ai-${icon}.png`;
}

/** Name shown for a model: "openrouter:meta-llama/llama-4" -> "llama-4". */
export function modelLabel(model: string) {
  const short = shortModel(model);
  return short.slice(short.lastIndexOf("/") + 1);
}

/** Display name of each seat: its model, numbered when several seats share it. */
export function seatLabels(seats: { model: string }[]) {
  const labels = seats.map((s) => modelLabel(s.model));
  const total = new Map<string, number>();
  for (const l of labels) total.set(l, (total.get(l) ?? 0) + 1);
  const seen = new Map<string, number>();
  return labels.map((l) => {
    if (total.get(l)! < 2) return l;
    const n = (seen.get(l) ?? 0) + 1;
    seen.set(l, n);
    return `${l} #${n}`;
  });
}

export function modelColor(model: string) {
  let hash = 0;
  for (const c of model) hash = (hash * 31 + c.charCodeAt(0)) | 0;
  return `hsl(${Math.abs(hash) % 360} 55% 52%)`;
}

/**
 * When a live slot starts, in its own time zone (the stream's machine may run on UTC):
 * "aujourd'hui 21:00", "demain 21:00", else the weekday.
 */
export function slotWhen(start: string, timeZone: string) {
  const date = new Date(start);
  // An unknown zone would throw: the clock of the machine is then the best guess.
  let zone: string | undefined = timeZone;
  try {
    new Intl.DateTimeFormat("en", { timeZone });
  } catch {
    zone = undefined;
  }
  const dayOf = (d: Date) => new Intl.DateTimeFormat("en-CA", { timeZone: zone, year: "numeric", month: "2-digit", day: "2-digit" }).format(d);
  const hour = new Intl.DateTimeFormat(t().locale, { timeZone: zone, hour: "2-digit", minute: "2-digit" }).format(date);
  const today = dayOf(new Date());
  const tomorrow = dayOf(new Date(Date.now() + 24 * 3600 * 1000));
  const s = t().stream;
  const which = dayOf(date) === today ? s.today : dayOf(date) === tomorrow ? s.tomorrow : new Intl.DateTimeFormat(t().locale, { timeZone: zone, weekday: "long" }).format(date);
  return `${which} ${hour}`;
}

/** When a match was played, on the visitor's clock: "23 déc. 2026, 11:25". The database's dates are UTC but do not say so. */
export function playedWhen(iso: string) {
  const date = new Date(/(Z|[+-]\d\d:\d\d)$/.test(iso) ? iso : `${iso}Z`);
  return new Intl.DateTimeFormat(t().locale, { dateStyle: "medium", timeStyle: "short" }).format(date);
}
