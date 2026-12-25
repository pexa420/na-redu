// Veza sa Android delom (Obavestenja.java). U pregledaču ništa od ovoga ne postoji, pa se tiho preskače.
import { Capacitor, registerPlugin } from '../lib/capacitor-core.js';
import { Greska, api, nalog } from './api.js';

export const uTelefonu = Capacitor.isNativePlatform();
const Obavestenja = registerPlugin('Obavestenja');
const App = registerPlugin('App');
const GooglePrijava = registerPlugin('GooglePrijava');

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
export function prijavi() { if (uTelefonu) Obavestenja.prijavi().catch(() => {}); }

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

/** Posle odjave Google ponovo nudi izbor naloga. */
export function odjaviGoogle() { if (uTelefonu) GooglePrijava.odjavi().catch(() => {}); }

/** Zamenjuje sve podsetnike u telefonu onim što je stvarno zakazano. */
export function podsetnici(termini) {
  if (uTelefonu) Obavestenja.podsetnici({ termini }).catch(() => {});
}

/**
 * Prijava preko Google-a. Telefon odmah vraća potvrdu za server, a null znači da je korisnik odustao.
 * Pregledač odlazi na Google-ovu stranicu, pa potvrda stiže pri sledećem otvaranju (povratakSaGooglea).
 */
export async function google(klijent) {
  if (!klijent) throw new Greska('Prijava preko Google-a još nije podešena. Nastavi na drugi način.', 0);
  if (uTelefonu) {
    try { return (await GooglePrijava.prijavi({ klijent }))?.potvrda; } catch {
      throw new Greska('Google prijava nije uspela. Probaj ponovo ili nastavi mejlom.', 0);
    }
  }
  const broj = crypto.randomUUID();
  sessionStorage.setItem('google', broj);
  location.assign(`https://accounts.google.com/o/oauth2/v2/auth?${new URLSearchParams({
    client_id: klijent, redirect_uri: `${location.origin}/`, response_type: 'id_token', scope: 'openid email profile',
    nonce: broj, state: broj, prompt: 'select_account',
  })}`);
  return null;
}

export function povratakSaGooglea() {
  const p = new URLSearchParams(location.hash.slice(1));
  if (!p.has('state')) return {};
  history.replaceState(null, '', location.pathname); // potvrda ne sme da ostane u istoriji
  const broj = sessionStorage.getItem('google');
  sessionStorage.removeItem('google');
  if (p.has('error')) return { greska: 'Prijava preko Google-a je prekinuta.' };
  // Bez ove provere bi neko linkom mogao da te prijavi na svoj nalog.
  try {
    const potvrda = p.get('id_token');
    const telo = JSON.parse(atob(potvrda.split('.')[1].replace(/-/g, '+').replace(/_/g, '/')));
    if (broj && p.get('state') === broj && telo.nonce === broj) return { potvrda };
  } catch { /* oštećena potvrda, ista poruka kao ispod */ }
  return { greska: 'Google prijava nije uspela. Probaj ponovo.' };
}
