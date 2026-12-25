import { api, nalog, sacuvajNalog } from './api.js';
import * as frizer from './frizer.js';
import * as klijent from './klijent.js';
import * as nagrade from './nagrade.js';
import * as telefon from './telefon.js';
import { G, esc, ikona, poruka, zatvoriList } from './zajednicko.js';

const ekran = document.getElementById('ekran');
const traka = document.getElementById('traka');
const list = document.getElementById('list');

const EKRANI = {
  klijent: { termini: klijent.termini, zakazi: klijent.zakazi, nagrade: nagrade.ekran, salon: klijent.salonEkran },
  frizer: { raspored: frizer.raspored, pomeri: frizer.pomeri, nalog: frizer.nalogEkran },
};
const TRAKA = {
  klijent: [['termini', 'Termini'], ['zakazi', 'Zakaži'], ['nagrade', 'Nagrade'], ['salon', 'Salon']],
  frizer: [['raspored', 'Raspored'], ['nalog', 'Nalog']],
};
const AKCIJE = { klijent: { ...klijent.akcije, ...nagrade.akcije }, frizer: frizer.akcije };
const POCETNI = { klijent: 'termini', frizer: 'raspored' };

let salon;
let crtanje = 0;
let prethodna;

const delovi = () => location.hash.replace(/^#\//, '').split('/').filter(Boolean);
const uloga = () => (nalog[nalog.uloga] ? nalog.uloga : null);

/** sveze: podaci se ponovo uzimaju sa servera, a mesto na ekranu ostaje isto. */
async function crtaj({ sveze = false } = {}) {
  const redni = ++crtanje;
  const u = uloga();
  try {
    if (!salon || sveze) salon = await api('/salon');
    let put = delovi();
    if (u && !EKRANI[u][put[0]]) {
      history.replaceState(null, '', `#/${POCETNI[u]}`);
      put = delovi();
    }
    const html = u ? await EKRANI[u][put[0]]({ salon, nalog, delovi: put, sveze }) : dobrodoslica();
    if (redni !== crtanje) return; // u međuvremenu je otvoren drugi ekran

    const nova = `${u}${location.hash}`;
    const pomak = ekran.querySelector('.dani')?.scrollLeft;
    ekran.innerHTML = html;
    ekran.className = nova === prethodna ? '' : 'ulaz';
    const dani = ekran.querySelector('.dani');
    if (dani && nova === prethodna) dani.scrollLeft = pomak ?? 0;
    else dani?.querySelector('[aria-pressed=true]')?.scrollIntoView({ block: 'nearest', inline: 'center' });
    if (nova !== prethodna) { window.scrollTo(0, 0); ekran.focus({ preventScroll: true }); }
    prethodna = nova;

    traka.hidden = !u;
    traka.innerHTML = u ? TRAKA[u].map(([id, ime]) =>
      `<a href="#/${id}" ${put[0] === id ? 'aria-current="page"' : ''}>${ikona(id)}${ime}</a>`).join('') : '';
  } catch (g) {
    if (redni !== crtanje) return;
    if (g.kod === 401) return crtaj(); // prijava je istekla, a api() ju je već obrisao
    if (sveze && ekran.innerHTML) return poruka(g.message);
    traka.hidden = true;
    prethodna = null;
    ekran.innerHTML = `<section class="prazno"><h1>Nije uspelo</h1><p>${esc(g.message)}</p>
      <button class="dugme" data-akcija="ponovo">Probaj ponovo</button></section>`;
    if (!g.kod && g.name !== 'Error') console.error(g);
  }
}

const dobrodoslica = () => `
  <section class="dobrodoslica sisanje">
    <h1>Dođi kad si na redu.</h1>
    <p>${esc(salon.naziv)}, ${esc(salon.adresa)}</p>
    ${nalog.klijent ? '<button class="dugme" data-akcija="uloga-klijent">Nastavi kao klijent</button>' : `
      <button class="dugme google" data-akcija="google">${G}Nastavi preko Google-a</button>
      ${salon.mejl ? '<button class="dugme tiho" data-akcija="mejl">Nastavi mejlom</button>' : ''}`}
    <div class="sporedno">
      ${salon.probni && !nalog.klijent ? '<button class="malo" data-akcija="gost">Razgledaj kao gost</button>' : ''}
      <button class="malo" data-akcija="uloga-frizer">Ulaz za frizere</button>
      <a class="malo" href="privatnost.html">Privatnost</a>
    </div>
    ${salon.probni ? '<p class="napomena">Ovo je probni salon, ništa nije stvarno.</p>' : ''}
  </section>`;

function udji(kao) {
  nalog.uloga = kao;
  sacuvajNalog();
  if (kao === 'klijent') telefon.prijavi(); // nova prijava ima novu sesiju, pa server mora ponovo da čuje za telefon
  if (list.open) zatvoriList();
  idi(`#/${POCETNI[kao]}`);
}

async function prijaviGoogle(potvrda) {
  const prijavljen = await nagrade.google(potvrda, salon);
  if (prijavljen) { nalog.klijent = prijavljen; udji('klijent'); }
}

function idi(kuda) {
  if (location.hash === kuda) return crtaj({ sveze: true });
  location.hash = kuda; // crta se na hashchange
}

const opsteAkcije = {
  zatvori: zatvoriList,
  ponovo: () => crtaj({ sveze: true }),
  idi: ({ kuda }) => { zatvoriList(); idi(kuda); },
  'uloga-klijent': () => udji('klijent'),
  mejl: nagrade.otvoriPrijavu,
  google: async () => {
    const potvrda = await telefon.google(salon.google);
    if (potvrda) await prijaviGoogle(potvrda);
  },
  'uloga-frizer': () => (nalog.frizer ? udji('frizer') : frizer.prijavaFrizera(salon)),
  gost: async () => { nalog.klijent = await nagrade.gost(); udji('klijent'); },
  'odjavi-frizera': () => odjavi('frizer'),
  'odjavi-klijenta': async () => {
    await api('/moji/odjava', { metoda: 'POST', uloga: 'klijent' });
    odjavi('klijent');
  },
  'pitaj-obrisi': nagrade.pitajBrisanje,
  'obrisi-nalog': async () => { await nagrade.obrisiNalog(); odjavi('klijent'); poruka('Nalog je obrisan.'); },
};

function odjavi(kao) {
  if (kao === 'klijent') { telefon.podsetnici([]); telefon.odjaviGoogle(); }
  delete nalog[kao];
  delete nalog.uloga;
  sacuvajNalog();
  idi('#/');
}

const CRTAJ_POSLE = new Set(['dan', 'minut']); // samo menjaju izbor na ekranu

document.addEventListener('click', async (e) => {
  if (e.target === list) return zatvoriList(); // dodir pored lista
  const el = e.target.closest('[data-akcija]');
  if (!el || el.disabled) return;
  const ime = el.dataset.akcija;
  const akcija = opsteAkcije[ime] ?? AKCIJE[uloga()]?.[ime];
  if (!akcija) return;
  el.disabled = true; // dvostruki dodir ne sme da pošalje dva zahteva
  try {
    await akcija(el.dataset, { salon, ekran: delovi()[0], idi, osvezi: () => crtaj({ sveze: true }) });
    if (CRTAJ_POSLE.has(ime)) {
      await crtaj();
      ekran.querySelector(`[data-akcija="${ime}"][aria-pressed=true]`)?.focus({ preventScroll: true });
    }
  } catch (g) { greska(g); } finally { el.disabled = false; }
});

document.addEventListener('submit', async (e) => {
  e.preventDefault();
  const forma = e.target;
  const polja = Object.fromEntries(new FormData(forma));
  const dugme = forma.querySelector('button');
  dugme.disabled = true;
  try {
    if (nagrade.forme[forma.dataset.forma]) {
      const prijavljen = await nagrade.forme[forma.dataset.forma](polja, salon);
      if (prijavljen) { nalog.klijent = prijavljen; udji('klijent'); }
    } else if (forma.dataset.forma === 'preporuka') {
      await api('/moji/preporuka', { telo: polja, uloga: 'klijent' });
      await crtaj({ sveze: true });
      poruka('Kod je upisan, a kupon te čeka.');
    } else if (forma.dataset.forma === 'frizer') {
      nalog.frizer = await api('/frizer/prijava', { telo: polja });
      udji('frizer');
    } else if (forma.dataset.forma === 'pauza') {
      await frizer.dodajPauzu({ od: Number(polja.od), do: Number(polja.do) }, () => crtaj({ sveze: true }));
      zatvoriList();
    }
  } catch (g) { greska(g); } finally { dugme.disabled = false; }
});

document.addEventListener('change', async (e) => {
  const ime = e.target.dataset.izbor;
  if (!ime) return;
  AKCIJE[uloga()][ime]({ vrednost: e.target.value });
  await crtaj();
  ekran.querySelector(`[data-izbor=${ime}]`)?.focus({ preventScroll: true });
});

function greska(g) {
  if (g.kod === 401 && uloga() === null) crtaj();
  if (g.kod === undefined) console.error(g);
  poruka(g.kod === undefined ? 'Nešto nije u redu. Probaj ponovo.' : g.message, 6000);
}

window.addEventListener('hashchange', () => crtaj({ sveze: true }));
const osveziTiho = () => {
  const el = delovi()[0];
  if (!document.hidden && !list.open && uloga() && Object.values(POCETNI).includes(el)) crtaj({ sveze: true });
};
document.addEventListener('visibilitychange', osveziTiho);
setInterval(osveziTiho, 30000);

/** Roleta stoji dok se podaci ne učitaju, pa se podigne. Kratko se vidi i kad je sve odmah spremno. */
async function podigniRoletu() {
  const roleta = document.getElementById('roleta');
  await new Promise((r) => setTimeout(r, 1500 - performance.now()));
  roleta.classList.add('gore');
  setTimeout(() => roleta.remove(), 1000);
}

async function pocni() {
  telefon.pokreni(osveziTiho);
  const { potvrda, greska: tekst } = telefon.povratakSaGooglea();
  await crtaj();
  if (potvrda && salon) await prijaviGoogle(potvrda).catch(greska);
  else if (tekst) poruka(tekst, 6000);
  await podigniRoletu();
}
pocni();
