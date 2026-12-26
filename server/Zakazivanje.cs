using Microsoft.EntityFrameworkCore;

namespace NaRedu;

/// <summary>Greška koju korisnik treba da pročita. Server je vraća sa datim HTTP kodom.</summary>
public class Odbijeno(int kod, string poruka) : Exception(poruka)
{
    public int Kod => kod;
}

/// <summary>Sva pravila o terminima na jednom mestu.</summary>
public class Zakazivanje(Baza baza, Salon salon, TimeProvider sat, Obavestavanje javi, Mejl mejl)
{
    const string Zauzet = "Taj termin je upravo zauzet. Izaberi drugi.";

    /// <summary>Slobodni počeci po danima. Kad se termin pomera, njegovo sadašnje mesto računa se kao slobodno.</summary>
    public async Task<Dictionary<DateOnly, List<int>>> Slobodno(Frizer frizer, int trajanje, int? pomeraSe = null)
    {
        var (danas, sada) = Vreme.Sada(sat);
        var kraj = danas.AddDays(salon.DanaUnapred);
        var zauzeto = (await baza.Zauzeto
                .Where(z => z.FrizerId == frizer.Id && z.Dan >= danas && z.Dan <= kraj)
                .Where(z => pomeraSe == null || z.TerminId != pomeraSe || z.TerminId == null)
                .Select(z => new { z.Dan, z.Minut }).ToListAsync())
            .Select(z => (z.Dan, z.Minut)).ToHashSet();

        var rezultat = new Dictionary<DateOnly, List<int>>();
        for (var dan = danas; dan <= kraj; dan = dan.AddDays(1))
        {
            var slobodni = new List<int>();
            if (frizer.Smena(dan) is var (od, doKad))
                for (var m = od; m + trajanje <= doKad; m += Vreme.Korak)
                    if ((dan > danas || m > sada) && Koraci(m, trajanje).All(k => !zauzeto.Contains((dan, k))))
                        slobodni.Add(m);
            rezultat[dan] = slobodni;
        }
        return rezultat;
    }

    public async Task<Termin> Zakazi(int klijentId, Frizer frizer, Usluga usluga, DateOnly dan, int minut, int? kuponId = null)
    {
        Proveri(frizer, usluga.Trajanje, dan, minut);
        var (danas, sada) = Vreme.Sada(sat);
        // Ponovljen zahtev (odgovor se izgubio dok se server budio) vraća isti termin umesto „zauzeto“.
        Task<Termin?> VecZakazan() => baza.Termini.AsNoTracking().FirstOrDefaultAsync(t => t.KlijentId == klijentId && t.Status == Status.Zakazan
            && t.FrizerId == frizer.Id && t.UslugaId == usluga.Id && t.Dan == dan && t.Minut == minut);
        if (await VecZakazan() is { } raniji) return raniji;
        var aktivnih = await baza.Termini.CountAsync(t => t.KlijentId == klijentId && t.Status == Status.Zakazan
            && (t.Dan > danas || (t.Dan == danas && t.Minut > sada)));
        if (aktivnih >= salon.NajviseAktivnih)
            throw new Odbijeno(409, $"Možeš da imaš najviše {salon.NajviseAktivnih} zakazana termina. Otkaži jedan pa probaj ponovo.");

        await using var tx = await baza.Database.BeginTransactionAsync();
        var termin = new Termin
        {
            FrizerId = frizer.Id, KlijentId = klijentId, UslugaId = usluga.Id,
            Dan = dan, Minut = minut, Trajanje = usluga.Trajanje, Cena = usluga.Cena,
        };
        baza.Termini.Add(termin);
        await baza.SaveChangesAsync();
        try { await Zauzmi(frizer.Id, dan, minut, usluga.Trajanje, terminId: termin.Id); }
        catch (Odbijeno)
        {
            // Oba zahteva su stigla u istom trenutku, pa je mesto možda zauzeo prvi od njih.
            await tx.RollbackAsync();
            if (await VecZakazan() is { } istovremeni) return istovremeni;
            throw;
        }
        if (kuponId is not null) termin.Cena = await IskoristiKupon(klijentId, kuponId.Value, termin.Id, usluga);
        await tx.CommitAsync();

        await javi.Klijentu(klijentId, "Termin je zakazan",
            $"{usluga.Naziv}, {frizer.Ime}: {Vreme.Tekst(dan, minut)}. Cena: {termin.Cena} din.",
            mejl.Termin("Termin je zakazan", "Vidimo se! Ako ne možeš da dođeš, otkaži na vreme, da mesto dobije neko drugi.", termin, dan, minut), zaTelefon: null);
        return termin;
    }

