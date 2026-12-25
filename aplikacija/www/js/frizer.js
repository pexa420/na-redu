import { api } from './api.js';
import { birac, cena, danBroj, danDugo, danKratko, esc, minuta, otvoriList, pomeriDan, potvrda, poruka, prviSlobodan, vreme, zatvoriList } from './zajednicko.js';

const VISINA = 1.8; // piksela po minutu
const frizer = { uloga: 'frizer' };

let dan = null;
let podaci = null;
let pomeranje = {};

const naziv = (salon, id) => esc(salon.usluge.find((u) => u.id === id)?.naziv ?? 'Usluga');

// ---- Raspored za dan ----

export async function raspored({ salon, nalog }) {
  if (!dan || dan < salon.danas) dan = salon.danas;
  podaci = await api(`/raspored/?dan=${dan}`, frizer);
  const { smena, blokade } = podaci;
  const zakazani = podaci.termini.filter((t) => t.status === 'zakazan');
  const otkazani = podaci.termini.filter((t) => t.status !== 'zakazan');
  const f = salon.frizeri.find((x) => x.id === nalog.frizer.frizer);
  const ukupno = zakazani.reduce((z, t) => z + t.cena, 0);

  return `
    <header class="vrh"><h1>${esc(f.ime)}, ${danDugo(dan, salon.danas)}</h1>
      <p class="podnaslov">${zakazani.length ? `Zakazano: ${zakazani.length}, ukupno ${cena(ukupno)}` : 'Nema zakazanih termina'}</p></header>
    <div class="dani" role="group" aria-label="Dan">${Array.from({ length: 14 }, (_, i) => pomeriDan(salon.danas, i)).map((d) => `
      <button data-akcija="dan" data-dan="${d}" aria-pressed="${d === dan}" aria-label="${danDugo(d, salon.danas)}">
        <span>${d === salon.danas ? 'danas' : danKratko(d)}</span><b>${danBroj(d)}</b></button>`).join('')}</div>
    ${smena ? `
      <div class="osa" style="height:${(smena.do - smena.od) * VISINA}px">
        ${sati(smena)}
        ${blokade.map((b) => `
          <button class="pauza" style="${mesto(b.od, b.do - b.od, smena)}" data-akcija="pauza" data-id="${b.id}">
            ${b.ceoDan ? 'Slobodan dan' : 'Pauza'} <span>${vreme(b.od)}–${vreme(b.do)}</span></button>`).join('')}
        ${zakazani.map((t) => `
          <button class="termin${t.trajanje < 30 ? ' kratak' : ''}" style="${mesto(t.minut, t.trajanje, smena)}" data-akcija="termin" data-id="${t.id}">
            <b>${esc(t.klijent)}</b><span>${vreme(t.minut)} ${naziv(salon, t.usluga)}</span></button>`).join('')}
        ${dan === salon.danas && salon.sada > smena.od && salon.sada < smena.do
          ? `<div class="sada" style="top:${(salon.sada - smena.od) * VISINA}px" aria-hidden="true"></div>` : ''}
      </div>
      <button class="dugme tiho" data-akcija="nova-pauza">Dodaj pauzu ili slobodan dan</button>` : `
      <section class="prazno"><h2>Slobodan dan</h2><p>Po radnom vremenu tog dana ne radiš.</p></section>`}
    ${otkazani.length ? `<h2>Otkazano i propušteno</h2><ul class="lista">${otkazani.map((t) => `
      <li><div><b>${esc(t.klijent)}</b><span>${vreme(t.minut)} ${naziv(salon, t.usluga)}, ${t.status === 'nijeDosao' ? 'nije došao/la' : 'otkazano'}</span></div></li>`).join('')}</ul>` : ''}`;
}

const mesto = (od, trajanje, smena) => `top:${(od - smena.od) * VISINA}px;height:${trajanje * VISINA - 2}px`;
function sati(smena) {
  let html = '';
  for (let m = smena.od; m <= smena.do; m += 60) html += `<span class="puni-sat" style="top:${(m - smena.od) * VISINA}px">${vreme(m)}</span>`;
  return html;
}

// ---- Pomeranje ----

export async function pomeri({ salon, delovi: [, id], sveze }) {
  if (pomeranje.id !== id || sveze) {
    const slobodno = await api(`/raspored/termini/${id}/slobodno`, frizer);
    pomeranje = { id, slobodno, dan: slobodno[dan]?.length ? dan : prviSlobodan(slobodno), minut: null };
  }
  const p = pomeranje;
  return `
    <a class="nazad" href="#/raspored">Nazad</a><h1>Pomeri termin</h1>
    <p class="podnaslov">Klijent odmah dobija obaveštenje sa novim vremenom.</p>
    ${p.dan ? birac(p.slobodno, p.dan, p.minut, salon.danas) : '<section class="prazno"><h2>Nema slobodnih mesta</h2></section>'}
    <div class="dno"><button class="dugme" data-akcija="pomeri" ${p.minut == null ? 'disabled' : ''}>
      ${p.minut == null ? 'Izaberi novo vreme' : `Pomeri: ${danDugo(p.dan, salon.danas)} u ${vreme(p.minut)}`}</button></div>`;
}

