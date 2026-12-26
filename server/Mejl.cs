using System.Net;

namespace NaRedu;

/// <summary>Sadržaj jednog mejla. Glavno je ono što se vidi najveće: vreme, popust ili kod.</summary>
public record Pismo(string Naslov, string Glavno, string Ispod, string Tekst, (string Ime, string Vrednost)[] Podaci,
    bool Precrtano = false, string? Dugme = null, string Kuda = "");

/// <summary>
/// Izgled svih mejlova. Tabele i stilovi u samim oznakama su namerni: Gmail i Outlook ne podržavaju ništa novije.
/// </summary>
public class Mejl(Salon salon, string? sajt)
{
    // Sa CDN-a, jer besplatan server spava, pa slika sa njega ne bi stigla kad se mejl otvori kasnije.
    const string Slika = "https://cdn.jsdelivr.net/gh/pexa420/na-redu@main/slike/mejl.jpg";
    const string Naslovi = "font-family:'Bodoni Moda',Didot,'Bodoni MT','Times New Roman',serif;font-weight:400";
    const string Slova = "font-family:'Sofia Sans','Segoe UI',Roboto,Helvetica,Arial,sans-serif";

    /// <summary>bilo: staro vreme, kad je termin pomeren.</summary>
    public string Termin(string naslov, string tekst, Termin t, DateOnly dan, int minut, bool otkazan = false, string? bilo = null)
    {
        List<(string, string)> podaci =
        [
            ("Usluga", salon.NadjiUslugu(t.UslugaId)?.Naziv ?? t.UslugaId),
            ("Frizer", salon.NadjiFrizera(t.FrizerId)?.Ime ?? t.FrizerId),
        ];
        if (bilo is not null) podaci.Insert(0, ("Bilo je", bilo));
        if (!otkazan)
        {
            podaci.Add(("Trajanje", $"{t.Trajanje} min"));
            podaci.Add(("Cena", t.Cena == 0 ? "Besplatno" : $"{t.Cena.ToString("#,0", Vreme.Srpski)} din"));
        }
        return Html(new Pismo(naslov, Vreme.Tekst(minut), Vreme.Datum(dan), tekst, [.. podaci], otkazan,
            otkazan ? "Izaberi novi termin" : "Pogledaj termin", otkazan ? "/#/zakazi" : "/#/termini"));
    }

    public string Html(Pismo p)
    {
        static string E(string s) => WebUtility.HtmlEncode(s);
        var podaci = string.Concat(p.Podaci.Select(x => $"""
            <tr><td style="padding:13px 0;border-bottom:1px solid #DDD5C9;color:#6B625A;font-size:16px">{E(x.Ime)}</td>
            <td align="right" style="padding:13px 0;border-bottom:1px solid #DDD5C9;color:#1B1815;font-size:16px;font-weight:600">{E(x.Vrednost)}</td></tr>
            """));
        var dugme = p.Dugme is null || string.IsNullOrEmpty(sajt) ? "" : $"""
            <table role="presentation" width="100%" cellpadding="0" cellspacing="0" style="margin-top:28px"><tr>
            <td align="center" bgcolor="#0D0C0B" style="border-radius:3px"><a href="{E(sajt.TrimEnd('/') + p.Kuda)}" style="display:block;padding:17px 20px;color:#F7F3EC;font-size:17px;font-weight:600;text-decoration:none">{E(p.Dugme)}</a></td>
            </tr></table>
            """;
        return $"""
            <!doctype html>
            <html lang="sr-Latn"><head><meta charset="utf-8"><meta name="viewport" content="width=device-width"><title>{E(p.Naslov)}</title></head>
            <body style="margin:0;padding:0;background:#E9E2D7;{Slova}">
            <div style="display:none;max-height:0;overflow:hidden">{E(p.Ispod)}. {E(p.Tekst)}</div>
            <table role="presentation" width="100%" cellpadding="0" cellspacing="0" bgcolor="#E9E2D7"><tr><td align="center" style="padding:24px 12px">
            <table role="presentation" width="100%" cellpadding="0" cellspacing="0" style="max-width:560px">
            <tr><td bgcolor="#0D0C0B" style="padding:22px 28px 14px;color:#F7F3EC;font-size:24px;{Naslovi}">Na redu</td></tr>
            <tr><td bgcolor="#0D0C0B" style="font-size:0;line-height:0"><img src="{Slika}" width="560" alt="" style="display:block;width:100%;height:auto;border:0"></td></tr>
            <tr><td bgcolor="#0D0C0B" style="padding:6px 28px 32px;color:#F7F3EC">
            <div style="font-size:17px;color:#CFC6BA">{E(p.Naslov)}</div>
            <div style="padding:4px 0 6px;font-size:76px;line-height:1.05;{Naslovi}{(p.Precrtano ? ";color:#9A9087;text-decoration:line-through" : "")}">{E(p.Glavno)}</div>
            <div style="font-size:20px">{E(p.Ispod)}</div></td></tr>
            <tr><td bgcolor="#F7F3EC" style="padding:28px 28px 32px;color:#1B1815;font-size:17px;line-height:1.5">
            {E(p.Tekst)}
            <table role="presentation" width="100%" cellpadding="0" cellspacing="0" style="margin-top:14px">{podaci}</table>{dugme}</td></tr>
            <tr><td style="padding:22px 28px;color:#5F574F;font-size:15px;line-height:1.5">{E(salon.Naziv)}<br>{E(salon.Adresa)}<br>{E(salon.Telefon)}</td></tr>
            </table></td></tr></table></body></html>
            """;
    }
}
