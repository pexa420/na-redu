export const esc = (t) => String(t ?? '').replace(/[&<>"']/g, (z) => `&#${z.charCodeAt(0)};`);
export const vreme = (m) => `${String(Math.floor(m / 60)).padStart(2, '0')}:${String(m % 60).padStart(2, '0')}`;
export const cena = (d) => (d === 0 ? 'besplatno' : `${d.toLocaleString('de-DE')} din`);
export const minuta = (m) => (m < 60 ? `${m} min` : m % 60 ? `${Math.floor(m / 60)} h ${m % 60} min` : `${m / 60} h`);

const KRATKO = ['ned', 'pon', 'uto', 'sre', 'čet', 'pet', 'sub'];
const DUGO = ['nedelja', 'ponedeljak', 'utorak', 'sreda', 'četvrtak', 'petak', 'subota'];
const MESECI = ['januar', 'februar', 'mart', 'april', 'maj', 'jun', 'jul', 'avgust', 'septembar', 'oktobar', 'novembar', 'decembar'];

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

/** Izbor dana i vremena. Isti je kad klijent zakazuje i kad frizer pomera termin. */
export function birac(slobodno, dan, minut, danas) {
  const dani = Object.keys(slobodno);
  const pre = slobodno[dan].filter((m) => m < 720);
  const posle = slobodno[dan].filter((m) => m >= 720);
  const grupa = (naslov, lista) => !lista.length ? '' : `
    <h3>${naslov}</h3>
    <div class="vremena">${lista.map((m) => `
      <button data-akcija="minut" data-minut="${m}" aria-pressed="${m === minut}">${vreme(m)}</button>`).join('')}</div>`;
  return `
    <p class="mesec">${mesec(dan)}</p>
    <div class="dani" role="group" aria-label="Dan">${dani.map((d) => `
      <button data-akcija="dan" data-dan="${d}" aria-pressed="${d === dan}" ${slobodno[d].length ? '' : 'disabled'}
        aria-label="${danDugo(d, danas)}${slobodno[d].length ? '' : ', nema slobodnih'}">
        <span>${d === danas ? 'danas' : danKratko(d)}</span><b>${danBroj(d)}</b>
      </button>`).join('')}</div>
    ${grupa('Pre podne', pre)}${grupa('Po podne', posle)}`;
}

/** Prvi dan koji ima slobodno mesto. */
export const prviSlobodan = (slobodno) => Object.keys(slobodno).find((d) => slobodno[d].length);

export const ZNAK = '<img src="znak.svg" alt="" width="56" height="56">';
