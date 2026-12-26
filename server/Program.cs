using System.Security.Cryptography;
using System.Text;
using System.Text.Json.Serialization;
using System.Threading.RateLimiting;
using Microsoft.AspNetCore.HttpOverrides;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.FileProviders;
using NaRedu;

var builder = WebApplication.CreateBuilder(args);
var cfg = builder.Configuration;
var salon = Salon.Ucitaj(Path.Combine(AppContext.BaseDirectory, "salon.json"));
var probni = cfg["DEMO"] == "1";

builder.Services.AddSingleton(salon);
// Render sam upisuje adresu sajta. Bez nje mejlovi nemaju dugme.
builder.Services.AddSingleton(new Mejl(salon, builder.Configuration["RENDER_EXTERNAL_URL"]));
builder.Services.AddSingleton(TimeProvider.System);
builder.Services.AddSingleton<Demo>();
builder.Services.AddScoped<Zakazivanje>();
builder.Services.AddScoped<Obavestavanje>();
builder.Services.AddScoped<Nagrade>();
builder.Services.AddScoped<Nalozi>();
builder.Services.AddHostedService<ObracunPosao>();
builder.Services.AddDbContext<Baza>(o =>
{
    if (cfg["DATABASE_URL"] is { Length: > 0 } adresa) o.UseNpgsql(Baza.IzAdrese(adresa));
    else o.UseSqlite($"Data Source={cfg["SQLITE"] ?? "naredu.db"}");
});
if (cfg["FIREBASE_KLJUC"] is { Length: > 0 } kljuc)
    builder.Services.AddSingleton<IPush>(s => new FirebasePush(kljuc, s.GetRequiredService<ILogger<FirebasePush>>()));
else
    builder.Services.AddSingleton<IPush, BezPusha>();

if (cfg["BREVO_KLJUC"] is { Length: > 0 } brevo && cfg["POSTA_OD"] is { Length: > 0 } posiljalac)
    builder.Services.AddSingleton<IPosta>(s => new BrevoPosta(brevo, posiljalac, salon, s.GetRequiredService<ILogger<BrevoPosta>>()));
else
    builder.Services.AddSingleton<IPosta>(s => new BezPoste(cfg["POSTA"] == "konzola", s.GetRequiredService<ILogger<BezPoste>>()));

builder.Services.AddSingleton<IGoogle>(s => new GooglePrijava(cfg["GOOGLE_KLIJENT"]?.Trim() ?? "", s.GetRequiredService<ILogger<GooglePrijava>>()));

builder.Services.ConfigureHttpJsonOptions(o =>
    o.SerializerOptions.Converters.Add(new JsonStringEnumConverter(System.Text.Json.JsonNamingPolicy.CamelCase)));
// Aplikacija u telefonu ima svoje poreklo (https://localhost). Prijava ide kroz zaglavlje, ne kroz kolačiće.
builder.Services.AddCors(o => o.AddDefaultPolicy(p => p.AllowAnyOrigin().AllowAnyHeader().AllowAnyMethod()));
builder.Services.AddRateLimiter(o =>
{
    o.RejectionStatusCode = 429;
    o.AddPolicy("prijava", c => RateLimitPartition.GetFixedWindowLimiter(
        c.Connection.RemoteIpAddress?.ToString() ?? "",
        _ => new() { PermitLimit = cfg.GetValue("PRIJAVA_U_MINUTU", 20), Window = TimeSpan.FromMinutes(1) }));
});
builder.Services.Configure<ForwardedHeadersOptions>(o =>
{
    o.ForwardedHeaders = ForwardedHeaders.XForwardedFor | ForwardedHeaders.XForwardedProto;
    o.KnownNetworks.Clear();
    o.KnownProxies.Clear();
});

var app = builder.Build();
using (var opseg = app.Services.CreateScope())
{
    // shortcut: tabele se prave samo u praznoj bazi, preći na EF migracije kad prvi pravi salon ima podatke.
    opseg.ServiceProvider.GetRequiredService<Baza>().Database.EnsureCreated();
}

app.UseForwardedHeaders();
app.Use(async (c, dalje) =>
{
    try { await dalje(); }
    catch (Odbijeno e)
    {
        c.Response.StatusCode = e.Kod;
        await c.Response.WriteAsJsonAsync(new { poruka = e.Message });
    }
});

