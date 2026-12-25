import { Capacitor } from '../lib/capacitor-core.js';
import { SERVER } from './config.js';
import { poruka } from './zajednicko.js';

const osnova = Capacitor.isNativePlatform() ? SERVER : '';
export const adresaSajta = osnova || location.origin;

// Klijent i frizer se pamte odvojeno, pa se uloga menja bez ponovne prijave.
export const nalog = JSON.parse(localStorage.getItem('nalog') ?? '{}');
export function sacuvajNalog() { localStorage.setItem('nalog', JSON.stringify(nalog)); }

export class Greska extends Error {
  constructor(tekst, kod) { super(tekst); this.kod = kod; }
}

/** uloga: 'klijent' ili 'frizer' kad je potrebna prijava. */
export async function api(putanja, { metoda, telo, uloga } = {}) {
  const zaglavlja = {};
  if (telo) zaglavlja['Content-Type'] = 'application/json';
  if (uloga) zaglavlja.Authorization = `Bearer ${nalog[uloga]?.token ?? ''}`;

  // Besplatan server spava kad ga niko ne koristi, a buđenje traje oko minut.
  const budjenje = setTimeout(() => poruka('Server se budi. Prvo otvaranje može da potraje oko minut.', 60000), 3000);
  let odgovor;
  try {
    odgovor = await fetch(`${osnova}/api${putanja}`, {
      method: metoda ?? (telo ? 'POST' : 'GET'),
      headers: zaglavlja,
      body: telo && JSON.stringify(telo),
      signal: AbortSignal.timeout(90000),
    });
  } catch {
    throw new Greska('Nema veze sa serverom. Proveri internet i probaj ponovo.', 0);
  } finally {
    clearTimeout(budjenje);
    poruka('', 0, 'budjenje');
  }

  const tekst = await odgovor.text();
  let podaci = null;
  try { podaci = tekst ? JSON.parse(tekst) : null; } catch { /* nije JSON, koristi se opšta poruka ispod */ }
  if (odgovor.ok) return podaci;
  if (odgovor.status === 401 && uloga) {
    delete nalog[uloga];
    sacuvajNalog();
  }
  throw new Greska(podaci?.poruka
    ?? (odgovor.status === 429 ? 'Previše pokušaja. Sačekaj minut.' : 'Nešto nije u redu na serveru. Probaj ponovo.'), odgovor.status);
}
