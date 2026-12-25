export const esc = (t) => String(t ?? '').replace(/[&<>"']/g, (z) => `&#${z.charCodeAt(0)};`);
export const vreme = (m) => `${String(Math.floor(m / 60)).padStart(2, '0')}:${String(m % 60).padStart(2, '0')}`;
export const cena = (d) => (d === 0 ? 'besplatno' : `${d.toLocaleString('de-DE')} din`);
export const minuta = (m) => (m < 60 ? `${m} min` : m % 60 ? `${Math.floor(m / 60)} h ${m % 60} min` : `${m / 60} h`);

const KRATKO = ['ned', 'pon', 'uto', 'sre', 'čet', 'pet', 'sub'];
const DUGO = ['nedelja', 'ponedeljak', 'utorak', 'sreda', 'četvrtak', 'petak', 'subota'];
const MESECI = ['januar', 'februar', 'mart', 'april', 'maj', 'jun', 'jul', 'avgust', 'septembar', 'oktobar', 'novembar', 'decembar'];

export const DANI = [...DUGO.slice(1), DUGO[0]]; // nedelja počinje ponedeljkom

const datum = (iso) => { const [g, m, d] = iso.split('-').map(Number); return new Date(g, m - 1, d, 12); };
export const pomeriDan = (iso, za) => {
  const d = datum(iso);
  d.setDate(d.getDate() + za);
  return `${d.getFullYear()}-${String(d.getMonth() + 1).padStart(2, '0')}-${String(d.getDate()).padStart(2, '0')}`;
};
export const danKratko = (iso) => KRATKO[datum(iso).getDay()];
export const danBroj = (iso) => datum(iso).getDate();
export const mesec = (iso) => MESECI[datum(iso).getMonth()];
export function danDugo(iso, danas) {
  if (iso === danas) return 'danas';
  if (iso === pomeriDan(danas, 1)) return 'sutra';
  return `${DUGO[datum(iso).getDay()]}, ${danBroj(iso)}. ${mesec(iso)}`;
}

/** Kratko, za dugmad i kartice: danas, sutra, sre 30. dec */
export const danSrednje = (iso, danas) => (iso <= pomeriDan(danas, 1) ? danDugo(iso, danas) : `${danKratko(iso)} ${danBroj(iso)}. ${mesec(iso).slice(0, 3)}`);

const elPoruka = document.getElementById('poruka');
const elList = document.getElementById('list');
let gasenje;
let vrstaPoruke;
export function poruka(tekst, trajanje = 4000, samoAko) {
  if (samoAko && vrstaPoruke !== samoAko) return;
  vrstaPoruke = trajanje === 60000 ? 'budjenje' : 'obicna';
  clearTimeout(gasenje);
  // Otvoren list prekriva celu stranicu, pa poruka mora da bude u njemu.
  (elList.open ? elList : document.body).append(elPoruka);
  elPoruka.textContent = tekst;
  elPoruka.classList.toggle('vidi', !!tekst);
  if (tekst) gasenje = setTimeout(() => elPoruka.classList.remove('vidi'), trajanje);
}

/** Donji list za izbor ili potvrdu. */
export function otvoriList(html) {
  elList.innerHTML = html;
  if (!elList.open) elList.showModal();
}
export function zatvoriList() { elList.close(); }
// Zatvoren list se ne vidi, pa se poruka vraća na stranicu.
elList.addEventListener('close', () => document.body.append(elPoruka));

export function potvrda({ naslov, tekst, dugme, akcija, id }) {
  otvoriList(`
    <h2 id="list-naslov">${esc(naslov)}</h2>
    <p>${esc(tekst)}</p>
    <button class="dugme opasno" data-akcija="${akcija}" data-id="${id}">${esc(dugme)}</button>
    <button class="dugme tiho" data-akcija="zatvori">Nazad</button>`);
}

const MALO = 5;

/** Dani koji dolaze i slobodna vremena. Isti je kad klijent zakazuje i kad frizer pomera termin. */
export function birac(slobodno, dan, minut, danas) {
  const grupa = (naslov, lista) => !lista.length ? '' : `
    <h3>${naslov}</h3>
    <div class="vremena">${lista.map((m) => `
      <button data-akcija="minut" data-minut="${m}" aria-pressed="${m === minut}">${vreme(m)}</button>`).join('')}</div>`;
  return `
    <div class="dani" role="group" aria-label="Dan">${Object.keys(slobodno).map((d) => {
      const n = slobodno[d].length;
      return `<button data-akcija="dan" data-dan="${d}" aria-pressed="${d === dan}" ${n ? '' : 'disabled'} aria-label="${danDugo(d, danas)}, slobodnih vremena: ${n}">
        <span>${d === danas ? 'danas' : danKratko(d)}</span><b>${danBroj(d)}</b><small ${n && n <= MALO ? 'class="malo-mesta"' : ''}>${n && n <= MALO ? `još ${n}` : mesec(d).slice(0, 3)}</small></button>`;
    }).join('')}</div>
    <p class="izabrano">${danDugo(dan, danas)}</p>
    ${grupa('Pre podne', slobodno[dan].filter((m) => m < 720))}${grupa('Po podne', slobodno[dan].filter((m) => m >= 720))}`;
}

/** Prvi dan koji ima slobodno mesto. */
export const prviSlobodan = (slobodno) => Object.keys(slobodno).find((d) => slobodno[d].length);

/** Google-ov znak, u bojama koje njihova pravila traže. */
export const G = `<svg width="20" height="20" viewBox="0 0 48 48" aria-hidden="true">
  <path fill="#EA4335" d="M24 9.5c3.54 0 6.71 1.22 9.21 3.6l6.85-6.85C35.9 2.38 30.47 0 24 0 14.62 0 6.51 5.38 2.56 13.22l7.98 6.19C12.43 13.72 17.74 9.5 24 9.5z"/>
  <path fill="#4285F4" d="M46.98 24.55c0-1.57-.15-3.09-.38-4.55H24v9.02h12.94c-.58 2.96-2.26 5.48-4.78 7.18l7.73 6c4.51-4.18 7.09-10.36 7.09-17.65z"/>
  <path fill="#FBBC05" d="M10.53 28.59c-.48-1.45-.76-2.99-.76-4.59s.27-3.14.76-4.59l-7.98-6.19C.92 16.46 0 20.12 0 24c0 3.88.92 7.54 2.56 10.78l7.97-6.19z"/>
  <path fill="#34A853" d="M24 48c6.48 0 11.93-2.13 15.89-5.81l-7.73-6c-2.15 1.45-4.92 2.3-8.16 2.3-6.26 0-11.57-4.22-13.47-9.91l-7.98 6.19C6.51 42.62 14.62 48 24 48z"/></svg>`;

const IKONE = {
  termini: '<rect x="3.5" y="5" width="17" height="15.5" rx="2.5"/><path d="M3.5 10h17M8 2.8V7M16 2.8V7M8 14h.01M12 14h.01M16 14h.01M8 17h.01M12 17h.01"/>',
  zakazi: '<circle cx="6" cy="6.5" r="2.7"/><circle cx="6" cy="17.5" r="2.7"/><path d="M8.3 8 20.5 17M8.3 16 20.5 7"/>',
  nagrade: '<rect x="3.5" y="8" width="17" height="4.5" rx="1"/><path d="M5 12.5v8h14v-8M12 8v12.5M12 8C9 8 7 6.8 7 5.2 7 2.6 11 2.8 12 8ZM12 8c3 0 5-1.2 5-2.8C17 2.6 13 2.8 12 8Z"/>',
  salon: '<path d="M3.5 11 12 3.5 20.5 11M6 9v11.5h12V9M10 20.5v-6h4v6"/>',
  nalog: '<circle cx="12" cy="8" r="4"/><path d="M4 20.5c.6-4 3.7-6 8-6s7.4 2 8 6"/>',
  kvacica: '<path d="m5 12.5 4.5 4.5L19 7.5"/>',
  odjava: '<path d="M14.5 7.5V4h-10v16h10v-3.5M9.5 12h11M17 8.5l3.5 3.5-3.5 3.5"/>',
  kanta: '<path d="M4 6.5h16M9 6.5V3.5h6v3M6 6.5l1 14h10l1-14M10 10.5v6M14 10.5v6"/>',
};
IKONE.raspored = IKONE.termini;
export const ikona = (ime) => `<svg class="ikona" viewBox="0 0 24 24" aria-hidden="true">${IKONE[ime]}</svg>`;