    async Task<int> IskoristiKupon(int klijentId, int kuponId, int terminId, Usluga usluga)
    {
        if (await baza.Kuponi.Where(k => k.Id == kuponId && k.KlijentId == klijentId && k.TerminId == null && k.UslugaId == usluga.Id)
                .ExecuteUpdateAsync(s => s.SetProperty(k => k.TerminId, terminId)) == 0)
            throw new Odbijeno(409, "Kupon je već iskorišćen ili ne važi za ovu uslugu.");
        var popust = await baza.Kuponi.Where(k => k.Id == kuponId).Select(k => k.Popust).FirstAsync();
        var cena = usluga.Cena * (100 - popust) / 100;
        await baza.Termini.Where(t => t.Id == terminId).ExecuteUpdateAsync(s => s.SetProperty(t => t.Cena, cena));
        return cena;
    }

    public async Task Pomeri(string frizerId, int terminId, DateOnly dan, int minut)
    {
        var termin = await NadjiZaFrizera(frizerId, terminId);
        Proveri(salon.NadjiFrizera(frizerId)!, termin.Trajanje, dan, minut);
        if (termin.Dan == dan && termin.Minut == minut) return;

        await using var tx = await baza.Database.BeginTransactionAsync();
        // Uslov na status i staro vreme: ako je klijent u međuvremenu otkazao, ne pomeramo ništa.
        var izmenjeno = await baza.Termini
            .Where(t => t.Id == terminId && t.Status == Status.Zakazan && t.Dan == termin.Dan && t.Minut == termin.Minut)
            .ExecuteUpdateAsync(s => s
                .SetProperty(t => t.StariDan, t => t.StariDan ?? t.Dan)
                .SetProperty(t => t.StariMinut, t => t.StariMinut ?? t.Minut)
                .SetProperty(t => t.Dan, dan)
                .SetProperty(t => t.Minut, minut)
                .SetProperty(t => t.NovaPromena, true));
        if (izmenjeno == 0) throw new Odbijeno(409, "Termin je u međuvremenu promenjen. Osveži raspored.");
        await baza.Zauzeto.Where(z => z.TerminId == terminId).ExecuteDeleteAsync();
        await Zauzmi(frizerId, dan, minut, termin.Trajanje, terminId: terminId);
        await tx.CommitAsync();

        await Javi(termin.KlijentId, "pomeren", terminId, dan, minut, "Termin je pomeren",
            $"{salon.NadjiUslugu(termin.UslugaId)?.Naziv}: bilo {Vreme.Tekst(termin.Dan, termin.Minut)}, sada {Vreme.Tekst(dan, minut)}.",
            mejl.Termin("Termin je pomeren", "Frizer je pomerio tvoj termin. Ako ti novo vreme ne odgovara, otkaži ga i izaberi drugo.",
                termin, dan, minut, bilo: Vreme.Tekst(termin.Dan, termin.Minut)));
    }

    public async Task OtkaziKaoFrizer(string frizerId, int terminId)
    {
        var termin = await NadjiZaFrizera(frizerId, terminId);
        await Otkazi(terminId, Status.OtkazaoFrizer);
        await Javi(termin.KlijentId, "otkazan", terminId, termin.Dan, termin.Minut, "Termin je otkazan",
            $"{salon.NadjiUslugu(termin.UslugaId)?.Naziv}, {Vreme.Tekst(termin.Dan, termin.Minut)}. Otvori aplikaciju i izaberi novi.",
            mejl.Termin("Frizer je otkazao termin", "Žao nam je zbog promene. Izaberi novo vreme koje ti odgovara.", termin, termin.Dan, termin.Minut, otkazan: true));
    }

