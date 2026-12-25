using Microsoft.EntityFrameworkCore;

namespace NaRedu;

/// <summary>Izmišljene mušterije, da probni salon nikad ne izgleda prazno.</summary>
public class Demo(Salon salon, TimeProvider sat, IServiceScopeFactory opsezi)
{
    static readonly string[] Imena =
        ["Nikola P.", "Ivana S.", "Dušan M.", "Milica J.", "Luka R.", "Teodora V.", "Vuk Đ.", "Ana K.", "Filip Ž.", "Sara N."];

    readonly SemaphoreSlim brava = new(1);
    DateOnly dopunjeno;

    /// <summary>Gost odmah dobija sedam ranijih poseta: jedan kupon i dva pečata, da se vidi kako nagrade rade.</summary>
    public async Task Istorija(Baza baza, Nagrade nagrade, int klijentId)
    {
        var (danas, _) = Vreme.Sada(sat);
        var usluga = salon.NadjiUslugu(salon.Nagrade.Usluga)!;
        for (var i = 1; i <= salon.Nagrade.Pecata + 2; i++)
            baza.Termini.Add(new Termin
            {
                KlijentId = klijentId, FrizerId = salon.Frizeri[i % salon.Frizeri.Count].Id, UslugaId = usluga.Id,
                Dan = danas.AddDays(-21 * i), Minut = 720, Trajanje = usluga.Trajanje, Cena = usluga.Cena,
            });
        await baza.SaveChangesAsync();
        await nagrade.Obracunaj();
    }

    /// <summary>Jednom dnevno popuni narednih sedam dana koji još nemaju probne termine.</summary>
    public async Task Dopuni()
    {
        var (danas, _) = Vreme.Sada(sat);
        if (dopunjeno == danas) return;
        await brava.WaitAsync();
        try
        {
            if (dopunjeno == danas) return;
            using var opseg = opsezi.CreateScope();
            var baza = opseg.ServiceProvider.GetRequiredService<Baza>();
            var zakazivanje = opseg.ServiceProvider.GetRequiredService<Zakazivanje>();

            var ids = await baza.Klijenti.Where(k => k.Kod.StartsWith("demo-")).OrderBy(k => k.Id).Select(k => k.Id).ToListAsync();
            if (ids.Count == 0)
            {
                var novi = Imena.Select((ime, i) => new Klijent { Ime = ime, Telefon = $"060 000 00{i:00}", Kod = $"demo-{i}" }).ToList();
                baza.Klijenti.AddRange(novi);
                await baza.SaveChangesAsync();
                ids = novi.Select(k => k.Id).ToList();
            }

            for (var dan = danas; dan < danas.AddDays(7); dan = dan.AddDays(1))
                foreach (var frizer in salon.Frizeri)
                {
                    if (frizer.Smena(dan) is not var (od, doKad)) continue;
                    if (await baza.Termini.AnyAsync(t => t.FrizerId == frizer.Id && t.Dan == dan && ids.Contains(t.KlijentId))) continue;
                    var r = new Random(dan.DayNumber * 31 + salon.Frizeri.IndexOf(frizer));
                    for (var m = od; m < doKad; m += 30 + 30 * r.Next(0, 4))
                    {
                        // Pravila su ista kao za prave mušterije; ono što ne može da stane se preskače.
                        try { await zakazivanje.Zakazi(ids[r.Next(ids.Count)], frizer, salon.Usluge[r.Next(salon.Usluge.Count)], dan, m); }
                        catch (Odbijeno) { }
                    }
                }
            dopunjeno = danas;
        }
        finally { brava.Release(); }
    }
}
