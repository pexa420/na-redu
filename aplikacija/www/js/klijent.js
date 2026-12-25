import { api } from './api.js';
import { kuponTekst } from './nagrade.js';
import * as telefon from './telefon.js';
import { birac, cena, danBroj, danDugo, danKratko, esc, ikona, mesec, minuta, potvrda, poruka, prviSlobodan, vreme, zatvoriList } from './zajednicko.js';

const naziv = (salon, id) => esc(salon.usluge.find((u) => u.id === id)?.naziv ?? 'Usluga');
const ime = (salon, id) => esc(salon.frizeri.find((f) => f.id === id)?.ime ?? 'Frizer');

// ---- Moji termini ----

export async function termini({ salon }) {
  const svi = await api('/moji/termini', { uloga: 'klijent' });
  const sada = Date.now();
  const aktivni = svi.filter((t) => t.status === 'zakazan' && t.pocetak > sada).reverse();
  const prosli = svi.filter((t) => t.status === 'zakazan' && t.pocetak <= sada).slice(0, 5);
  const otkazani = svi.filter((t) => t.novaPromena && t.status === 'otkazaoFrizer');
  telefon.podsetnici(aktivni.map((t) => ({ id: t.id, pocetak: t.pocetak, tekst: `${salon.naziv}, ${vreme(t.minut)}` })));

  const [sledeci, ...ostali] = aktivni;
  return `
    <h1>${sledeci ? 'Vidimo se' : 'Nemaš zakazan termin'}</h1>
    ${otkazani.map((t) => promena(t, `${ime(salon, t.frizer)} ne može da te primi: ${danDugo(t.dan, salon.danas)} u ${vreme(t.minut)}.`,
      `<a class="dugme" href="#/zakazi/${t.usluga}/${t.frizer}">Izaberi novi</a>`)).join('')}
    ${sledeci ? `
      <section class="karta" aria-label="Sledeći termin">
        <div class="slika makaze"><p>${danDugo(sledeci.dan, salon.danas)}</p><p class="sat">${vreme(sledeci.minut)}</p></div>
        <div class="podaci">
          <dl><dt>Usluga</dt><dd>${naziv(salon, sledeci.usluga)}, ${minuta(sledeci.trajanje)}</dd>
            <dt>Frizer</dt><dd>${ime(salon, sledeci.frizer)}</dd>
            <dt>Cena</dt><dd>${cena(sledeci.cena)}</dd>
            <dt>Gde</dt><dd>${esc(salon.adresa)}</dd></dl>
          ${pomeren(sledeci, salon)}
          <button class="dugme tiho" data-akcija="pitaj-otkazi" data-id="${sledeci.id}">Otkaži termin</button>
        </div>
      </section>` : '<p>Izaberi uslugu, frizera i vreme koje ti odgovara.</p>'}
    <a class="dugme" href="#/zakazi">Zakaži ${sledeci ? 'još jedan' : 'termin'}</a>
    ${ostali.length ? `<h2>Posle toga</h2><ul class="lista">${ostali.map((t) => `
      <li>${kad(t)}<div><b>${naziv(salon, t.usluga)} u ${vreme(t.minut)}</b><span>${ime(salon, t.frizer)}, ${cena(t.cena)}</span></div>
        <button class="malo" data-akcija="pitaj-otkazi" data-id="${t.id}">Otkaži</button>${pomeren(t, salon)}</li>`).join('')}</ul>` : ''}
    ${prosli.length ? `<h2>Ranije</h2><ul class="lista">${prosli.map((t) => `
      <li>${kad(t)}<div><b>${naziv(salon, t.usluga)}</b><span>${ime(salon, t.frizer)}, ${cena(t.cena)}</span></div>
        <a class="malo" href="#/zakazi/${t.usluga}/${t.frizer}">Ponovi</a></li>`).join('')}</ul>` : ''}`;
}

const kad = (t) => `<time datetime="${t.dan}">${danBroj(t.dan)}. ${mesec(t.dan).slice(0, 3)}<small>${danKratko(t.dan)}</small></time>`;

