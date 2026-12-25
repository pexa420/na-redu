import { api } from './api.js';
import { kuponTekst } from './nagrade.js';
import * as telefon from './telefon.js';
import { birac, cena, danDugo, esc, minuta, potvrda, poruka, prviSlobodan, vreme, zatvoriList } from './zajednicko.js';

const naziv = (salon, id) => esc(salon.usluge.find((u) => u.id === id)?.naziv ?? 'Usluga');
const ime = (salon, id) => esc(salon.frizeri.find((f) => f.id === id)?.ime ?? 'Frizer');

// ---- Moji termini ----

export async function termini({ salon }) {
  const svi = await api('/moji/termini', { uloga: 'klijent' });
  const sada = Date.now();
  const aktivni = svi.filter((t) => t.status === 'zakazan' && t.pocetak > sada).reverse();
  const prosli = svi.filter((t) => t.status === 'zakazan' && t.pocetak <= sada).slice(0, 5);
  telefon.podsetnici(aktivni.map((t) => ({ id: t.id, pocetak: t.pocetak, tekst: `${salon.naziv}, ${vreme(t.minut)}` })));

  const promene = svi.filter((t) => t.novaPromena).map((t) => `
    <section class="promena">
      <h2>${t.status === 'otkazaoFrizer' ? 'Termin je otkazan' : 'Termin je pomeren'}</h2>
      ${t.status === 'otkazaoFrizer'
        ? `<p>${ime(salon, t.frizer)} ne može da te primi: ${danDugo(t.dan, salon.danas)} u ${vreme(t.minut)}.</p>`
        : `<p><s>${danDugo(t.stariDan, salon.danas)} u ${vreme(t.stariMinut)}</s><br><b>${danDugo(t.dan, salon.danas)} u ${vreme(t.minut)}</b></p>`}
      <div class="red">
        <button class="dugme svetlo" data-akcija="vidjeno" data-id="${t.id}">U redu</button>
        ${t.status === 'otkazaoFrizer' ? `<a class="dugme svetlo" href="#/zakazi/${t.usluga}/${t.frizer}">Izaberi novi</a>` : ''}
      </div>
    </section>`).join('');

  const [sledeci, ...ostali] = aktivni;
  return `
    <header class="vrh"><h1>Moji termini</h1></header>
    ${promene}
    ${sledeci ? `
      <section class="listic" aria-label="Sledeći termin">
        <p>${danDugo(sledeci.dan, salon.danas)}</p>
        <p class="sat">${vreme(sledeci.minut)}</p>
        <div class="cesalj" style="--moj:${Math.min(22, Math.max(0, Math.round((sledeci.minut - 540) / 30)))}" aria-hidden="true"></div>
        <p><b>${naziv(salon, sledeci.usluga)}</b> kod: ${ime(salon, sledeci.frizer)}</p>
        <p>${esc(salon.adresa)} · ${cena(sledeci.cena)}</p>
        <button class="dugme svetlo" data-akcija="pitaj-otkazi" data-id="${sledeci.id}">Otkaži termin</button>
      </section>` : `
      <section class="prazno">
        <h2>Nemaš zakazan termin</h2>
        <p>Izaberi uslugu, frizera i vreme koje ti odgovara.</p>
      </section>`}
    <a class="dugme" href="#/zakazi">Zakaži ${sledeci ? 'još jedan' : 'termin'}</a>
    ${ostali.length ? `<h2>Posle toga</h2><ul class="lista">${ostali.map((t) => `
      <li><div><b>${danDugo(t.dan, salon.danas)} u ${vreme(t.minut)}</b><span>${naziv(salon, t.usluga)}, ${ime(salon, t.frizer)}</span></div>
      <button class="malo" data-akcija="pitaj-otkazi" data-id="${t.id}">Otkaži</button></li>`).join('')}</ul>` : ''}
    ${prosli.length ? `<h2>Ranije</h2><ul class="lista">${prosli.map((t) => `
      <li><div><b>${naziv(salon, t.usluga)}</b><span>${danDugo(t.dan, salon.danas)}, ${ime(salon, t.frizer)}</span></div>
      <a class="malo" href="#/zakazi/${t.usluga}/${t.frizer}">Ponovi</a></li>`).join('')}</ul>` : ''}`;
}

// ---- Zakazivanje: usluga → frizer → vreme ----

let izbor = {};

