using System.Text.Json;

namespace NaRedu;

public record Usluga(string Id, string Naziv, string Opis, int Trajanje, int Cena, bool Pecat = false);

/// <summary>Usluga: na šta važe kuponi. Pecata: koliko poseta donosi besplatnu. Popusti su u procentima.</summary>
public record PravilaNagrada(string Usluga, int Pecata, int PreporukaPopust, int DrugarPopust);

/// <summary>Radno vreme: ključ je dan u nedelji (1 = ponedeljak, 7 = nedelja), vrednost "09:00-17:00".</summary>
public record Frizer(string Id, string Ime, string Opis, Dictionary<string, string> RadnoVreme)
{
    /// <summary>Početak i kraj smene u minutima od ponoći, ili null kad frizer tog dana ne radi.</summary>
    public (int Od, int Do)? Smena(DateOnly dan)
    {
        var broj = dan.DayOfWeek == DayOfWeek.Sunday ? 7 : (int)dan.DayOfWeek;
        if (!RadnoVreme.TryGetValue(broj.ToString(), out var smena)) return null;
        var delovi = smena.Split('-');
        return (Vreme.Minuti(delovi[0]), Vreme.Minuti(delovi[1]));
    }
}

/// <summary>Sve što razlikuje jedan salon od drugog. Menja se u salon.json, bez izmene koda.</summary>
public record Salon(
    string Naziv, string Adresa, string Telefon, int DanaUnapred, int NajviseAktivnih, PravilaNagrada Nagrade,
    List<Usluga> Usluge, List<Frizer> Frizeri)
{
    public static Salon Ucitaj(string putanja)
    {
        var salon = JsonSerializer.Deserialize<Salon>(File.ReadAllText(putanja), JsonSerializerOptions.Web)!;
        foreach (var u in salon.Usluge)
            if (u.Trajanje <= 0 || u.Trajanje % Vreme.Korak != 0)
                throw new InvalidDataException($"Usluga {u.Id}: trajanje mora biti deljivo sa {Vreme.Korak}.");
        var n = salon.Nagrade;
        if (salon.NadjiUslugu(n.Usluga) is null || n.Pecata < 1 || n.PreporukaPopust is < 1 or > 100 || n.DrugarPopust is < 1 or > 100)
            throw new InvalidDataException("Neispravna pravila nagrada.");
        foreach (var f in salon.Frizeri)
            foreach (var smena in f.RadnoVreme.Values)
            {
                var od = Vreme.Minuti(smena.Split('-')[0]);
                var kraj = Vreme.Minuti(smena.Split('-')[1]);
                if (od % Vreme.Korak != 0 || kraj % Vreme.Korak != 0 || od >= kraj)
                    throw new InvalidDataException($"Frizer {f.Id}: neispravno radno vreme {smena}.");
            }
        return salon;
    }

    public Usluga? NadjiUslugu(string? id) => Usluge.Find(u => u.Id == id);
    public Frizer? NadjiFrizera(string? id) => Frizeri.Find(f => f.Id == id);
}

/// <summary>Salon živi po beogradskom vremenu, bez obzira na to gde server radi.</summary>
public static class Vreme
{
    /// <summary>Raspored je podeljen na korake od 15 minuta.</summary>
    public const int Korak = 15;

    static readonly TimeZoneInfo Zona = TimeZoneInfo.FindSystemTimeZoneById("Europe/Belgrade");

    public static (DateOnly Dan, int Minut) Sada(TimeProvider sat)
    {
        var t = TimeZoneInfo.ConvertTime(sat.GetUtcNow(), Zona);
        return (DateOnly.FromDateTime(t.DateTime), t.Hour * 60 + t.Minute);
    }

    /// <summary>Trenutak u milisekundama od 1970, da telefon zakaže podsetnik tačno i u drugoj zoni.</summary>
    public static long Epoha(DateOnly dan, int minut)
    {
        var lokalno = dan.ToDateTime(TimeOnly.MinValue).AddMinutes(minut);
        return new DateTimeOffset(lokalno, Zona.GetUtcOffset(lokalno)).ToUnixTimeMilliseconds();
    }

    public static int Minuti(string hhmm)
    {
        var d = hhmm.Split(':');
        return int.Parse(d[0]) * 60 + int.Parse(d[1]);
    }

    public static string Tekst(int minut) => $"{minut / 60:00}:{minut % 60:00}";

    static readonly string[] Dani = ["nedelja", "ponedeljak", "utorak", "sreda", "četvrtak", "petak", "subota"];

    public static readonly System.Globalization.CultureInfo Srpski = new("sr-Latn-RS");

    static readonly string[] Meseci = ["januar", "februar", "mart", "april", "maj", "jun", "jul", "avgust", "septembar", "oktobar", "novembar", "decembar"];

    /// <summary>Na primer „Sreda, 30. decembar“.</summary>
    public static string Datum(DateOnly dan)
    {
        var ime = Dani[(int)dan.DayOfWeek];
        return $"{char.ToUpperInvariant(ime[0])}{ime[1..]}, {dan.Day}. {Meseci[dan.Month - 1]}";
    }

    public static string Tekst(DateOnly dan, int minut) =>
        $"{Dani[(int)dan.DayOfWeek]} {dan.Day}. {dan.Month}. u {Tekst(minut)}";
}
