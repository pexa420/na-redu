# Na redu

Android aplikacija za zakazivanje u berbernici. Klijent bira uslugu, frizera i slobodan termin, a frizer vodi raspored sa svog telefona. Kad frizer pomeri termin, klijentu odmah stiže obaveštenje, a podsetnik se sam pomera na novo vreme. Posete donose besplatno šišanje, a preporuke popust.

*An Android booking app for a barbershop with a C# / ASP.NET Core server. Double bookings are prevented by a database key, and reminders move by themselves when the barber reschedules. Google or passwordless email login, loyalty card and referral coupons. UI in Serbian.*

**Isprobaj:** [na-redu.onrender.com](https://na-redu.onrender.com). Posle pauze se prvi put otvara oko minut, jer besplatan server spava.

| Početak | Klijent | Nagrade | Frizer |
|---|---|---|---|
| ![Početni ekran](slike/pocetak.jpg) | ![Pomeren termin](slike/klijent.jpg) | ![Kartica i kuponi](slike/nagrade.jpg) | ![Raspored za dan](slike/frizer.jpg) |

Salon je izmišljen. Naziv, usluge, cene, frizeri, radno vreme i pravila nagrada menjaju se u [salon.json](server/salon.json), bez izmene koda.

## Šta zna

**Klijent**
- još pre prijave vidi cene i prvo slobodno mesto kod svakog frizera, a dodir vodi pravo na taj termin
- prijavljuje se Google nalogom ili kodom iz mejla, bez lozinke, a na mejl mu stižu i sve promene termina
- bira uslugu, frizera, dan i vreme, a vidi samo ono što je stvarno slobodno
- dobija podsetnik dva sata pre termina, i bez interneta
- dobija obaveštenje kad frizer pomeri ili otkaže termin
- otkazuje termin, a mesto se odmah oslobađa za druge
- posle pet poseta dobija besplatno šišanje
- deli svoj kod: drugar dobija 20% na prvo šišanje, a on 50% kad drugar stvarno dođe
- briše nalog i sve lične podatke

**Frizer**
- vidi raspored po danima i ukupnu vrednost zakazanih termina
- pomera i otkazuje termine
- dodaje pauze i slobodne dane
- označava ko nije došao

## Kako je rešeno

**Dvoje ne mogu da uzmu isti termin.** Dan je podeljen na korake od 15 minuta, a svaki zauzet korak je jedan red u tabeli sa ključem *(frizer, dan, minut)*. Kad dvoje kliknu u istom trenutku, baza odbija drugi upis i ceo termin se poništava. Provera pre upisa ne bi bila dovoljna, jer oba zahteva mogu da vide slobodno mesto pre nego što ga bilo koji zauzme. Pauze koriste isti ključ, pa ne mogu da se preklope sa terminima. [Test](testovi/ZakazivanjeTest.cs) šalje 30 zahteva odjednom i traži da prođe tačno jedan.

**Podsetnik prati termin.** Server šalje Firebase poruku koju telefon obrađuje i kad je aplikacija zatvorena: prikaže obaveštenje i odmah prebaci podsetnik na novo vreme. Bez toga bi klijent dobio podsetnik za stari termin. Kod je u [Poruke.java](aplikacija/android/app/src/main/java/rs/naredu/app/Poruke.java) i [Podsetnik.java](aplikacija/android/app/src/main/java/rs/naredu/app/Podsetnik.java).

**Nagrada se dobija samo za posetu koja se desila.** Termin se obračunava dva sata posle kraja, ako nije otkazan i ako frizer nije označio da klijent nije došao. Svaki kupon ima jedinstven izvor (na primer *preporuka:42*), pa ista zasluga ne može da donese dva kupona ni kad se obračun pokrene više puta odjednom. Kad se termin otkaže, iskorišćen kupon ponovo važi. [Testovi za nagrade](testovi/NagradeTest.cs)

**Prijava nema lozinku koja može da procuri.** Kod iz mejla važi 10 minuta, jednom i uz najviše pet pokušaja, a u bazi su samo heševi koda i prijave. Prijava preko Google-a otvara isti nalog kao i mejl, ali samo kad Google garantuje da je adresa i dalje njegova (Gmail ili firma na Google-u). Potpis, rok i namenu Google-ove potvrde proverava server ([Google.cs](server/Google.cs)).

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
dotnet run -- --DEMO=1 --POSTA=konzola --urls=http://localhost:8830
```

Otvori `http://localhost:8830`. U probnom salonu frizer ulazi bez lozinke, a klijent može i bez naloga.

Testovi:

```powershell
dotnet test testovi
```

APK (potrebni su JDK 21 i Android SDK; adresa servera je u `aplikacija/www/js/config.js`):

```powershell
powershell -File napravi-apk.ps1
```

Proba na telefonu bez servera na internetu: uključi *USB debugging*, poveži telefon kablom i pokreni server kao gore, pa:

```powershell
powershell -File napravi-apk.ps1 -Proba
adb install -r NaRedu-proba.apk
adb reverse tcp:8830 tcp:8830
```

## Podešavanja servera

| Promenljiva | Čemu služi |
|---|---|
| `DEMO=1` | probni salon: izmišljeni termini, frizer ulazi bez lozinke, broj telefona se ne traži |
| `DATABASE_URL` | Postgres adresa; bez nje se koristi SQLite |
| `FIREBASE_KLJUC` | sadržaj JSON ključa Firebase servisnog naloga; bez njega nema push obaveštenja |
| `BREVO_KLJUC`, `POSTA_OD` | API ključ servisa Brevo i potvrđena adresa pošiljaoca; bez njih nema prijave mejlom |
| `RENDER_EXTERNAL_URL` | adresa sajta za dugme u mejlovima; Render je upisuje sam |
| `GOOGLE_KLIJENT` | javna oznaka (*Client ID* tipa *Web application*) iz Google Cloud konzole; bez nje dugme javlja da prijava nije podešena |
| `POSTA=konzola` | samo za rad na računaru: mejlovi se ispisuju u konzoli |
| `LOZINKA_MARKO`, `LOZINKA_JELENA`... | lozinka za svakog frizera kad `DEMO` nije uključen |

Za Google prijavu se u istom Google Cloud projektu prave dve oznake: *Web application* (kao *redirect URI* upisuje se adresa servera sa kosom crtom na kraju) i *Android* (paket `rs.naredu.app` i SHA-1 ključa kojim je APK potpisan). Tajni ključ nije potreban.

Za push u aplikaciji potreban je i `aplikacija/android/app/google-services.json` iz Firebase konzole. Nijedan od ta dva fajla nije u ovom repozitorijumu.

## Ograničenja

- Broj telefona se ne potvrđuje, jer SMS košta.
- Besplatno slanje mejlova je ograničeno na 300 dnevno, a mejl koji ne uspe da se pošalje ne šalje se ponovo.
- Nagrade se obračunavaju dok server radi, pa posle uspavljivanja stignu tek kad se probudi.
- Besplatan server se uspava posle 15 minuta bez poseta, pa prvo otvaranje može da potraje oko minut.
- Neki telefoni zbog štednje baterije kasne sa obaveštenjima.