export async function zakazi({ salon, delovi: [, usluga, frizer], sveze }) {
  const u = salon.usluge.find((x) => x.id === usluga);
  const f = salon.frizeri.find((x) => x.id === frizer);

  if (!u) return `
    ${nazad('#/termini')}<h1>Šta radimo?</h1>
    <ul class="izbor">${salon.usluge.map((x) => `
      <li><a href="#/zakazi/${x.id}">
        <div><b>${esc(x.naziv)}</b><span>${esc(x.opis)}</span></div>
        <div class="desno"><b>${cena(x.cena)}</b><span>${minuta(x.trajanje)}</span></div>
      </a></li>`).join('')}</ul>`;

  if (!f) return `
    ${nazad('#/zakazi')}<h1>Kod koga?</h1>
    <ul class="izbor">${salon.frizeri.map((x) => `
      <li><a href="#/zakazi/${u.id}/${x.id}">
        <span class="slovo" aria-hidden="true">${esc(x.ime[0])}</span>
        <div><b>${esc(x.ime)}</b><span>${esc(x.opis)}</span></div>
      </a></li>`).join('')}</ul>`;

  const kljuc = `${u.id}/${f.id}`;
  if (izbor.kljuc !== kljuc || sveze) {
    const [slobodno, moj] = await Promise.all([
      api(`/slobodno?frizer=${f.id}&usluga=${u.id}`), api('/moji/nalog', { uloga: 'klijent' })]);
    const kuponi = moj.kuponi.filter((k) => k.usluga === u.id); // najveći popust je prvi
    const isti = izbor.kljuc === kljuc && slobodno[izbor.dan]?.length;
    izbor = { kljuc, slobodno, dan: isti ? izbor.dan : prviSlobodan(slobodno), minut: null, usluga: u.id, frizer: f.id,
      kuponi, kupon: kuponi[0]?.id ?? null };
  }
  const { slobodno, dan, minut, kuponi } = izbor;
  const popust = kuponi.find((k) => k.id === izbor.kupon)?.popust ?? 0;
  const zaPlacanje = cena(Math.floor((u.cena * (100 - popust)) / 100));
  return `
    ${nazad(`#/zakazi/${u.id}`)}<h1>Kada?</h1>
    <p class="podnaslov">${esc(u.naziv)}, ${esc(f.ime)}, ${minuta(u.trajanje)}, ${popust ? `<s>${cena(u.cena)}</s> <b>${zaPlacanje}</b>` : zaPlacanje}</p>
    ${kuponi.length ? `<label class="kupon">Kupon<select data-izbor="kupon">
      ${kuponi.map((k) => `<option value="${k.id}" ${k.id === izbor.kupon ? 'selected' : ''}>${kuponTekst(k)}</option>`).join('')}
      <option value="" ${izbor.kupon ? '' : 'selected'}>Sačuvaj za drugi put</option></select></label>` : ''}
    ${dan ? birac(slobodno, dan, minut, salon.danas) : `
      <section class="prazno"><h2>Sve je popunjeno</h2><p>${esc(f.ime)} nema slobodnih mesta u narednih mesec dana. Probaj kod drugog frizera.</p></section>`}
    <div class="dno">
      <button class="dugme" data-akcija="zakazi" ${minut == null ? 'disabled' : ''}>
        ${minut == null ? 'Izaberi vreme' : `Zakaži ${danDugo(dan, salon.danas)} u ${vreme(minut)}`}</button>
    </div>`;
}

const nazad = (kuda) => `<a class="nazad" href="${kuda}">Nazad</a>`;

export const akcije = {
  dan: (d) => { izbor.dan = d.dan; izbor.minut = null; },
  minut: (d) => { izbor.minut = Number(d.minut); },
  kupon: (d) => { izbor.kupon = Number(d.vrednost) || null; },

  async zakazi(_, { idi, osvezi }) {
    const { usluga, frizer, dan, minut, kupon } = izbor;
    try {
      await api('/moji/termini', { telo: { usluga, frizer, dan, minut, kupon }, uloga: 'klijent' });
    } catch (g) {
      if (g.kod === 409) await osvezi(); // neko je bio brži: prikaži šta je još slobodno
      throw g;
    }
    izbor = {};
    idi('#/termini');
    const javlja = await telefon.ukljuci().catch(() => true);
    poruka(javlja ? 'Zakazano. Vidimo se!' : 'Zakazano. Obaveštenja su isključena, pa promene proveravaj ovde.');
  },

  'pitaj-otkazi': ({ id }) => potvrda({
    naslov: 'Otkazuješ termin?', tekst: 'Mesto će odmah biti ponuđeno drugima.', dugme: 'Otkaži termin', akcija: 'otkazi', id,
  }),
  async otkazi({ id }, { osvezi }) {
    zatvoriList();
    await api(`/moji/termini/${id}/otkazi`, { metoda: 'POST', uloga: 'klijent' });
    await osvezi();
    poruka('Termin je otkazan.');
  },
  async vidjeno({ id }, { osvezi }) {
    await api(`/moji/termini/${id}/vidjeno`, { metoda: 'POST', uloga: 'klijent' });
    await osvezi();
  },
};

export async function salonEkran({ salon }) {
  const moj = await api('/moji/nalog', { uloga: 'klijent' });
  const DANI = ['ponedeljak', 'utorak', 'sreda', 'četvrtak', 'petak', 'subota', 'nedelja'];
  return `
    <header class="vrh"><h1>${esc(salon.naziv)}</h1></header>
    <p>${esc(salon.adresa)}<br><a href="tel:${esc(salon.telefon.replace(/\s/g, ''))}">${esc(salon.telefon)}</a></p>
    <h2>Radno vreme</h2>
    ${salon.frizeri.map((f) => `
      <details class="smene"><summary><b>${esc(f.ime)}</b> ${esc(f.opis)}</summary>
        <dl>${DANI.map((d, i) => `<div><dt>${d}</dt><dd>${f.radnoVreme[i + 1]?.replace('-', ' – ') ?? 'ne radi'}</dd></div>`).join('')}</dl>
      </details>`).join('')}
    <h2>Nalog</h2>
    <p><b>${esc(moj.ime)}</b><br>${esc(moj.email ?? 'Probni nalog, bez mejla')}</p>
    <button class="dugme tiho" data-akcija="uloga-frizer">Uđi kao frizer</button>
    <button class="dugme tiho" data-akcija="odjavi-klijenta">Odjavi se</button>
    <button class="malo" data-akcija="pitaj-obrisi">Obriši nalog</button>`;
}