export const akcije = {
  dan(d, { ekran }) {
    if (ekran === 'pomeri') { pomeranje.dan = d.dan; pomeranje.minut = null; } else dan = d.dan;
  },
  minut: (d) => { pomeranje.minut = Number(d.minut); },

  termin({ id }, { salon }) {
    const t = podaci.termini.find((x) => x.id === Number(id));
    const prosao = t.dan < salon.danas || (t.dan === salon.danas && t.minut <= salon.sada);
    otvoriList(`
      <h2 id="list-naslov">${esc(t.klijent)}</h2>
      <p>${naziv(salon, t.usluga)}, ${cena(t.cena)}<br>${danDugo(t.dan, salon.danas)}, ${vreme(t.minut)}–${vreme(t.minut + t.trajanje)} (${minuta(t.trajanje)})</p>
      ${t.kupon ? `<p class="napomena">Koristi kupon: ${t.kupon === 100 ? 'besplatno' : `${t.kupon}% popusta, već je uračunat`}.</p>` : ''}
      ${t.pomeren ? '<p class="napomena">Pomeren je, a klijent to još nije potvrdio.</p>' : ''}
      ${t.telefon ? `<a class="dugme" href="tel:${esc(t.telefon.replace(/[^\d+]/g, ''))}">Pozovi ${esc(t.telefon)}</a>` : ''}
      ${prosao ? (t.obracunat ? '' : `<button class="dugme opasno" data-akcija="nije-dosao" data-id="${t.id}">Klijent nije došao</button>`) : `
        <button class="dugme" data-akcija="idi" data-kuda="#/pomeri/${t.id}">Pomeri</button>
        <button class="dugme opasno" data-akcija="pitaj-otkazi" data-id="${t.id}">Otkaži termin</button>`}
      <button class="dugme tiho" data-akcija="zatvori">Zatvori</button>`);
  },

  async 'nije-dosao'({ id }, { osvezi }) {
    zatvoriList();
    await api(`/raspored/termini/${id}/nije-dosao`, { metoda: 'POST', ...frizer });
    await osvezi();
    poruka('Zabeleženo. Ova poseta se ne računa za nagrade.');
  },

  async pomeri(_, { idi, osvezi }) {
    const { id, minut } = pomeranje;
    try {
      await api(`/raspored/termini/${id}/pomeri`, { telo: { dan: pomeranje.dan, minut }, ...frizer });
    } catch (g) {
      if (g.kod === 409) await osvezi();
      throw g;
    }
    dan = pomeranje.dan;
    pomeranje = {};
    idi('#/raspored');
    poruka('Termin je pomeren.');
  },

  'pitaj-otkazi': ({ id }) => potvrda({
    naslov: 'Otkazuješ klijentu?', tekst: 'Klijent odmah dobija obaveštenje. Ako može drugo vreme, bolje je da pomeriš termin.',
    dugme: 'Otkaži termin', akcija: 'otkazi', id,
  }),
  async otkazi({ id }, { osvezi }) {
    zatvoriList();
    await api(`/raspored/termini/${id}/otkazi`, { metoda: 'POST', ...frizer });
    await osvezi();
    poruka('Termin je otkazan.');
  },

  'nova-pauza'(_, { salon }) {
    const { od, do: kraj } = podaci.smena;
    const opcije = (a, b, izabrano) => {
      let html = '';
      for (let m = a; m <= b; m += salon.korak) html += `<option value="${m}" ${m === izabrano ? 'selected' : ''}>${vreme(m)}</option>`;
      return html;
    };
    const sredina = od + Math.floor((kraj - od) / 120) * 60;
    otvoriList(`
      <h2 id="list-naslov">Pauza, ${danDugo(dan, salon.danas)}</h2>
      <form data-forma="pauza">
        <div class="red">
          <label>Od<select name="od">${opcije(od, kraj - salon.korak, sredina)}</select></label>
          <label>Do<select name="do">${opcije(od + salon.korak, kraj, sredina + 30)}</select></label>
        </div>
        <button class="dugme">Dodaj pauzu</button>
      </form>
      <button class="dugme tiho" data-akcija="slobodan-dan">Slobodan ceo dan</button>
      <button class="dugme tiho" data-akcija="zatvori">Nazad</button>`);
  },
  async 'slobodan-dan'(_, { osvezi }) {
    zatvoriList();
    await dodajPauzu({ od: 0, do: 0, ceoDan: true }, osvezi);
  },
  pauza: ({ id }) => potvrda({
    naslov: 'Ukloni pauzu?', tekst: 'Klijenti će odmah moći da zakažu u to vreme.', dugme: 'Ukloni', akcija: 'ukloni-pauzu', id,
  }),
  async 'ukloni-pauzu'({ id }, { osvezi }) {
    zatvoriList();
    await api(`/raspored/pauze/${id}`, { metoda: 'DELETE', ...frizer });
    await osvezi();
  },
};

export async function dodajPauzu(pauza, osvezi) {
  await api('/raspored/pauze', { telo: { dan, ceoDan: false, ...pauza }, ...frizer });
  await osvezi();
  poruka(pauza.ceoDan ? 'Dan je označen kao slobodan.' : 'Pauza je dodata.');
}

export function nalogEkran({ salon, nalog }) {
  const f = salon.frizeri.find((x) => x.id === nalog.frizer.frizer);
  return `
    <header class="vrh"><h1>${esc(f.ime)}</h1><p class="podnaslov">${esc(salon.naziv)}</p></header>
    <button class="dugme tiho" data-akcija="uloga-klijent">Uđi kao klijent</button>
    <button class="dugme tiho" data-akcija="odjavi-frizera">Odjavi se</button>`;
}

export function prijavaFrizera(salon) {
  otvoriList(`
    <h2 id="list-naslov">Ulaz za frizere</h2>
    <form data-forma="frizer">
      <label>Frizer<select name="frizer">${salon.frizeri.map((f) => `<option value="${f.id}">${esc(f.ime)}</option>`).join('')}</select></label>
      ${salon.probni
        ? '<p class="napomena">U probnom salonu lozinka nije potrebna.</p>'
        : '<label>Lozinka<input name="lozinka" type="password" autocomplete="current-password" required></label>'}
      <button class="dugme">Uđi</button>
    </form>`);
}