// Isti ekrani rade i u pregledaču, da aplikacija može da se isproba bez instalacije.
var www = Path.GetFullPath(cfg["WWW"] ?? Path.Combine(app.Environment.ContentRootPath, "../aplikacija/www"));
if (Directory.Exists(www))
{
    var fajlovi = new PhysicalFileProvider(www);
    app.UseDefaultFiles(new DefaultFilesOptions { FileProvider = fajlovi });
    app.UseStaticFiles(new StaticFileOptions
    {
        FileProvider = fajlovi,
        OnPrepareResponse = r => r.Context.Response.Headers.CacheControl = "no-cache",
    });
}
app.UseCors();
app.UseRateLimiter();

var api = app.MapGroup("/api");

api.MapGet("/salon", async (Demo demo, TimeProvider sat, IPosta posta, IGoogle google) =>
{
    if (probni) await demo.Dopuni();
    var (danas, sada) = Vreme.Sada(sat);
    return new { probni, mejl = posta.Radi, google = google.KlijentId, salon.Nagrade, danas, sada, korak = Vreme.Korak, salon.Naziv, salon.Adresa, salon.Telefon, salon.Usluge, salon.Frizeri };
});

api.MapGet("/slobodno", async (string frizer, string usluga, Zakazivanje z) =>
    await z.Slobodno(salon.NadjiFrizera(frizer) ?? throw new Odbijeno(404, "Frizer ne postoji."),
        (salon.NadjiUslugu(usluga) ?? throw new Odbijeno(404, "Usluga ne postoji.")).Trajanje));

// ---- Klijent ----

api.MapPost("/prijava/kod", async (NovaPrijava p, Nalozi nalozi) => await nalozi.PosaljiKod(p.Email)).RequireRateLimiting("prijava");

// Probni salon ne traži broj, jer raspored vidi svako ko ga isprobava.
api.MapPost("/prijava", async (NovaPrijava p, Nalozi nalozi) =>
    await nalozi.Prijavi(p.Email, p.Kod, p.Ime, p.Telefon, p.Preporuka, trebaTelefon: !probni) is var (token, klijent)
        ? Results.Ok(new { token, klijent.Ime })
        : Results.Ok(new { nov = true })).RequireRateLimiting("prijava");

api.MapPost("/prijava/google", async (NovaPrijava p, Nalozi nalozi) =>
{
    var (token, ime) = await nalozi.PrijaviGoogle(p.Google, p.Ime, p.Telefon, p.Preporuka, trebaTelefon: !probni);
    return token is null ? Results.Ok(new { nov = true, ime }) : Results.Ok(new { token, ime });
}).RequireRateLimiting("prijava");

if (probni)
    api.MapPost("/gost", async (NovaPrijava p, Nalozi nalozi, Demo demo, Baza baza, Nagrade nagrade) =>
    {
        var (token, klijent) = await nalozi.Gost(p.Ime);
        await demo.Istorija(baza, nagrade, klijent.Id);
        return new { token, klijent.Ime };
    }).RequireRateLimiting("prijava");

var moji = api.MapGroup("/moji").AddEndpointFilter(async (c, dalje) =>
{
    if (await NadjiSesiju(c.HttpContext) is not { KlijentId: { } id } sesija)
        return Results.Json(new { poruka = "Prijavi se ponovo." }, statusCode: 401);
    c.HttpContext.Items["klijent"] = id;
    c.HttpContext.Items["sesija"] = sesija.Id;
    return await dalje(c);
});

moji.MapGet("/nalog", async (HttpContext c, Baza baza) =>
{
    var id = KlijentId(c);
    var k = await baza.Klijenti.AsNoTracking().FirstAsync(x => x.Id == id);
    var kuponi = await baza.Kuponi.AsNoTracking().Where(x => x.KlijentId == id && x.TerminId == null)
        .OrderByDescending(x => x.Popust).ThenBy(x => x.Id).ToListAsync();
    return new
    {
        k.Ime, k.Email, k.Kod,
        pecata = k.Pecata % salon.Nagrade.Pecata,
        kuponi = kuponi.Select(x => new { x.Id, x.Popust, usluga = x.UslugaId, vrsta = x.Izvor.Split(':')[0] }),
        dovedeno = await baza.Kuponi.CountAsync(x => x.KlijentId == id && x.Izvor.StartsWith("preporuka:")),
        mozePreporuka = k.DoveoId == null && !await baza.Termini.AnyAsync(t => t.KlijentId == id),
    };
});

moji.MapPost("/preporuka", async (NovaPrijava p, HttpContext c, Nalozi nalozi) =>
    await nalozi.Preporuci(KlijentId(c), p.Preporuka)).RequireRateLimiting("prijava");

