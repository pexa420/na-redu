using System.Net.Mail;
using System.Security.Cryptography;
using System.Text;
using Microsoft.EntityFrameworkCore;

namespace NaRedu;

/// <summary>
/// Prijava bez lozinke: ko može da pročita kod iz mejla, ili mu Google potvrdi istu adresu, taj je vlasnik naloga.
/// </summary>
public class Nalozi(Baza baza, Salon salon, TimeProvider sat, IPosta posta, IGoogle google, Mejl mejl)
{
    const int NajvisePokusaja = 5;
    static readonly TimeSpan KodVazi = TimeSpan.FromMinutes(10);
    static readonly TimeSpan RazmakSlanja = TimeSpan.FromMinutes(1);

    DateTime Sada => sat.GetUtcNow().UtcDateTime;

    public async Task PosaljiKod(string? email)
    {
        var adresa = Adresa(email);
        var sada = Sada;
        if (await baza.Kodovi.AnyAsync(k => k.Email == adresa && k.Poslat > sada - RazmakSlanja))
            throw new Odbijeno(429, "Kod je upravo poslat. Pogledaj i neželjenu poštu, pa probaj ponovo za minut.");

        var kod = RandomNumberGenerator.GetInt32(1_000_000).ToString("000000");
        await baza.Kodovi.Where(k => k.Email == adresa || k.Poslat < sada - KodVazi).ExecuteDeleteAsync();
        baza.Kodovi.Add(new PrijavniKod { Email = adresa, KodHash = Hash(adresa + kod), Poslat = sada });
        try { await baza.SaveChangesAsync(); }
        catch (DbUpdateException e) when (Baza.VecPostoji(e)) { throw new Odbijeno(429, "Kod je upravo poslat."); }

        const string napomena = "Ako ga nisi tražio/la, slobodno zanemari ovaj mejl.";
        if (!await posta.Posalji(adresa, $"{kod} je tvoj kod za prijavu", $"Kod za prijavu: {kod}\n\nVaži 10 minuta. {napomena}",
                mejl.Html(new Pismo("Tvoj kod za prijavu", kod, "Važi 10 minuta", napomena, []))))
        {
            await baza.Kodovi.Where(k => k.Email == adresa).ExecuteDeleteAsync();
            throw new Odbijeno(502, "Mejl trenutno ne može da se pošalje. Probaj ponovo kasnije.");
        }
    }

    /// <summary>Vraća null kad je kod tačan, a nalog još ne postoji: tada treba poslati i ime.</summary>
    public async Task<(string Token, Klijent Klijent)?> Prijavi(string? email, string? kod, string? ime, string? telefon, string? preporuka, bool trebaTelefon)
    {
        var adresa = Adresa(email);
        var granica = Sada - KodVazi;
        // Pokušaj se broji pre provere, pa ni istovremeni zahtevi ne mogu da pogađaju više od pet puta.
        var ima = await baza.Kodovi.Where(k => k.Email == adresa && k.Poslat > granica && k.Pokusaja < NajvisePokusaja)
            .ExecuteUpdateAsync(s => s.SetProperty(k => k.Pokusaja, k => k.Pokusaja + 1));
        if (ima == 0) throw new Odbijeno(400, "Kod je istekao. Zatraži novi.");
        var hash = Hash(adresa + (kod?.Trim() ?? ""));
        if (!await baza.Kodovi.AnyAsync(k => k.Email == adresa && k.KodHash == hash)) throw new Odbijeno(400, "Kod nije tačan.");

        // Kod je tačan, pa greška u imenu ili preporuci ne troši pokušaje.
        await baza.Kodovi.Where(k => k.Email == adresa && k.KodHash == hash).ExecuteUpdateAsync(s => s.SetProperty(k => k.Pokusaja, 0));

        var klijent = await baza.Klijenti.FirstOrDefaultAsync(k => k.Email == adresa);
        if (klijent is null && ime is null) return null;

        await using var tx = await baza.Database.BeginTransactionAsync();
        if (await baza.Kodovi.Where(k => k.Email == adresa && k.KodHash == hash).ExecuteDeleteAsync() == 0)
            throw new Odbijeno(400, "Kod je već iskorišćen.");
        klijent ??= await Napravi(adresa, ime, telefon, preporuka, trebaTelefon);
        var token = await NovaSesija(klijentId: klijent.Id);
        await tx.CommitAsync();
        return (token, klijent);
    }

    /// <summary>Isti nalog kao kod prijave mejlom, jer ga određuje adresa. Bez tokena u odgovoru znači da nalog ne postoji i da treba poslati ime.</summary>
    public async Task<(string? Token, string? Ime)> PrijaviGoogle(string? potvrda, string? ime, string? telefon, string? preporuka, bool trebaTelefon)
    {
        var osoba = await google.Proveri(potvrda ?? "") ?? throw new Odbijeno(400, "Google prijava je istekla. Probaj ponovo.");
        // Tuđa adresa se na Google-u potvrđuje samo jednom, pa je mogla da promeni vlasnika.
        if (!osoba.Sigurna) throw new Odbijeno(400, "Za ovu adresu nastavi mejlom, da potvrdiš da je tvoja.");

        // shortcut: nalog određuje adresa, a ne Google-ov broj korisnika; dodati ga ako salon dobije klijente sa adresama firmi.
        var adresa = Adresa(osoba.Email);
        var klijent = await baza.Klijenti.FirstOrDefaultAsync(k => k.Email == adresa);
        if (klijent is null && ime is null) return (null, osoba.Ime);

        await using var tx = await baza.Database.BeginTransactionAsync();
        klijent ??= await Napravi(adresa, ime, telefon, preporuka, trebaTelefon);
        var token = await NovaSesija(klijentId: klijent.Id);
        await tx.CommitAsync();
        return (token, klijent.Ime);
    }