const promena = (t, tekst, jos = '') => `
  <div class="promena"><p>${tekst}</p>
    <div class="red"><button class="dugme ${jos ? 'tiho' : ''}" data-akcija="vidjeno" data-id="${t.id}">U redu</button>${jos}</div></div>`;

const pomeren = (t, salon) => (t.novaPromena
  ? promena(t, `<b>Frizer je pomerio termin.</b> Bio je: ${danDugo(t.stariDan, salon.danas)} u ${vreme(t.stariMinut)}.`) : '');

// ---- Zakazivanje: usluga → frizer → vreme ----

let izbor = {};

export async function zakazi({ salon, delovi: [, usluga, frizer], sveze }) {
  const u = salon.usluge.find((x) => x.id === usluga);
  const f = salon.frizeri.find((x) => x.id === frizer);

  if (!u) return `
    ${nazad('#/termini')}<h1>Šta radimo?</h1>
    <ul class="cenovnik">${salon.usluge.map((x) => `
      <li><a href="#/zakazi/${x.id}">
        <b>${esc(x.naziv)}</b><i aria-hidden="true"></i><b>${x.cena.toLocaleString('de-DE')}</b>
        <span>${esc(x.opis)}</span><span>${minuta(x.trajanje)}</span>
      </a></li>`).join('')}</ul>
    <p class="napomena">Cene su u dinarima.</p>`;

  if (!f) return `
    ${nazad('#/zakazi')}<h1>Kod koga?</h1>
    <ul class="ljudi">${salon.frizeri.map((x) => `
      <li><a href="#/zakazi/${u.id}/${x.id}"><b>${esc(x.ime)}</b><span>${esc(x.opis)}</span></a></li>`).join('')}</ul>`;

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
    ${nazad(`#/zakazi/${u.id}`)}<h1>Kad ti odgovara?</h1>
    ${dan ? birac(slobodno, dan, minut, salon.danas) : `
      <section class="prazno"><h2>Sve je popunjeno</h2><p>${esc(f.ime)} nema slobodnih mesta u narednih mesec dana. Probaj kod drugog frizera.</p></section>`}
    <div class="racun podaci"><dl>
      <dt>Usluga</dt><dd>${esc(u.naziv)}, ${minuta(u.trajanje)}</dd>
      <dt>Frizer</dt><dd>${esc(f.ime)}</dd>
      <dt>Cena</dt><dd>${popust ? `<s>${cena(u.cena)}</s> ` : ''}${zaPlacanje}</dd></dl>
    ${kuponi.length ? `<label class="kupon">Kupon<select data-izbor="kupon">
      ${kuponi.map((k) => `<option value="${k.id}" ${k.id === izbor.kupon ? 'selected' : ''}>${kuponTekst(k)}</option>`).join('')}
      <option value="" ${izbor.kupon ? '' : 'selected'}>Sačuvaj za drugi put</option></select></label>` : ''}
    </div>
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
  const stavka = (akcija, znak, tekst) => `<li><button data-akcija="${akcija}">${ikona(znak)}${tekst}</button></li>`;
  return `
    <header class="salon brijanje"><h1>${esc(salon.naziv)}</h1>
      <p>${esc(salon.adresa)}<br><a href="tel:${esc(salon.telefon.replace(/\s/g, ''))}">${esc(salon.telefon)}</a></p></header>
    <h2>Radno vreme</h2>
    ${salon.frizeri.map((f) => `
      <details class="smene"><summary><b>${esc(f.ime)}</b> ${esc(f.opis)}</summary>
        <dl>${DANI.map((d, i) => `<div><dt>${d}</dt><dd>${f.radnoVreme[i + 1]?.replace('-', ' – ') ?? 'ne radi'}</dd></div>`).join('')}</dl>
      </details>`).join('')}
    <h2>Nalog</h2>
    <p>${esc(moj.ime)}<br><span class="napomena">${esc(moj.email ?? 'Probni nalog, bez mejla')}</span></p>
    <ul class="stavke">
      ${stavka('uloga-frizer', 'zakazi', 'Uđi kao frizer')}
      ${stavka('odjavi-klijenta', 'odjava', 'Odjavi se')}
      ${stavka('pitaj-obrisi', 'kanta', 'Obriši nalog')}
    </ul>`;
}