moji.MapPost("/odjava", async (HttpContext c, Baza baza) =>
{
    var id = (int)c.Items["sesija"]!;
    await baza.Sesije.Where(s => s.Id == id).ExecuteDeleteAsync();
});

moji.MapDelete("/nalog", async (HttpContext c, Baza baza, Zakazivanje z, Nalozi nalozi, TimeProvider sat) =>
{
    var id = KlijentId(c);
    var (danas, sada) = Vreme.Sada(sat);
    var buduci = await baza.Termini.Where(t => t.KlijentId == id && t.Status == Status.Zakazan
        && (t.Dan > danas || (t.Dan == danas && t.Minut > sada))).Select(t => t.Id).ToListAsync();
    foreach (var t in buduci) await z.OtkaziKaoKlijent(id, t);
    await nalozi.Obrisi(id);
});

moji.MapGet("/termini", async (HttpContext c, Baza baza) =>
{
    var id = KlijentId(c);
    var termini = await baza.Termini.AsNoTracking().Where(t => t.KlijentId == id)
        .OrderByDescending(t => t.Dan).ThenByDescending(t => t.Minut).Take(50).ToListAsync();
    return termini.Select(ZaKlijenta);
});

moji.MapPost("/termini", async (NoviTermin n, HttpContext c, Zakazivanje z) => ZaKlijenta(await z.Zakazi(KlijentId(c),
    salon.NadjiFrizera(n.Frizer) ?? throw new Odbijeno(404, "Frizer ne postoji."),
    salon.NadjiUslugu(n.Usluga) ?? throw new Odbijeno(404, "Usluga ne postoji."), n.Dan, n.Minut, n.Kupon)));

moji.MapPost("/termini/{id:int}/otkazi", async (int id, HttpContext c, Zakazivanje z) => await z.OtkaziKaoKlijent(KlijentId(c), id));

moji.MapPost("/termini/{id:int}/vidjeno", async (int id, HttpContext c, Baza baza) =>
{
    var klijent = KlijentId(c);
    await baza.Termini.Where(t => t.Id == id && t.KlijentId == klijent).ExecuteUpdateAsync(s => s
        .SetProperty(t => t.NovaPromena, false)
        .SetProperty(t => t.StariDan, (DateOnly?)null)
        .SetProperty(t => t.StariMinut, (int?)null));
});

moji.MapPut("/telefon", async (PushToken p, HttpContext c, Baza baza) =>
{
    if (p.Token is not { Length: > 0 and < 4096 }) throw new Odbijeno(400, "Neispravan token.");
    var sesija = (int)c.Items["sesija"]!;
    // Jedan telefon javlja samo jednom nalogu, onom koji je poslednji prijavljen.
    await baza.Sesije.Where(s => s.PushToken == p.Token && s.Id != sesija).ExecuteUpdateAsync(s => s.SetProperty(x => x.PushToken, (string?)null));
    await baza.Sesije.Where(s => s.Id == sesija).ExecuteUpdateAsync(s => s.SetProperty(x => x.PushToken, p.Token));
});

// ---- Frizer ----

api.MapPost("/frizer/prijava", async (Prijava p, Nalozi nalozi) =>
{
    var frizer = salon.NadjiFrizera(p.Frizer);
    if (!probni)
    {
        // Lozinka je tajna na serveru: LOZINKA_MARKO, LOZINKA_JELENA...
        var tacna = frizer is null ? null : cfg[$"LOZINKA_{frizer.Id.ToUpperInvariant()}"];
        if (string.IsNullOrEmpty(tacna) || !CryptographicOperations.FixedTimeEquals(
                SHA256.HashData(Encoding.UTF8.GetBytes(p.Lozinka ?? "")), SHA256.HashData(Encoding.UTF8.GetBytes(tacna))))
            throw new Odbijeno(401, "Pogrešna lozinka.");
    }
    if (frizer is null) throw new Odbijeno(404, "Frizer ne postoji.");
    var token = await nalozi.NovaSesija(frizerId: frizer.Id);
    return new { token, frizer = frizer.Id };
}).RequireRateLimiting("prijava");

var raspored = api.MapGroup("/raspored").AddEndpointFilter(async (c, dalje) =>
{
    if (await NadjiSesiju(c.HttpContext) is not { FrizerId: { } id } || salon.NadjiFrizera(id) is not { } frizer)
        return Results.Json(new { poruka = "Prijavi se ponovo." }, statusCode: 401);
    c.HttpContext.Items["frizer"] = frizer;
    return await dalje(c);
});

