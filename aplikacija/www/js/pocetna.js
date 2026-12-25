// Početna strana: salon, prva slobodna mesta i cenovnik, pre bilo kakve prijave.
import { frizeri, prvaMesta } from './klijent.js';
import { pecati } from './nagrade.js';
import { DANI, G, cena, esc, minuta, vreme } from './zajednicko.js';

export async function pocetna({ salon, nalog }) {
  const p = salon.nagrade;
  const glavna = salon.usluge[0];
  const mesta = await prvaMesta(salon, glavna.id);
  const danUNedelji = (new Date(`${salon.danas}T12:00`).getDay() + 6) % 7;
  const sati = radnoVreme(salon);

  return `
    <header class="glava">
      <b class="znak">Na redu</b>
      <nav aria-label="Delovi strane">${[['usluge', 'Usluge'], ['frizeri', 'Frizeri'], ['nagrade', 'Nagrade'], ['salon', 'Salon']].map(([id, ime]) =>
        `<button class="malo" data-akcija="skok" data-kuda="${id}">${ime}</button>`).join('')}</nav>
      <button class="malo" data-akcija="uloga-frizer">Ulaz za frizere</button>
    </header>

    <section class="uvod">
      <div class="foto sisanje"></div>
      <div class="tekst">
        <h1>Dođi kad <em>si na redu.</em></h1>
        <p>Izaberi frizera i vreme. Bez zvanja i bez čekanja u salonu.</p>
        ${nalog.klijent ? '<button class="dugme" data-akcija="uloga-klijent">Otvori moje termine</button>' : ulazi(salon)}
      </div>
    </section>

    <section class="deo" id="frizeri">
      <div class="uvodnik"><h2>Prvo slobodno mesto</h2><p>Za ${esc(glavna.naziv.toLowerCase())}, kod svakog frizera. Dodirni da ga uzmeš.</p></div>
      ${frizeri(salon, glavna.id, mesta, true)}
    </section>

    <section class="deo dvoje" id="usluge">
      <div class="uvodnik"><h2>Cenovnik</h2><p>Cena koju vidiš je cena koju plaćaš u salonu.</p></div>
      <ul class="cenovnik">${salon.usluge.map((u) => `
        <li><button data-akcija="zakazi-odavde" data-kuda="#/zakazi/${u.id}">
          <b>${esc(u.naziv)}</b><b>${cena(u.cena)}</b><span>${esc(u.opis)}</span><span>${minuta(u.trajanje)}</span></button></li>`).join('')}</ul>
    </section>

    <section class="scena brijanje siroka">
      <div class="tekst"><h2>Ako se nešto promeni, saznaš odmah.</h2>
        <p>Kad frizer pomeri termin, na telefon ti stiže novo vreme. Podsetnik dolazi dva sata ranije, i bez interneta.</p></div>
      <div class="obavestenje" aria-hidden="true"><img src="znak.svg" alt=""><div><b>Termin je pomeren</b><span>Novo vreme: ${vreme(870)}. Bio je u ${vreme(840)}.</span></div></div>
    </section>

    <section class="deo dvoje" id="nagrade">
      <div class="uvodnik"><h2>Posle ${p.pecata} dolazaka, šišanje je besplatno.</h2>
        <p>Dovedeš li drugara, on dobija ${p.drugarPopust}% na prvo šišanje, a ti ${p.preporukaPopust}% kad dođe.</p></div>
      ${pecati(p.pecata, p.pecata)}
    </section>

    <section class="deo dvoje" id="salon">
      <div class="uvodnik"><h2>${esc(salon.adresa)}</h2>
        <p><a href="tel:${esc(salon.telefon.replace(/\s/g, ''))}">${esc(salon.telefon)}</a></p>
        <button class="dugme" data-akcija="zakazi-odavde" data-kuda="#/zakazi">Zakaži termin</button></div>
      <dl class="sati">${DANI.map((d, i) => `<div ${i === danUNedelji ? 'class="danas"' : ''}><dt>${d}</dt><dd>${sati[i] ?? 'zatvoreno'}</dd></div>`).join('')}</dl>
    </section>

    <footer class="podnozje"><span>${esc(salon.naziv)}</span><a class="malo" href="privatnost.html">Privatnost</a></footer>`;
}

/** Načini prijave. Isti su na početnoj i u listu koji se otvori kad neko dodirne termin. */
export const ulazi = (salon) => `
  <button class="dugme google" data-akcija="google">${G}Nastavi preko Google-a</button>
  ${salon.mejl ? '<button class="dugme tiho" data-akcija="mejl">Nastavi mejlom</button>' : ''}
  ${salon.probni ? '<button class="dugme tiho" data-akcija="gost">Razgledaj kao gost</button><p class="napomena">Ovo je probni salon, ništa nije stvarno.</p>' : ''}`;

/** Salon je otvoren dok bar jedan frizer radi. Vremena su "09:00-17:00", pa se porede kao tekst. */
function radnoVreme(salon) {
  return DANI.map((_, i) => {
    const smene = salon.frizeri.map((f) => f.radnoVreme[i + 1]?.split('-')).filter(Boolean);
    if (!smene.length) return null;
    return `${smene.map((s) => s[0]).sort()[0]} – ${smene.map((s) => s[1]).sort().at(-1)}`;
  });
}