    async Task<Klijent> Napravi(string adresa, string? ime, string? telefon, string? preporuka, bool trebaTelefon)
    {
        var klijent = Novi(ime, telefon, trebaTelefon);
        klijent.Email = adresa;
        baza.Klijenti.Add(klijent);
        try { await baza.SaveChangesAsync(); }
        catch (DbUpdateException e) when (Baza.VecPostoji(e)) { throw new Odbijeno(409, "Nalog je upravo napravljen. Prijavi se ponovo."); }
        if (!string.IsNullOrWhiteSpace(preporuka)) await Preporuci(klijent.Id, preporuka);
        return klijent;
    }

    /// <summary>Probni nalog bez mejla, da aplikacija može odmah da se isproba.</summary>
    public async Task<(string Token, Klijent Klijent)> Gost(string? ime)
    {
        var klijent = Novi(ime, "", trebaTelefon: false);
        baza.Klijenti.Add(klijent);
        await baza.SaveChangesAsync();
        return (await NovaSesija(klijentId: klijent.Id), klijent);
    }

    /// <summary>Vezuje novog klijenta za onoga ko ga je doveo. Moguće samo pre prvog termina.</summary>
    public async Task Preporuci(int klijentId, string? kod)
    {
        var cist = (kod ?? "").Trim().ToUpperInvariant();
        var doveo = await baza.Klijenti.Where(k => k.Kod == cist).Select(k => (int?)k.Id).FirstOrDefaultAsync();
        if (doveo is null) throw new Odbijeno(400, "Kod za preporuku ne postoji. Proveri ga ili nastavi bez njega.");
        if (doveo == klijentId) throw new Odbijeno(400, "Svoj kod ne možeš da iskoristiš.");
        if (await baza.Termini.AnyAsync(t => t.KlijentId == klijentId)) throw new Odbijeno(409, "Kod za preporuku važi samo pre prvog zakazivanja.");
        if (await baza.Klijenti.Where(k => k.Id == klijentId && k.DoveoId == null)
                .ExecuteUpdateAsync(s => s.SetProperty(k => k.DoveoId, doveo)) == 0)
            throw new Odbijeno(409, "Kod za preporuku je već upisan.");
        baza.Kuponi.Add(new Kupon
        {
            KlijentId = klijentId, Izvor = $"drugar:{klijentId}", Popust = salon.Nagrade.DrugarPopust, UslugaId = salon.Nagrade.Usluga,
        });
        await baza.SaveChangesAsync();
    }

    public async Task<string> NovaSesija(int? klijentId = null, string? frizerId = null)
    {
        var token = Convert.ToHexString(RandomNumberGenerator.GetBytes(32));
        var sada = Sada;
        await baza.Sesije.Where(s => s.Istice < sada).ExecuteDeleteAsync();
        baza.Sesije.Add(new Sesija
        {
            TokenHash = Hash(token), KlijentId = klijentId, FrizerId = frizerId,
            Istice = sada.AddDays(frizerId is null ? 365 : 30),
        });
        await baza.SaveChangesAsync();
        return token;
    }

    /// <summary>Briše lične podatke. Prošli termini ostaju frizeru, ali bez imena, mejla i broja.</summary>
    public async Task Obrisi(int klijentId)
    {
        await using var tx = await baza.Database.BeginTransactionAsync();
        await baza.Sesije.Where(s => s.KlijentId == klijentId).ExecuteDeleteAsync();
        await baza.Kuponi.Where(k => k.KlijentId == klijentId).ExecuteDeleteAsync();
        await baza.Klijenti.Where(k => k.Id == klijentId).ExecuteUpdateAsync(s => s
            .SetProperty(k => k.Ime, "Obrisan nalog").SetProperty(k => k.Telefon, "")
            .SetProperty(k => k.Email, (string?)null).SetProperty(k => k.Kod, k => "obrisan-" + k.Id));
        await tx.CommitAsync();
    }

    static Klijent Novi(string? ime, string? telefon, bool trebaTelefon)
    {
        ime = ime?.Trim() ?? "";
        telefon = telefon?.Trim() ?? "";
        if (ime.Length is < 2 or > 40) throw new Odbijeno(400, "Upiši ime (2 do 40 slova).");
        if (!trebaTelefon) telefon = "";
        else if (telefon.Count(char.IsAsciiDigit) is < 8 or > 15 || telefon.Any(z => !char.IsAsciiDigit(z) && !" +/-()".Contains(z)))
            throw new Odbijeno(400, "Upiši ispravan broj telefona.");
        return new Klijent { Ime = ime, Telefon = telefon, Kod = NoviKod() };
    }

    /// <summary>Kod za preporuku, bez znakova koji se lako pomešaju (0 i O, 1 i I). Oko milijardu mogućnosti.</summary>
    public static string NoviKod() => RandomNumberGenerator.GetString("ABCDEFGHJKLMNPQRSTUVWXYZ23456789", 6);

    static string Adresa(string? email)
    {
        var a = email?.Trim().ToLowerInvariant() ?? "";
        if (a.Length > 200 || !MailAddress.TryCreate(a, out var m) || m.Address != a || !m.Host.Contains('.'))
            throw new Odbijeno(400, "Upiši ispravnu mejl adresu.");
        return a;
    }

    public static string Hash(string tekst) => Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(tekst)));
}
