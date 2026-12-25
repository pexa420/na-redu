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
builder.Services.AddSingleton(TimeProvider.System);
builder.Services.AddSingleton<Demo>();
builder.Services.AddScoped<Zakazivanje>();
builder.Services.AddDbContext<Baza>(o =>
{
    if (cfg["DATABASE_URL"] is { Length: > 0 } adresa) o.UseNpgsql(Baza.IzAdrese(adresa));
    else o.UseSqlite($"Data Source={cfg["SQLITE"] ?? "naredu.db"}");
});
if (cfg["FIREBASE_KLJUC"] is { Length: > 0 } kljuc)
    builder.Services.AddSingleton<IPush>(s => new FirebasePush(kljuc, s.GetRequiredService<ILogger<FirebasePush>>()));
else
    builder.Services.AddSingleton<IPush, BezPusha>();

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

api.MapGet("/salon", async (Demo demo, TimeProvider sat) =>
{
    if (probni) await demo.Dopuni();
    var (danas, sada) = Vreme.Sada(sat);
    return new { probni, danas, sada, korak = Vreme.Korak, salon.Naziv, salon.Adresa, salon.Telefon, salon.Usluge, salon.Frizeri };
});

api.MapGet("/slobodno", async (string frizer, string usluga, Zakazivanje z) =>
    await z.Slobodno(salon.NadjiFrizera(frizer) ?? throw new Odbijeno(404, "Frizer ne postoji."),
        (salon.NadjiUslugu(usluga) ?? throw new Odbijeno(404, "Usluga ne postoji.")).Trajanje));

// ---- Klijent ----

api.MapPost("/klijent", async (NoviKlijent n, Baza baza) =>
{
    var ime = n.Ime?.Trim() ?? "";
    var telefon = n.Telefon?.Trim() ?? "";
    if (ime.Length is < 2 or > 40) throw new Odbijeno(400, "Upiši ime (2 do 40 slova).");
    // Probni salon ne traži broj, jer raspored vidi svako ko ga isprobava.
    if (probni) telefon = "";
    else if (telefon.Count(char.IsAsciiDigit) is < 8 or > 15 || telefon.Any(z => !char.IsAsciiDigit(z) && !" +/-()".Contains(z)))
        throw new Odbijeno(400, "Upiši ispravan broj telefona.");
    var token = NoviToken();
    baza.Klijenti.Add(new Klijent { Ime = ime, Telefon = telefon, TokenHash = Hash(token) });
    await baza.SaveChangesAsync();
    return new { token, ime };
}).RequireRateLimiting("prijava");

var moji = api.MapGroup("/moji").AddEndpointFilter(async (c, dalje) =>
{
    var hash = HashIzZaglavlja(c.HttpContext);
    var klijent = await c.HttpContext.RequestServices.GetRequiredService<Baza>().Klijenti.AsNoTracking()
        .FirstOrDefaultAsync(k => k.TokenHash == hash);
    if (klijent is null) return Results.Json(new { poruka = "Prijavi se ponovo." }, statusCode: 401);
    c.HttpContext.Items["klijent"] = klijent.Id;
    return await dalje(c);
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
    salon.NadjiUslugu(n.Usluga) ?? throw new Odbijeno(404, "Usluga ne postoji."), n.Dan, n.Minut)));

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
    var klijent = KlijentId(c);
    // Jedan telefon javlja samo jednom klijentu, onom koji je poslednji prijavljen.
    await baza.Klijenti.Where(k => k.PushToken == p.Token && k.Id != klijent)
        .ExecuteUpdateAsync(s => s.SetProperty(k => k.PushToken, (string?)null));
    await baza.Klijenti.Where(k => k.Id == klijent).ExecuteUpdateAsync(s => s.SetProperty(k => k.PushToken, p.Token));
});

// ---- Frizer ----

api.MapPost("/frizer/prijava", async (Prijava p, Baza baza, TimeProvider sat) =>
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
    var token = NoviToken();
    var sada = sat.GetUtcNow().UtcDateTime;
    await baza.Sesije.Where(s => s.Istice < sada).ExecuteDeleteAsync();
    baza.Sesije.Add(new FrizerSesija { TokenHash = Hash(token), FrizerId = frizer.Id, Istice = sada.AddDays(30) });
    await baza.SaveChangesAsync();
    return new { token, frizer = frizer.Id };
}).RequireRateLimiting("prijava");

var raspored = api.MapGroup("/raspored").AddEndpointFilter(async (c, dalje) =>
{
    var hash = HashIzZaglavlja(c.HttpContext);
    var sada = c.HttpContext.RequestServices.GetRequiredService<TimeProvider>().GetUtcNow().UtcDateTime;
    var sesija = await c.HttpContext.RequestServices.GetRequiredService<Baza>().Sesije.AsNoTracking()
        .FirstOrDefaultAsync(s => s.TokenHash == hash && s.Istice > sada);
    if (sesija is null || salon.NadjiFrizera(sesija.FrizerId) is not { } frizer)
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
    var blokade = await baza.Blokade.AsNoTracking().Where(b => b.FrizerId == frizer.Id && b.Dan == dan).OrderBy(b => b.Od).ToListAsync();
    var smena = frizer.Smena(dan);
    return new
    {
        smena = smena is var (od, doKad) ? new { od, @do = doKad } : null,
        termini = termini.Select(t => new
        {
            t.Id, t.Dan, t.Minut, t.Trajanje, t.Cena, t.Status, usluga = t.UslugaId,
            klijent = t.Klijent!.Ime, telefon = t.Klijent.Telefon, pomeren = t.NovaPromena,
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
static string NoviToken() => Convert.ToHexString(RandomNumberGenerator.GetBytes(32));
static string Hash(string token) => Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(token)));
static string HashIzZaglavlja(HttpContext c)
{
    var z = c.Request.Headers.Authorization.ToString();
    return Hash(z.StartsWith("Bearer ") ? z[7..] : "");
}

record NoviKlijent(string? Ime, string? Telefon);
record NoviTermin(string Frizer, string Usluga, DateOnly Dan, int Minut);
record NovoVreme(DateOnly Dan, int Minut);
record NovaPauza(DateOnly Dan, int Od, int Do, bool CeoDan);
record Prijava(string Frizer, string? Lozinka);
record PushToken(string Token);

public partial class Program;
