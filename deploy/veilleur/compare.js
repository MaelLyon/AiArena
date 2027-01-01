// Page of the configurations that evolve: GET /comparaisons gives the population, the decisions and the matches.
const $ = i => document.getElementById(i), esc = x => String(x).replace(/[&<>"']/g, c => `&#${c.charCodeAt(0)};`), nb = x => String(x).replace('.', ',');
const temps = s => `${Math.floor(s / 60)}:${String(s % 60).padStart(2, '0')}`, date = t => new Date(t * 1000).toLocaleString('fr-FR', { dateStyle: 'short', timeStyle: 'short' }), court = m => m.split('-').at(-1).slice(0, 6);
const MOTEUR = { network: 'Réseau', formula: 'Formule', learned: 'Formule corrigée par l’apprentissage' }, poser = (e, h) => { if (e.dataset.h !== h) { e.innerHTML = h; e.dataset.h = h; } };
let D = null, choisie = null, partie = null;

async function charger() {
  const jeton = sessionStorage.getItem('jeton');
  try {
    const r = await fetch('comparaisons', { headers: jeton ? { Authorization: `Bearer ${jeton}` } : {} });
    $('porte').hidden = r.status !== 401;
    if (r.status === 401) { $('tout').hidden = true; $('msg').textContent = jeton ? 'Clé incorrecte.' : 'Ce service demande une clé.'; return; }
    if (!r.ok) throw Error();
    D = await r.json(); $('msg').textContent = D.on ? '' : "L'évolution est arrêtée : la configuration de départ donne la parole."; $('tout').hidden = false; dessiner();
  } catch { $('msg').textContent = 'Le service ne répond pas.'; }
}

function dessiner() {
  const M = D.matches, reste = Math.max(0, D.needed - D.fresh), heure = new Date(Date.UTC(2000, 0, 1, D.hour)).getUTCHours();
  poser($('compte'), [[esc(D.main), 'configuration principale'], [D.population.length, 'configurations en vie'], [M.length, 'parties servent à noter'], D.jury.t && Date.now() / 1000 - D.jury.t < 36 * 3600 ? [date(D.jury.t), 'dernier avis de Claude'] : [reste || 'Prêt', reste ? `partie${reste > 1 ? 's' : ''} avant le prochain grand tri` : `grand tri cette nuit, après ${heure} h UTC`]].map(([v, t]) => `<div><b>${v}</b>${t}</div>`).join(''));
  poser($('population'), '<thead><tr><th>Configuration</th><th class="nb">Accord avec Claude</th><th>Peut devenir principale ?</th><th class="nb">Note du tri</th><th class="nb">Réactions</th><th class="nb">Réponses</th><th class="nb">Équilibre</th><th>Calcul</th><th>Origine</th><th class="nb">Parties depuis sa naissance</th></tr></thead><tbody>'
    + D.population.map(g => `<tr><td><button data-g="${g.id}">${esc(g.name)}</button>${g.main ? ' <b>principale</b>' : ''}</td><td class="nb"><b>${g.agreement == null ? '–' : `${g.agreement} %`}</b></td><td>${g.main ? 'C’est elle' : g.eligible ? 'Oui' : g.missing ? `Encore ${g.missing} partie${g.missing > 1 ? 's' : ''}` : 'Non, déjà écartée'}</td><td class="nb">${M.length ? nb(g.grade) : '–'}</td>${g.parts.map(p => `<td class="nb">${M.length ? p : '–'}</td>`).join('')}<td>${MOTEUR[g.engine]}</td><td>${esc(g.origin)}${g.parents.length ? ` de ${g.parents.map(p => esc(D.names[p] ?? `N° ${p}`)).join(' et ')}` : ''}</td><td class="nb">${g.tests}</td></tr>`).join('') + '</tbody>');
  const g = D.population.find(g => g.id === choisie);
  poser($('detail'), g ? `<h3>${esc(g.name)}, par rapport au départ</h3>` + (g.why ? `<p>Créée par Claude : ${esc(g.why)}</p>` : '') + (g.sensitivity ? `<p>Sensibilité ${g.sensitivity > 0 ? '+' : ''}${nb(g.sensitivity)}.</p>` : '')
    + (g.changes.length ? `<div class="large"><table><thead><tr><th>Signal</th><th class="nb">Départ</th><th class="nb">Ici</th></tr></thead><tbody>${g.changes.map(([n, x, a]) => `<tr><td>${esc(n)}</td><td class="nb">${nb(a)}</td><td class="nb"><b>${nb(x)}</b></td></tr>`).join('')}</tbody></table></div>` : '<p>Mêmes importances.</p>') : '');
  poser($('journal'), '<thead><tr><th>Quand</th><th>Tri</th><th>Départs (note)</th><th>Naissances</th><th></th></tr></thead><tbody>'
    + (D.journal.slice(0, 40).map(j => `<tr><td>${date(j.t)}</td><td>${j.kind === 'claude' ? '<b>Avis de Claude</b>' : j.kind === 'jour' ? '<b>Grand tri</b>' : `Partie ${esc(court(j.match))}`}</td><td>${j.out.map(([n, x]) => `${esc(n)} (${nb(x)})`).join(', ') || 'aucun'}</td><td>${j.new.map(esc).join(', ') || 'aucune'}</td><td>${esc(j.text)}</td></tr>`).join('') || '<tr><td class="doux" colspan="5">Aucun tri pour l’instant.</td></tr>') + '</tbody>');
  $('rival').textContent = D.rival ? `Touche une partie pour voir où ${D.rival}, la plus proche de Claude hors principale, aurait choisi quelqu'un d'autre.` : '';
  poser($('parties'), '<thead><tr><th>Partie</th><th>Début</th><th>Menée par</th><th class="nb">Tours</th><th class="nb">Passes</th><th class="nb">Réactions obtenues</th><th class="nb">Désaccords</th><th class="nb">Note de Claude</th></tr></thead><tbody>'
    + (M.map(m => `<tr><td><button data-m="${esc(m.match)}">${esc(court(m.match))}</button></td><td>${date(m.start)}</td><td>${esc(D.names[m.main] ?? `N° ${m.main}`)}</td><td class="nb">${m.turns}</td><td class="nb">${m.passes}</td><td class="nb">${m.impact}</td><td class="nb">${m.differences.length}</td><td class="nb">${m.opinion ? m.opinion.note : '–'}</td></tr>`).join('') || '<tr><td class="doux" colspan="8">Aucune partie pour l’instant.</td></tr>') + '</tbody>');
  const m = M.find(m => m.match === partie);
  poser($('ecarts'), m ? `<h3>Partie ${esc(court(m.match))}</h3>${m.opinion ? `<p>Claude : ${esc(m.opinion.comment)}</p>` : ''}<div class="large"><table><thead><tr><th>Moment</th><th>A eu la parole</th><th>${esc(D.rival)}</th></tr></thead><tbody>${m.differences.map(([t, a, b]) => `<tr><td>${temps(t)}</td><td>${esc(a)}</td><td>${esc(b ?? 'personne')}</td></tr>`).join('') || '<tr><td colspan="3">Aucun désaccord.</td></tr>'}</tbody></table></div>` : '');
}
document.addEventListener('click', e => {
  const b = e.target.closest?.('[data-m],[data-g]'); if (!b) return;
  if (b.dataset.m) partie = partie === b.dataset.m ? null : b.dataset.m; else choisie = choisie === +b.dataset.g ? null : +b.dataset.g;
  dessiner(); $(b.dataset.m ? 'ecarts' : 'detail').scrollIntoView({ behavior: 'smooth', block: 'nearest' });
});
$('porte').onsubmit = e => { e.preventDefault(); sessionStorage.setItem('jeton', $('jeton').value.trim()); $('jeton').value = ''; charger(); };
charger(); setInterval(() => { if (!document.hidden && D) charger(); }, 15000);