    public async Task OtkaziKaoKlijent(int klijentId, int terminId)
    {
        var termin = await baza.Termini.AsNoTracking().FirstOrDefaultAsync(t => t.Id == terminId && t.KlijentId == klijentId)
            ?? throw new Odbijeno(404, "Termin ne postoji.");
        ProveriDaNijeProsao(termin);
        await Otkazi(terminId, Status.OtkazaoKlijent);
        await javi.Klijentu(klijentId, "Otkazan je tvoj termin",
            $"{salon.NadjiUslugu(termin.UslugaId)?.Naziv}, {Vreme.Tekst(termin.Dan, termin.Minut)}.",
            mejl.Termin("Tvoj termin je otkazan", "Mesto je ponovo slobodno. Kad ti zatreba, izaberi novo vreme.", termin, termin.Dan, termin.Minut, otkazan: true), zaTelefon: null);
    }

    /// <summary>Klijent nije došao: termin ne donosi nagrade, a kupon je potrošen.</summary>
    public async Task NijeDosao(string frizerId, int terminId)
    {
        var t = await baza.Termini.AsNoTracking().FirstOrDefaultAsync(x => x.Id == terminId && x.FrizerId == frizerId)
            ?? throw new Odbijeno(404, "Termin ne postoji.");
        var (danas, sada) = Vreme.Sada(sat);
        if (t.Dan > danas || (t.Dan == danas && t.Minut > sada)) throw new Odbijeno(409, "Termin još nije počeo.");
        if (await baza.Termini.Where(x => x.Id == terminId && x.Status == Status.Zakazan && !x.Obracunat)
                .ExecuteUpdateAsync(s => s.SetProperty(x => x.Status, Status.NijeDosao)) == 0)
            throw new Odbijeno(409, "Prošlo je više od dva sata, pa je termin već obračunat.");
    }

    /// <summary>Pauza ili slobodan dan. Koristi isti ključ kao termini, pa ne može da se preklopi sa zakazanim.</summary>
    public async Task<Blokada> Blokiraj(Frizer frizer, DateOnly dan, int od, int doKad, bool ceoDan)
    {
        var (danas, _) = Vreme.Sada(sat);
        if (dan < danas || dan > danas.AddDays(365)) throw new Odbijeno(400, "Izaberi dan od danas pa nadalje.");
        if (frizer.Smena(dan) is not var (pocetak, kraj)) throw new Odbijeno(400, "Tog dana ionako ne radiš.");
        if (ceoDan) (od, doKad) = (pocetak, kraj);
        if (od % Vreme.Korak != 0 || doKad % Vreme.Korak != 0 || od >= doKad || od < pocetak || doKad > kraj)
            throw new Odbijeno(400, $"Pauza mora da bude u radnom vremenu, {Vreme.Tekst(pocetak)}–{Vreme.Tekst(kraj)}.");

        await using var tx = await baza.Database.BeginTransactionAsync();
        if (ceoDan)
        {
            // Pauze tog dana upija slobodan dan, inače bi mu smetale pri upisu.
            await baza.Zauzeto.Where(z => z.FrizerId == frizer.Id && z.Dan == dan && z.BlokadaId != null).ExecuteDeleteAsync();
            await baza.Blokade.Where(b => b.FrizerId == frizer.Id && b.Dan == dan).ExecuteDeleteAsync();
        }
        var blokada = new Blokada { FrizerId = frizer.Id, Dan = dan, Od = od, Do = doKad, CeoDan = ceoDan };
        baza.Blokade.Add(blokada);
        await baza.SaveChangesAsync();
        await Zauzmi(frizer.Id, dan, od, doKad - od, blokadaId: blokada.Id,
            poruka: "U tom periodu već imaš zakazan termin ili pauzu. Prvo pomeri ili otkaži.");
        await tx.CommitAsync();
        return blokada;
    }

