import { api } from './api.js';
import { kuponTekst } from './nagrade.js';
import * as telefon from './telefon.js';
import { DANI, birac, cena, danBroj, danDugo, danKratko, danSrednje, esc, ikona, mesec, minuta, potvrda, poruka, prviSlobodan, vreme, zatvoriList } from './zajednicko.js';

const naziv = (salon, id) => esc(salon.usluge.find((u) => u.id === id)?.naziv ?? 'Usluga');
const ime = (salon, id) => esc(salon.frizeri.find((f) => f.id === id)?.ime ?? 'Frizer');

/** Svaki frizer ima svoju fotografiju, po onome što najčešće radi. */
const foto = (salon, id) => ['sisanje', 'makaze', 'brijanje'][salon.frizeri.findIndex((f) => f.id === id) % 3] ?? 'sisanje';

/** Prvo slobodno mesto kod svakog frizera, istim redom kao u salonu. null znači da je sve popunjeno, a undefined da server nije odgovorio. */
export const prvaMesta = (salon, usluga) => Promise.all(salon.frizeri.map(async (f) => {
  const slobodno = await api(`/slobodno?frizer=${f.id}&usluga=${usluga}`).catch(() => null);
  if (!slobodno) return undefined;
  const dan = prviSlobodan(slobodno);
  return dan ? { dan, minut: slobodno[dan][0] } : null;
}));

/** odmah: dodir vodi pravo na prvo slobodno mesto, a inače na izbor vremena kod tog frizera. */
export const frizeri = (salon, usluga, mesta, odmah) => `
  <ul class="frizeri">${salon.frizeri.map((f, i) => {
    const m = mesta[i];
    return `<li><button class="foto ${foto(salon, f.id)}" data-akcija="zakazi-odavde" data-kuda="#/zakazi/${usluga}/${f.id}${odmah && m ? `/${m.dan}/${m.minut}` : ''}">
      <span><b>${esc(f.ime)}</b>${esc(f.opis)}</span>
      <span class="mesto">${m ? `<i>${danSrednje(m.dan, salon.danas)}</i><b>${vreme(m.minut)}</b>` : m === null ? 'popunjeno' : ''}</span></button></li>`;
  }).join('')}</ul>`;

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
    ${sledeci ? `
      <header class="scena ${foto(salon, sledeci.frizer)}">
        <h1>Vidimo se</h1><p class="sat">${vreme(sledeci.minut)}</p><p class="kada">${danDugo(sledeci.dan, salon.danas)}</p>
      </header>` : `<h1>Kad ti odgovara?</h1><p class="podnaslov">Prvo slobodno mesto za ${esc(salon.usluge[0].naziv.toLowerCase())}:</p>
      ${frizeri(salon, salon.usluge[0].id, await prvaMesta(salon, salon.usluge[0].id), true)}`}
    ${otkazani.map((t) => promena(t, `${ime(salon, t.frizer)} ne može da te primi: ${danDugo(t.dan, salon.danas)} u ${vreme(t.minut)}.`,
      `<a class="dugme" href="#/zakazi/${t.usluga}/${t.frizer}">Izaberi novi</a>`)).join('')}
    ${sledeci ? `
      <section aria-label="Sledeći termin">
        ${pomeren(sledeci, salon)}
        <dl class="podaci">
          <div><dt>Usluga</dt><dd>${naziv(salon, sledeci.usluga)}</dd></div>
          <div><dt>Trajanje</dt><dd>${minuta(sledeci.trajanje)}</dd></div>
          <div><dt>Frizer</dt><dd>${ime(salon, sledeci.frizer)}</dd></div>
          <div><dt>Cena</dt><dd>${cena(sledeci.cena)}</dd></div>
          <div><dt>Gde</dt><dd>${esc(salon.adresa)}</dd></div>
        </dl>
        <div class="red"><button class="dugme tiho" data-akcija="pitaj-otkazi" data-id="${sledeci.id}">Otkaži</button>
          <a class="dugme" href="#/zakazi">Zakaži još jedan</a></div>
      </section>` : '<a class="dugme" href="#/zakazi">Izaberi uslugu i vreme</a>'}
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