raspored.MapGet("/", async (DateOnly dan, HttpContext c, Baza baza) =>
{
    var frizer = Frizer(c);
    var termini = await baza.Termini.AsNoTracking().Include(t => t.Klijent)
        .Where(t => t.FrizerId == frizer.Id && t.Dan == dan && t.Status != Status.OtkazaoFrizer)
        .OrderBy(t => t.Minut).ToListAsync();
    var ids = termini.Select(t => t.Id).ToList();
    var kuponi = await baza.Kuponi.Where(k => k.TerminId != null && ids.Contains(k.TerminId.Value)).ToDictionaryAsync(k => k.TerminId!.Value, k => k.Popust);
    var blokade = await baza.Blokade.AsNoTracking().Where(b => b.FrizerId == frizer.Id && b.Dan == dan).OrderBy(b => b.Od).ToListAsync();
    var smena = frizer.Smena(dan);
    return new
    {
        smena = smena is var (od, doKad) ? new { od, @do = doKad } : null,
        termini = termini.Select(t => new
        {
            t.Id, t.Dan, t.Minut, t.Trajanje, t.Cena, t.Status, usluga = t.UslugaId,
            klijent = t.Klijent!.Ime, telefon = t.Klijent.Telefon, pomeren = t.NovaPromena, t.Obracunat,
            kupon = kuponi.GetValueOrDefault(t.Id),
        }),
        blokade = blokade.Select(b => new { b.Id, b.Od, b.Do, b.CeoDan }),
    };
});

raspored.MapGet("/termini/{id:int}/slobodno", async (int id, HttpContext c, Baza baza, Zakazivanje z) =>
{
    var frizer = Frizer(c);
    var termin = await baza.Termini.AsNoTracking().FirstOrDefaultAsync(t => t.Id == id && t.FrizerId == frizer.Id)
        ?? throw new Odbijeno(404, "Termin ne postoji.");
    var slobodno = await z.Slobodno(frizer, termin.Trajanje, pomeraSe: id);
    if (slobodno.TryGetValue(termin.Dan, out var tajDan)) tajDan.Remove(termin.Minut); // tu već jeste
    return slobodno;
});

raspored.MapPost("/termini/{id:int}/pomeri", async (int id, NovoVreme n, HttpContext c, Zakazivanje z) =>
    await z.Pomeri(Frizer(c).Id, id, n.Dan, n.Minut));

raspored.MapPost("/termini/{id:int}/otkazi", async (int id, HttpContext c, Zakazivanje z) =>
    await z.OtkaziKaoFrizer(Frizer(c).Id, id));

raspored.MapPost("/termini/{id:int}/nije-dosao", async (int id, HttpContext c, Zakazivanje z) =>
    await z.NijeDosao(Frizer(c).Id, id));

raspored.MapPost("/pauze", async (NovaPauza n, HttpContext c, Zakazivanje z) =>
    new { (await z.Blokiraj(Frizer(c), n.Dan, n.Od, n.Do, n.CeoDan)).Id });

raspored.MapDelete("/pauze/{id:int}", async (int id, HttpContext c, Zakazivanje z) => await z.Odblokiraj(Frizer(c).Id, id));

app.Run();

object ZaKlijenta(Termin t) => new
{
    t.Id, t.Dan, t.Minut, t.Trajanje, t.Cena, t.Status, t.StariDan, t.StariMinut, t.NovaPromena,
    frizer = t.FrizerId, usluga = t.UslugaId, pocetak = Vreme.Epoha(t.Dan, t.Minut),
};

static int KlijentId(HttpContext c) => (int)c.Items["klijent"]!;
static Frizer Frizer(HttpContext c) => (Frizer)c.Items["frizer"]!;
static async Task<Sesija?> NadjiSesiju(HttpContext c)
{
    var z = c.Request.Headers.Authorization.ToString();
    if (!z.StartsWith("Bearer ")) return null;
    var hash = Nalozi.Hash(z[7..]);
    var sada = c.RequestServices.GetRequiredService<TimeProvider>().GetUtcNow().UtcDateTime;
    return await c.RequestServices.GetRequiredService<Baza>().Sesije.AsNoTracking()
        .FirstOrDefaultAsync(s => s.TokenHash == hash && s.Istice > sada);
}

record NovaPrijava(string? Email, string? Kod, string? Ime, string? Telefon, string? Preporuka, string? Google);
record NoviTermin(string Frizer, string Usluga, DateOnly Dan, int Minut, int? Kupon);
record NovoVreme(DateOnly Dan, int Minut);
record NovaPauza(DateOnly Dan, int Od, int Do, bool CeoDan);
record Prijava(string Frizer, string? Lozinka);
record PushToken(string Token);

public partial class Program;