    public async Task Odblokiraj(string frizerId, int blokadaId)
    {
        await using var tx = await baza.Database.BeginTransactionAsync();
        if (await baza.Blokade.Where(b => b.Id == blokadaId && b.FrizerId == frizerId).ExecuteDeleteAsync() == 0)
            throw new Odbijeno(404, "Pauza ne postoji.");
        await baza.Zauzeto.Where(z => z.BlokadaId == blokadaId).ExecuteDeleteAsync();
        await tx.CommitAsync();
    }

    static IEnumerable<int> Koraci(int minut, int trajanje)
    {
        for (var m = minut; m < minut + trajanje; m += Vreme.Korak) yield return m;
    }

    void Proveri(Frizer frizer, int trajanje, DateOnly dan, int minut)
    {
        var (danas, sada) = Vreme.Sada(sat);
        if (dan < danas || (dan == danas && minut <= sada)) throw new Odbijeno(400, "To vreme je već prošlo.");
        if (dan > danas.AddDays(salon.DanaUnapred)) throw new Odbijeno(400, $"Zakazuje se najviše {salon.DanaUnapred} dana unapred.");
        if (minut % Vreme.Korak != 0 || frizer.Smena(dan) is not var (od, doKad) || minut < od || minut + trajanje > doKad)
            throw new Odbijeno(400, $"{frizer.Ime} tada ne radi.");
    }

    void ProveriDaNijeProsao(Termin t)
    {
        var (danas, sada) = Vreme.Sada(sat);
        if (t.Dan < danas || (t.Dan == danas && t.Minut <= sada)) throw new Odbijeno(409, "Termin je već počeo ili prošao.");
    }

    async Task<Termin> NadjiZaFrizera(string frizerId, int terminId)
    {
        var termin = await baza.Termini.AsNoTracking().FirstOrDefaultAsync(t => t.Id == terminId && t.FrizerId == frizerId)
            ?? throw new Odbijeno(404, "Termin ne postoji.");
        ProveriDaNijeProsao(termin);
        return termin;
    }

    async Task Zauzmi(string frizerId, DateOnly dan, int minut, int trajanje, int? terminId = null, int? blokadaId = null, string poruka = Zauzet)
    {
        // O preklapanju odlučuje baza, a ne ono što je EF zapamtio od ranije.
        baza.ChangeTracker.Clear();
        foreach (var m in Koraci(minut, trajanje))
            baza.Zauzeto.Add(new Zauzeto { FrizerId = frizerId, Dan = dan, Minut = m, TerminId = terminId, BlokadaId = blokadaId });
        try { await baza.SaveChangesAsync(); }
        catch (DbUpdateException e) when (Baza.VecPostoji(e))
        {
            baza.ChangeTracker.Clear();
            throw new Odbijeno(409, poruka);
        }
    }

    async Task Otkazi(int terminId, Status status)
    {
        await using var tx = await baza.Database.BeginTransactionAsync();
        var izmenjeno = await baza.Termini.Where(t => t.Id == terminId && t.Status == Status.Zakazan)
            .ExecuteUpdateAsync(s => s
                .SetProperty(t => t.Status, status)
                .SetProperty(t => t.NovaPromena, status == Status.OtkazaoFrizer));
        if (izmenjeno == 0) throw new Odbijeno(409, "Termin je već otkazan.");
        await baza.Zauzeto.Where(z => z.TerminId == terminId).ExecuteDeleteAsync();
        await baza.Kuponi.Where(k => k.TerminId == terminId).ExecuteUpdateAsync(s => s.SetProperty(k => k.TerminId, (int?)null));
        await tx.CommitAsync();
    }

    Task Javi(int klijentId, string tip, int terminId, DateOnly dan, int minut, string naslov, string tekst, string html) =>
        javi.Klijentu(klijentId, naslov, tekst, html, new()
        {
            ["tip"] = tip,
            ["terminId"] = terminId.ToString(),
            // Telefon po ovome pomera podsetnik i kad je aplikacija zatvorena.
            ["pocetak"] = Vreme.Epoha(dan, minut).ToString(),
            ["podsetnik"] = $"{salon.Naziv}, {Vreme.Tekst(minut)}",
        });
}