export async function zakazi({ salon, delovi: [, usluga, frizer, hDan, hMinut], sveze }) {
  const u = salon.usluge.find((x) => x.id === usluga);
  const f = salon.frizeri.find((x) => x.id === frizer);

  if (!u) return koraci(0, [], `
    <ul class="usluge">${salon.usluge.map((x) => `
      <li><a href="#/zakazi/${x.id}"><i class="foto"></i>
        <span><b>${esc(x.naziv)}</b>${esc(x.opis)}</span><span class="cena"><b>${cena(x.cena)}</b>${minuta(x.trajanje)}</span></a></li>`).join('')}</ul>`);

  const izabranaUsluga = [u.naziv, `${minuta(u.trajanje)}, ${cena(u.cena)}`, '#/zakazi'];
  if (!f) return koraci(1, [izabranaUsluga], frizeri(salon, u.id, await prvaMesta(salon, u.id)));

  const kljuc = [u.id, f.id, hDan, hMinut].join('/');
  if (izbor.kljuc !== kljuc || sveze) {
    const [slobodno, moj] = await Promise.all([
      api(`/slobodno?frizer=${f.id}&usluga=${u.id}`), api('/moji/nalog', { uloga: 'klijent' })]);
    const kuponi = moj.kuponi.filter((k) => k.usluga === u.id); // najveći popust je prvi
    const isti = izbor.kljuc === kljuc && slobodno[izbor.dan]?.length;
    const ponudjen = !isti && slobodno[hDan]?.includes(Number(hMinut)); // došao je sa kartice "prvo slobodno"
    izbor = { kljuc, slobodno, dan: isti ? izbor.dan : ponudjen ? hDan : prviSlobodan(slobodno), minut: ponudjen ? Number(hMinut) : null, usluga: u.id, frizer: f.id,
      kuponi, kupon: kuponi[0]?.id ?? null };
  }
  const { slobodno, dan, minut, kuponi } = izbor;
  const popust = kuponi.find((k) => k.id === izbor.kupon)?.popust ?? 0;
  const zaPlacanje = cena(Math.floor((u.cena * (100 - popust)) / 100));
  return `
    ${koraci(2, [izabranaUsluga, [f.ime, f.opis, `#/zakazi/${u.id}`]], `
    ${dan ? birac(slobodno, dan, minut, salon.danas) : `
      <section class="prazno"><h2>Sve je popunjeno</h2><p>${esc(f.ime)} nema slobodnih mesta u narednih mesec dana. Probaj kod drugog frizera.</p></section>`}
    ${kuponi.length ? `<label class="kupon">Kupon<select data-izbor="kupon">
      ${kuponi.map((k) => `<option value="${k.id}" ${k.id === izbor.kupon ? 'selected' : ''}>${kuponTekst(k)}</option>`).join('')}
      <option value="" ${izbor.kupon ? '' : 'selected'}>Sačuvaj za drugi put</option></select></label>` : ''}`)}
    <div class="dno">
      <p><b>${minut == null ? 'Izaberi vreme' : `${danSrednje(dan, salon.danas)}, ${vreme(minut)}`}</b><span>${popust ? `<s>${cena(u.cena)}</s> ` : ''}${zaPlacanje}</span></p>
      <button class="dugme" data-akcija="zakazi" ${minut == null ? 'disabled' : ''}>Zakaži</button>
    </div>`;
}

const KORACI = ['Šta radimo?', 'Kod koga?', 'Kad ti odgovara?'];
const KASNIJE = ['Usluga', 'Frizer', 'Dan i vreme'];

/** gotovi: [naslov, opis, adresa za promenu] za svaki završen korak. Otvoren je samo korak na redu. */
const koraci = (sada, gotovi, sadrzaj) => `
  <h1>Zakaži termin</h1>
  <ol class="koraci">${KORACI.map((pitanje, i) => {
    if (i < sada) return `<li class="gotov"><a href="${gotovi[i][2]}"><i>${ikona('kvacica')}</i><span><b>${esc(gotovi[i][0])}</b>${esc(gotovi[i][1])}</span><u>Promeni</u></a></li>`;
    if (i > sada) return `<li class="kasnije"><i>${i + 1}</i>${KASNIJE[i]}</li>`;
    return `<li class="otvoren" aria-current="step"><h2><i>${i + 1}</i>${pitanje}</h2>${sadrzaj}</li>`;
  }).join('')}</ol>`;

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
  const stavka = (akcija, znak, tekst) => `<li><button data-akcija="${akcija}">${ikona(znak)}${tekst}</button></li>`;
  return `
    <header class="scena makaze niska"><h1>${esc(salon.naziv)}</h1>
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
