import { adresaSajta, api } from './api.js';
import * as telefon from './telefon.js';
import { esc, ikona, otvoriList, potvrda, poruka, zatvoriList } from './zajednicko.js';

const RAZLOG = { pecati: 'Za punu karticu', preporuka: 'Jer je drugar došao po tvojoj preporuci', drugar: 'Dobrodošlica uz kod drugara' };
export const kuponTekst = (k) => (k.popust === 100 ? 'Besplatno' : `${k.popust}% popusta`);

/** Kartica sa pečatima. Poslednji krug je besplatno šišanje. */
export const pecati = (skupljeno, ukupno) => `
  <div class="pecati" aria-hidden="true">
    ${Array.from({ length: ukupno }, (_, i) => `<span class="${i < skupljeno ? 'pun' : ''}">${i < skupljeno ? ikona('zakazi') : i + 1}</span>`).join('')}
    <span class="gratis"><b>gratis</b></span>
  </div>`;

let mojKod;

export async function ekran({ salon }) {
  const n = await api('/moji/nalog', { uloga: 'klijent' });
  mojKod = n.kod;
  const p = salon.nagrade;
  const usluga = esc(salon.usluge.find((u) => u.id === p.usluga).naziv.toLowerCase());
  const jos = p.pecata - n.pecata;

  return `
    <h1>${jos === 1 ? 'Još jedna poseta do besplatnog šišanja' : `Još ${jos} do besplatnog šišanja`}</h1>
    <section class="kartica" aria-label="Kartica: ${n.pecata} od ${p.pecata} poseta">
      ${pecati(n.pecata, p.pecata)}
      <p>Poseta se upisuje oko dva sata posle termina. Otkazani i propušteni termini se ne računaju.</p>
    </section>

    <h2>Tvoji kuponi</h2>
    ${n.kuponi.length ? `<ul class="lista">${n.kuponi.map((k) => `
      <li><div><b>${kuponTekst(k)}: ${usluga}</b><span>${RAZLOG[k.vrsta] ?? ''}</span></div>
      <a class="malo" href="#/zakazi/${k.usluga}">Iskoristi</a></li>`).join('')}</ul>`
      : '<p class="napomena">Još nemaš kupone. Dobijaš ih za punu karticu i za drugare koje dovedeš.</p>'}

    <h2>Dovedi drugara</h2>
    <p>Drugar dobija ${p.drugarPopust}% na prvo ${usluga}, a ti ${p.preporukaPopust}% kad dođe na svoj prvi termin.</p>
    <p class="kod" aria-label="Tvoj kod: ${n.kod.split('').join(' ')}">${esc(n.kod)}</p>
    <button class="dugme" data-akcija="podeli">Podeli kod</button>
    ${n.dovedeno ? `<p class="napomena">Do sada je došlo po tvojoj preporuci: ${n.dovedeno}.</p>` : ''}
    ${n.mozePreporuka ? `
      <form data-forma="preporuka">
        <h2>Imaš kod od drugara?</h2>
        <label>Kod<input name="preporuka" autocapitalize="characters" autocomplete="off" maxlength="12" required></label>
        <button class="dugme tiho">Upiši kod</button>
      </form>` : ''}`;
}

export const akcije = {
  async podeli(_, { salon }) {
    const tekst = `Zakaži u salonu ${salon.naziv} uz moj kod ${mojKod} i dobijaš ${salon.nagrade.drugarPopust}% popusta. ${adresaSajta}`;
    if (await telefon.podeli(tekst)) return;
    await navigator.clipboard.writeText(tekst);
    poruka('Poruka sa kodom je kopirana. Nalepi je drugaru.');
  },
};

// ---- Prijava: adresa → kod → ime. Google zamenjuje prva dva koraka, a ime se traži samo prvi put. ----

let prijava = {};

export function otvoriPrijavu() {
  prijava = {};
  otvoriList(`
    <h2 id="list-naslov">Prijavi se mejlom</h2>
    <form data-forma="mejl">
      <label>Mejl<input name="email" type="email" autocomplete="email" inputmode="email" required></label>
      <p class="napomena">Na mejl ti stižu kod za prijavu i obaveštenja o terminima. Lozinka nije potrebna.</p>
      <button class="dugme">Pošalji mi kod</button>
    </form>`);
}

const korakKod = () => otvoriList(`
  <h2 id="list-naslov">Upiši kod iz mejla</h2>
  <p>Poslat je na ${esc(prijava.email)}. Ako ga nema, pogledaj i neželjenu poštu.</p>
  <form data-forma="kod">
    <label>Kod<input name="kod" inputmode="numeric" autocomplete="one-time-code" pattern="\\s*[0-9]{6}\\s*" title="Šest cifara" maxlength="8" required></label>
    <button class="dugme">Prijavi se</button>
  </form>`);

const korakIme = (salon, ime) => otvoriList(`
  <h2 id="list-naslov">${salon.probni ? 'Još samo ime' : 'Još ime i broj'}</h2>
  <form data-forma="ime">
    <label>Ime<input name="ime" autocomplete="given-name" value="${esc(ime)}" minlength="2" maxlength="40" required></label>
    ${salon.probni
      ? '<p class="napomena">Ovo je probni salon. Ime vide i drugi koji ga isprobavaju, pa može i izmišljeno. Mejl ne vidi niko.</p>'
      : '<label>Broj telefona<input name="telefon" type="tel" autocomplete="tel" required></label>'}
    <label>Kod od drugara, ako ga imaš<input name="preporuka" autocapitalize="characters" autocomplete="off" maxlength="12"></label>
    <button class="dugme">Napravi nalog</button>
  </form>`);

/** Vraća podatke za prijavu kad je gotova, ili null dok ima još koraka. */
export const forme = {
  async mejl({ email }) {
    await api('/prijava/kod', { telo: { email } });
    prijava = { email };
    korakKod();
    return null;
  },
  async kod({ kod }, salon) {
    prijava.kod = kod.trim();
    return zavrsi(await api('/prijava', { telo: prijava }), salon);
  },
  async ime(polja, salon) {
    return zavrsi(await api(prijava.google ? '/prijava/google' : '/prijava', { telo: { ...prijava, ...polja } }), salon);
  },
};

export async function google(potvrda, salon) {
  prijava = { google: potvrda };
  return zavrsi(await api('/prijava/google', { telo: prijava }), salon);
}

function zavrsi(odgovor, salon) {
  if (!odgovor.nov) return odgovor;
  korakIme(salon, odgovor.ime);
  return null;
}

export const gost = () => api('/gost', { telo: { ime: 'Gost' } });

export function pitajBrisanje() {
  potvrda({
    naslov: 'Brišeš nalog?', tekst: 'Brišu se ime, mejl, kuponi i pečati, a zakazani termini se otkazuju. Ovo ne može da se vrati.',
    dugme: 'Obriši nalog', akcija: 'obrisi-nalog', id: '',
  });
}

export async function obrisiNalog() {
  zatvoriList();
  await api('/moji/nalog', { metoda: 'DELETE', uloga: 'klijent' });
}
