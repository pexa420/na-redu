using Microsoft.EntityFrameworkCore;

namespace NaRedu;

/// <summary>
/// Pečati i kuponi. Termin se računa tek kad se stvarno desi: prošao je, niko ga nije otkazao
/// i frizer nije označio da klijent nije došao.
/// </summary>
public class Nagrade(Baza baza, Salon salon, TimeProvider sat, Obavestavanje javi, Mejl mejl)
{
    /// <summary>Toliko posle kraja termina frizer može da označi da klijent nije došao.</summary>
    public const int RokZaNedolazak = 120;

    /// <summary>Obračunava sve termine koji su prošli, a još nisu obračunati. Sme da se pozove koliko god puta.</summary>
    public async Task Obracunaj()
    {
        var (danas, sada) = Vreme.Sada(sat);
        var granica = danas.DayNumber * 1440 + sada - RokZaNedolazak;
        var danGranice = DateOnly.FromDayNumber(granica / 1440);
        var minutGranice = granica % 1440;
        var ids = await baza.Termini
            .Where(t => !t.Obracunat && t.Status == Status.Zakazan
                && (t.Dan < danGranice || (t.Dan == danGranice && t.Minut + t.Trajanje <= minutGranice)))
            .OrderBy(t => t.Dan).ThenBy(t => t.Minut).Select(t => t.Id).Take(500).ToListAsync();
        foreach (var id in ids) await ObracunajTermin(id);
    }

    async Task ObracunajTermin(int id)
    {
        var poruke = new List<(int KlijentId, string Glavno, string Naslov, string Tekst)>();
        await using (var tx = await baza.Database.BeginTransactionAsync())
        {
            // Samo prvi poziv menja red, pa isti termin ne može da donese dva pečata.
            if (await baza.Termini.Where(t => t.Id == id && !t.Obracunat && t.Status == Status.Zakazan)
                    .ExecuteUpdateAsync(s => s.SetProperty(t => t.Obracunat, true)) == 0) return;
            var t = await baza.Termini.AsNoTracking().Include(x => x.Klijent).FirstAsync(x => x.Id == id);
            var n = salon.Nagrade;

            // Besplatan termin ne donosi pečat, inače bi kartica pomalo punila samu sebe.
            if (t.Cena > 0 && salon.NadjiUslugu(t.UslugaId)?.Pecat == true)
            {
                await baza.Klijenti.Where(k => k.Id == t.KlijentId).ExecuteUpdateAsync(s => s.SetProperty(k => k.Pecata, k => k.Pecata + 1));
                var pecata = await baza.Klijenti.Where(k => k.Id == t.KlijentId).Select(k => k.Pecata).FirstAsync();
                if (pecata % n.Pecata == 0)
                {
                    Dodaj(t.KlijentId, $"pecati:{t.KlijentId}:{pecata / n.Pecata}", 100);
                    poruke.Add((t.KlijentId, "Gratis", "Imaš besplatno šišanje", "Kartica je puna! Kupon te čeka u aplikaciji i možeš da ga iskoristiš pri sledećem zakazivanju."));
                }
            }

            if (t.Klijent!.DoveoId is { } doveo && !await baza.Kuponi.AnyAsync(k => k.Izvor == $"preporuka:{t.KlijentId}"))
            {
                Dodaj(doveo, $"preporuka:{t.KlijentId}", n.PreporukaPopust);
                poruke.Add((doveo, $"{n.PreporukaPopust}%", $"Imaš {n.PreporukaPopust}% popusta", $"{t.Klijent.Ime} je na šišanju po tvojoj preporuci. Kupon od {n.PreporukaPopust}% te čeka u aplikaciji."));
            }
            await baza.SaveChangesAsync();
            await tx.CommitAsync();
        }
        foreach (var p in poruke)
            await javi.Klijentu(p.KlijentId, p.Naslov, p.Tekst, mejl.Html(new Pismo("Nagrada za tebe", p.Glavno, p.Naslov, p.Tekst,
                [("Važi za", salon.NadjiUslugu(salon.Nagrade.Usluga)!.Naziv)], Dugme: "Iskoristi kupon", Kuda: "/#/nagrade")),
                new() { ["tip"] = "nagrada", ["terminId"] = "0" });
    }

    void Dodaj(int klijentId, string izvor, int popust) =>
        baza.Kuponi.Add(new Kupon { KlijentId = klijentId, Izvor = izvor, Popust = popust, UslugaId = salon.Nagrade.Usluga });
}

/// <summary>Obračun radi dok je server budan. Kad se probudi, prvo stigne ono što je propušteno.</summary>
public class ObracunPosao(IServiceScopeFactory opsezi, ILogger<ObracunPosao> log) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken kraj)
    {
        using var tajmer = new PeriodicTimer(TimeSpan.FromMinutes(10));
        do
        {
            try
            {
                using var opseg = opsezi.CreateScope();
                await opseg.ServiceProvider.GetRequiredService<Nagrade>().Obracunaj();
            }
            catch (Exception e) { log.LogError(e, "Obračun nagrada nije uspeo, probaće ponovo"); }
        } while (await tajmer.WaitForNextTickAsync(kraj));
    }
}

/// <summary>Isto obaveštenje šalje na sve klijentove telefone i na mejl.</summary>
public class Obavestavanje(Baza baza, IPush push, IPosta posta)
{
    public async Task Klijentu(int klijentId, string naslov, string tekst, string html, Dictionary<string, string>? zaTelefon)
    {
        // shortcut: mejl se šalje u pozadini bez ponavljanja, dodati red u bazi ako neki salon počne da se oslanja na mejlove.
        if (await baza.Klijenti.Where(k => k.Id == klijentId).Select(k => k.Email).FirstOrDefaultAsync() is { } adresa)
            _ = posta.Posalji(adresa, naslov, tekst, html);
        if (zaTelefon is null) return;

        zaTelefon["naslov"] = naslov;
        zaTelefon["tekst"] = tekst;
        var telefoni = await baza.Sesije.Where(s => s.KlijentId == klijentId && s.PushToken != null).Select(s => s.PushToken!).Distinct().ToListAsync();
        foreach (var t in telefoni)
            if (!await push.Posalji(t, zaTelefon))
                await baza.Sesije.Where(s => s.PushToken == t).ExecuteUpdateAsync(s => s.SetProperty(x => x.PushToken, (string?)null));
    }
}
