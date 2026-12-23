import { useEffect, useState } from "react";

/** Written by the workflow "Short, YouTube" (scripts/shorts/look/tools/youtube.py calendar). */
const CalendarUrl = "https://raw.githubusercontent.com/MaelLyon/AiArena/shorts-calendar/calendar.json";
/** The releases are thought in this time zone, wherever the administrator is: one a day at 18:00. */
const Zone = "Europe/Paris";
const ReleaseHour = 18;
/** Days always shown ahead: the advance the owner wants to keep. */
const DaysAhead = 7;
const DayMs = 24 * 3600 * 1000;

interface Short {
  id: string;
  title: string;
  /** Match told, with a letter when it gives several: "16c". */
  story?: string | null;
  planned: boolean;
  /** Its release, to come or past. */
  at: string;
  views: number;
  likes: number;
  comments: number;
}

interface Calendar {
  updatedAt: string;
  shorts: Short[];
}

const format = (options: Intl.DateTimeFormatOptions) => {
  const formatter = new Intl.DateTimeFormat("fr-FR", { timeZone: Zone, ...options });
  return (date: Date | string) => formatter.format(new Date(date));
};
const dayLabel = format({ weekday: "long", day: "numeric", month: "long" });
const shortDay = format({ day: "numeric", month: "short" });
const hourLabel = format({ hour: "2-digit", minute: "2-digit" });
const hourOf = new Intl.DateTimeFormat("en-GB", { timeZone: Zone, hour: "2-digit", hourCycle: "h23" });
const hourIn = (date: Date | string) => Number(hourOf.format(new Date(date)));
const dayFormat = new Intl.DateTimeFormat("en-CA", { timeZone: Zone, year: "numeric", month: "2-digit", day: "2-digit" });
/** "2026-12-24", in Paris. */
const dayKey = (date: Date | string) => dayFormat.format(new Date(date));

/** The days from today to the last release planned (a week at least), each with its releases; free when nothing comes out at the daily hour. */
function daysOf(shorts: Short[], now: Date) {
  const today = dayKey(now);
  const last = shorts.reduce((max, s) => (dayKey(s.at) > max ? dayKey(s.at) : max), dayKey(new Date(now.getTime() + (DaysAhead - 1) * DayMs)));
  const days: { key: string; date: Date; shorts: Short[]; free: boolean }[] = [];
  // Counted at noon UTC: a change of hour never skips or repeats a day.
  for (let date = new Date(`${today}T12:00:00Z`); dayKey(date) <= last; date = new Date(date.getTime() + DayMs)) {
    const key = dayKey(date);
    const own = shorts.filter((s) => dayKey(s.at) === key);
    const tooLate = key === today && hourIn(now) >= ReleaseHour;
    days.push({ key, date, shorts: own, free: !tooLate && !own.some((s) => hourIn(s.at) === ReleaseHour) });
  }
  return days.filter((d) => d.free || d.shorts.length > 0);
}

function Title({ short }: { short: Short }) {
  return (
    <>
      <a href={`https://youtube.com/shorts/${short.id}`} target="_blank" rel="noopener noreferrer">
        {short.title}
      </a>
      {short.story && <span className="muted">partie #{parseInt(short.story, 10)}</span>}
    </>
  );
}

/** When each short comes out on YouTube, the free days, and how those already out are doing. Shows only: nothing is changed from here. */
export function ShortCalendar() {
  const [calendar, setCalendar] = useState<Calendar>();
  const [failed, setFailed] = useState(false);
  useEffect(() => {
    fetch(CalendarUrl, { cache: "no-cache" })
      .then((r) => (r.ok ? r.json() : Promise.reject(new Error(String(r.status)))))
      .then(setCalendar)
      .catch(() => setFailed(true));
  }, []);

  const now = new Date();
  const days = calendar ? daysOf(calendar.shorts, now) : [];
  // Its hour may have passed since the calendar was read: YouTube has made it public by itself.
  const out = calendar?.shorts.filter((s) => new Date(s.at) <= now).reverse() ?? [];
  const toCome = calendar?.shorts.filter((s) => new Date(s.at) > now).length ?? 0;
  return (
    <section className="adm-card">
      <header className="adm-card-head">
        <div>
          <h2>Planning YouTube</h2>
          <p className="muted">
            Un short par jour à {ReleaseHour} h, heure de Paris, et davantage au-delà de {DaysAhead} jours d'avance. Pour déplacer ou publier un short, le demander à Claude.
            {calendar && ` À jour le ${shortDay(calendar.updatedAt)} à ${hourLabel(calendar.updatedAt)}.`}
          </p>
        </div>
        {calendar && (
          <span className={`adm-pill ${toCome ? "good" : "warn"}`}>
            {toCome} programmé{toCome > 1 ? "s" : ""}
          </span>
        )}
      </header>
      {failed && <p className="adm-alert">Planning indisponible pour l'instant : GitHub ne répond pas.</p>}
      {!calendar && !failed && <p className="adm-empty">Chargement…</p>}
      {days.map((day) => (
        <div key={day.key} className={`adm-row short-day ${day.shorts.length === 0 ? "free" : ""}`}>
          <span className="short-date">{dayLabel(day.date)}</span>
          <div className="short-releases">
            {day.shorts.map((s) => (
              <div key={s.id}>
                <strong>{hourLabel(s.at)}</strong> <Title short={s} /> {new Date(s.at) <= now && <span className="adm-pill good">sorti</span>}
              </div>
            ))}
            {day.free && <div className="muted">{ReleaseHour}:00 libre</div>}
          </div>
        </div>
      ))}
      {out.length > 0 && (
        <>
          <h3 className="short-out">Déjà sortis</h3>
          {out.map((s) => (
            <div key={s.id} className="adm-row short-day">
              <span className="short-date">{shortDay(s.at)}</span>
              <div className="short-releases">
                <div>
                  <Title short={s} />
                </div>
                <span className="muted small">
                  {s.planned
                    ? "chiffres au prochain passage"
                    : `${s.views.toLocaleString("fr-FR")} vue${s.views > 1 ? "s" : ""} · ${s.likes} j'aime · ${s.comments} commentaire${s.comments > 1 ? "s" : ""}`}
                </span>
              </div>
            </div>
          ))}
        </>
      )}
    </section>
  );
}
