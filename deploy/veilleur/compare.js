// Page of the compared settings: GET /comparaisons gives every match with its settings and results.
const $ = i => document.getElementById(i), esc = x => String(x).replace(/[&<>"']/g, c => `&#${c.charCodeAt(0)};`), pc = (a, b) => b ? `${Math.round(100 * a / b)}\u00a0%` : '–';
const SERVICE = 'En service', temps = s => `${Math.floor(s / 60)}:${String(s % 60).padStart(2, '0')}`, date = t => new Date(t * 1000).toLocaleString('fr-FR', { dateStyle: 'short', timeStyle: 'short' });
let D = null, ouverte = null;
const somme = (L, f) => L.reduce((a, m) => a + f(m), 0), essai = m => m.match.startsWith('uat-');

async function charger() {
  const jeton = sessionStorage.getItem('jeton');
  try {
    const r = await fetch('comparaisons', { headers: jeton ? { Authorization: `Bearer ${jeton}` } : {} });
    $('porte').hidden = r.status !== 401;
    if (r.status === 401) { $('tout').hidden = true; $('msg').textContent = jeton ? 'Clé incorrecte.' : 'Ce service demande une clé.'; return; }
    if (!r.ok) throw Error();
    D = await r.json(); $('msg').textContent = ''; $('tout').hidden = false; dessiner();
  } catch { $('msg').textContent = 'Le service ne répond pas.'; }
}

function dessiner() {
  const ids = [...new Set([D.id, ...D.matches.map(m => m.settings_id)])], avant = $('config').value || D.id;
  $('config').innerHTML = ids.map(i => `<option value="${esc(i)}">${i === D.id ? 'Configurations actuelles' : 'Anciennes configurations'} (${esc(i)})</option>`).join('');
  $('config').value = ids.includes(avant) ? avant : D.id;
  const L = D.matches.filter(m => m.settings_id === $('config').value), vraies = L.filter(m => !essai(m)), base = vraies.length ? vraies : L;
  const V = (L[0]?.settings ?? D.settings).variants, tours = somme(base, m => m.turns), passes = somme(base, m => m.passes), noms = V.map(v => v.name);
  const ligne = (n, meme, donne, muet, evite) => `<tr><td><b>${esc(n)}</b></td><td class="nb">${meme}</td><td class="nb">${donne}</td><td class="nb">${muet}</td><td class="nb">${evite}</td></tr>`;
  const de = (n, k) => somme(base, m => m.results[n][k]);
  $('bilan').innerHTML = `<thead><tr><th>Configuration</th><th class="nb">Même choix</th><th class="nb">Donne la parole</th><th class="nb">À un joueur encore muet</th><th class="nb">Passes évitées</th></tr></thead><tbody>`
    + ligne(SERVICE, '–', pc(somme(base, m => m.given), tours), pc(somme(base, m => m.quiet), somme(base, m => m.given)), '–')
    + V.map(v => ligne(v.name, pc(de(v.name, 'same'), tours), pc(de(v.name, 'given'), tours), pc(de(v.name, 'quiet'), de(v.name, 'given')), passes ? `${de(v.name, 'passes_avoided')} sur ${passes}` : '–')).join('') + '</tbody>';
  $('notes').innerHTML = `<p>${base.length} partie${base.length > 1 ? 's' : ''}${base.length && !vraies.length ? ' d’essai' : ''}, ${tours} tours.${D.kept ? '' : ' Rien n’est gardé sur disque.'}</p>`
    + V.map(v => `<p><b>${esc(v.name)} :</b> ${esc(v.note ?? '')}${v.importances ? ' ' + Object.entries(v.importances).map(([k, x]) => `${esc(k)} ${x}`).join(', ') + '.' : ''}${v.sensitivity ? ` Sensibilité ${v.sensitivity > 0 ? '+' : ''}${v.sensitivity}.` : ''}</p>`).join('');
  $('matchs').innerHTML = `<thead><tr><th>Partie</th><th>Début</th><th class="nb">Tours</th><th class="nb">Passes</th>${noms.map(n => `<th class="nb">${esc(n)}</th>`).join('')}</tr></thead><tbody>`
    + (L.map(m => `<tr><td><button data-m="${esc(m.match)}">${essai(m) ? 'Essai ' : ''}${esc(m.match.split('-').at(-1).slice(0, 6))}</button></td><td>${date(m.start)}</td><td class="nb">${m.turns}</td><td class="nb">${m.passes}</td>${noms.map(n => `<td class="nb">${pc(m.results[n].same, m.turns)}</td>`).join('')}</tr>`).join('')
      || `<tr><td class="doux" colspan="${4 + noms.length}">Aucune partie avec ces configurations.</td></tr>`) + '</tbody>';
  const m = L.find(m => m.match === ouverte);
  $('detail').innerHTML = m ? `<h2>Désaccords de la partie ${esc(m.match.split('-').at(-1).slice(0, 6))}</h2><div class="large"><table><thead><tr><th>Moment</th><th>${SERVICE}</th>${noms.map(n => `<th>${esc(n)}</th>`).join('')}</tr></thead><tbody>`
    + m.differences.toReversed().map(d => `<tr><td>${temps(d.seconds)}</td><td>${esc(d.service ?? 'personne')}</td>${noms.map(n => `<td>${n in d.variants ? `<b>${esc(d.variants[n] ?? 'personne')}</b>` : '<span class="doux">pareil</span>'}</td>`).join('')}</tr>`).join('') + '</tbody></table></div>' : '';
}
$('config').onchange = dessiner;
document.addEventListener('click', e => { const b = e.target.closest?.('[data-m]'); if (b) { ouverte = b.dataset.m; dessiner(); $('detail').scrollIntoView({ behavior: 'smooth' }); } });
$('porte').onsubmit = e => { e.preventDefault(); sessionStorage.setItem('jeton', $('jeton').value.trim()); $('jeton').value = ''; charger(); };
charger(); setInterval(() => { if (!document.hidden && D) charger(); }, 15000);
