# Na redu

Android aplikacija za zakazivanje u berbernici. Klijent bira uslugu, frizera i slobodan termin, a frizer vodi raspored sa svog telefona. Kad frizer pomeri termin, klijentu odmah stiže obaveštenje, a podsetnik se sam pomera na novo vreme.

*An Android booking app for a barbershop with a C# / ASP.NET Core server. Double bookings are prevented by a database key, and reminders move by themselves when the barber reschedules. UI in Serbian.*

| Početak | Klijent | Frizer |
|---|---|---|
| ![Početni ekran](slike/pocetak.jpg) | ![Pomeren termin](slike/klijent.jpg) | ![Raspored za dan](slike/frizer.jpg) |

Salon je izmišljen, kao i termini u njemu. Naziv, usluge, cene, frizeri i radno vreme menjaju se u [salon.json](server/salon.json), bez izmene koda.

## Šta zna

**Klijent**
- bira uslugu, frizera, dan i vreme, a vidi samo ono što je stvarno slobodno
- dobija podsetnik dva sata pre termina, i bez interneta
- dobija obaveštenje kad frizer pomeri ili otkaže termin
- otkazuje termin, a mesto se odmah oslobađa za druge

**Frizer**
- vidi raspored po danima i ukupnu vrednost zakazanih termina
- pomera i otkazuje termine
- dodaje pauze i slobodne dane

## Kako je rešeno

**Dvoje ne mogu da uzmu isti termin.** Dan je podeljen na korake od 15 minuta, a svaki zauzet korak je jedan red u tabeli sa ključem *(frizer, dan, minut)*. Kad dvoje kliknu u istom trenutku, baza odbija drugi upis i ceo termin se poništava. Provera pre upisa ne bi bila dovoljna, jer oba zahteva mogu da vide slobodno mesto pre nego što ga bilo koji zauzme. Pauze koriste isti ključ, pa ne mogu da se preklope sa terminima. [Test](testovi/ZakazivanjeTest.cs) šalje 30 zahteva odjednom i traži da prođe tačno jedan.

**Podsetnik prati termin.** Server šalje Firebase poruku koju telefon obrađuje i kad je aplikacija zatvorena: prikaže obaveštenje i odmah prebaci podsetnik na novo vreme. Bez toga bi klijent dobio podsetnik za stari termin. Kod je u [Poruke.java](aplikacija/android/app/src/main/java/rs/naredu/app/Poruke.java) i [Podsetnik.java](aplikacija/android/app/src/main/java/rs/naredu/app/Podsetnik.java).

**Vreme je uvek beogradsko**, bez obzira na to gde server radi. Telefon dobija tačan trenutak, pa podsetnik radi i u drugoj vremenskoj zoni.

## Delovi

| Folder | Šta je |
|---|---|
| `server/` | ASP.NET Core API, EF Core, SQLite na računaru, a Postgres na internetu |
| `testovi/` | xUnit testovi protiv pravog servera u memoriji |
| `aplikacija/www/` | ekrani: HTML, CSS i JavaScript, bez frejmvorka |
| `aplikacija/android/` | Android deo (Capacitor) i obaveštenja u Javi |

## Pokretanje

Potrebni su .NET 9 SDK i Node.js.

```powershell
cd aplikacija; npm ci; npm run lib; cd ../server
dotnet run -- --DEMO=1 --urls=http://localhost:8830
```

Otvori `http://localhost:8830`. U probnom salonu frizer ulazi bez lozinke.

Testovi:

```powershell
dotnet test testovi
```

APK (potrebni su JDK 21 i Android SDK; adresa servera je u `aplikacija/www/js/config.js`):

```powershell
powershell -File napravi-apk.ps1
```

## Podešavanja servera

| Promenljiva | Čemu služi |
|---|---|
| `DEMO=1` | probni salon: izmišljeni termini, frizer ulazi bez lozinke, broj telefona se ne traži |
| `DATABASE_URL` | Postgres adresa; bez nje se koristi SQLite |
| `FIREBASE_KLJUC` | sadržaj JSON ključa Firebase servisnog naloga; bez njega nema push obaveštenja |
| `LOZINKA_MARKO`, `LOZINKA_JELENA`... | lozinka za svakog frizera kad `DEMO` nije uključen |

Za push u aplikaciji potreban je i `aplikacija/android/app/google-services.json` iz Firebase konzole. Nijedan od ta dva fajla nije u ovom repozitorijumu.

## Ograničenja

- Broj telefona se ne potvrđuje, jer SMS košta.
- Nalog je vezan za telefon: posle brisanja aplikacije klijent ne vidi ranije termine.
- Besplatan server se uspava posle 15 minuta bez poseta, pa prvo otvaranje može da potraje oko minut.
- Neki telefoni zbog štednje baterije kasne sa obaveštenjima.
