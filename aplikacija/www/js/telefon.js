// Veza sa Android delom (Obavestenja.java). U pregledaču ništa od ovoga ne postoji, pa se tiho preskače.
import { Capacitor, registerPlugin } from '../lib/capacitor-core.js';
import { api, nalog } from './api.js';

export const uTelefonu = Capacitor.isNativePlatform();
const Obavestenja = registerPlugin('Obavestenja');
const App = registerPlugin('App');

export function pokreni(osvezi) {
  if (!uTelefonu) return;
  // Firebase ume da promeni oznaku telefona, pa se serveru javlja svaki put kad stigne.
  Obavestenja.addListener('telefon', ({ token }) => {
    if (nalog.klijent) api('/moji/telefon', { metoda: 'PUT', telo: { token }, uloga: 'klijent' }).catch(() => {});
  });
  Obavestenja.addListener('promena', osvezi);
  App.addListener('backButton', ({ canGoBack }) => {
    const list = document.getElementById('list');
    if (list.open) list.close();
    else if (canGoBack && !['#/termini', '#/raspored', '#/'].includes(location.hash)) history.back();
    else App.exitApp();
  });
  if (nalog.klijent) prijavi();
}

/** Javlja serveru gde da šalje obaveštenja, ako je dozvola već data. */
function prijavi() { Obavestenja.prijavi().catch(() => {}); }

/** Traži dozvolu tek posle prvog zakazivanja, kad je jasno čemu služi. */
export async function ukljuci() {
  if (!uTelefonu) return true;
  const { dozvoljeno } = await Obavestenja.trazi();
  if (dozvoljeno) prijavi();
  return dozvoljeno;
}

/** Otvara Android meni za deljenje. Vraća false kad ga nema, pa se tekst kopira. */
export async function podeli(tekst) {
  if (!uTelefonu) return false;
  await Obavestenja.podeli({ tekst });
  return true;
}

/** Zamenjuje sve podsetnike u telefonu onim što je stvarno zakazano. */
export function podsetnici(termini) {
  if (uTelefonu) Obavestenja.podsetnici({ termini }).catch(() => {});
}
