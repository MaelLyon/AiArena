import { useEffect, useState } from "react";

// Admin form of a werewolf match (French only, like the admin page): the number of werewolves
// and the roles dealt.

const roleOptions: [string, string][] = [
  ["seer", "Voyante"],
  ["doctor", "Docteur"],
  ["witch", "Sorcière"],
  ["hunter", "Chasseur"],
  ["cupid", "Cupidon"],
  ["littleGirl", "Petite fille"],
  ["elder", "Ancien"],
  ["idiot", "Idiot du village"],
  ["crow", "Corbeau"],
  ["fox", "Renard"],
  ["mayor", "Élection du maire"],
];

export function Setup({ options, players, onChange }: {
  options: Record<string, string | null>;
  players: number | "";
  onChange: (options: Record<string, string>) => void;
}) {
  const [wolves, setWolves] = useState<number | "">("");
  const [roles, setRoles] = useState<Record<string, boolean>>(() =>
    Object.fromEntries(roleOptions.map(([key]) => [key, (options[key] ?? "true") !== "false"])),
  );
  const maxWolves = players === "" ? 4 : Math.floor((players - 1) / 2);

  // Fewer players: a number of werewolves that no longer fits goes back to the default.
  useEffect(() => {
    if (wolves !== "" && wolves > maxWolves) setWolves("");
  }, [wolves, maxWolves]);

  useEffect(() => {
    const chosen: Record<string, string> = {};
    for (const [key] of roleOptions) chosen[key] = String(roles[key]);
    if (wolves !== "" && wolves <= maxWolves) chosen.werewolves = String(wolves);
    onChange(chosen);
  }, [roles, wolves, maxWolves, onChange]);

  return (
    <>
      <p>
        <label>
          Loups{" "}
          <select value={wolves} onChange={(e) => setWolves(e.target.value === "" ? "" : Number(e.target.value))}>
            <option value="">selon le nombre</option>
            {[1, 2, 3, 4].filter((n) => n <= maxWolves).map((n) => (
              <option key={n} value={n}>
                {n}
              </option>
            ))}
          </select>
        </label>
      </p>
      <p className="admin-roles">
        {roleOptions.map(([key, label]) => (
          <label key={key}>
            <input type="checkbox" checked={roles[key] ?? true} onChange={(e) => setRoles({ ...roles, [key]: e.target.checked })} /> {label}
          </label>
        ))}
      </p>
      <p className="muted">Les rôles cochés sont distribués s'il reste assez de places (au moins un villageois simple est gardé).</p>
    </>
  );
}
