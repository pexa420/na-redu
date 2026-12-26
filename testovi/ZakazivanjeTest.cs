using System.Collections.Concurrent;
using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using NaRedu;
using Xunit;

namespace NaRedu.Testovi;

/// <summary>Sat stoji na ponedeljku, 4. januara 2027. u 08:00 po Beogradu.</summary>
class Sat : TimeProvider
{
    public DateTimeOffset Trenutak = new(2027, 1, 4, 7, 0, 0, TimeSpan.Zero);
    public override DateTimeOffset GetUtcNow() => Trenutak;
}

class LazniPush : IPush
{
    public readonly ConcurrentQueue<(string Token, Dictionary<string, string> Podaci)> Poslato = new();
    public bool Vazi = true;
    public Task<bool> Posalji(string token, Dictionary<string, string> podaci)
    {
        Poslato.Enqueue((token, podaci));
        return Task.FromResult(Vazi);
    }
}

class LaznaPosta : IPosta
{
    public readonly ConcurrentQueue<(string Adresa, string Naslov, string Tekst, string Html)> Poslato = new();
    public bool Radi => true;
    public Task<bool> Posalji(string adresa, string naslov, string tekst, string html)
    {
        Poslato.Enqueue((adresa, naslov, tekst, html));
        return Task.FromResult(true);
    }
    public string Kod(string adresa) => Poslato.Last(m => m.Adresa == adresa.Trim().ToLowerInvariant() && m.Naslov.Contains("kod za prijavu")).Naslov[..6];
}

class LazniGoogle : IGoogle
{
    public readonly Dictionary<string, GoogleOsoba> Osobe = [];
    public string KlijentId => "probna-oznaka";
    public Task<GoogleOsoba?> Proveri(string potvrda) => Task.FromResult(Osobe.GetValueOrDefault(potvrda));
}

/// <summary>Pravi server u memoriji. Koristi SQLite, a na GitHub-u i Postgres kad je postavljen TEST_DATABASE_URL.</summary>
class Server : WebApplicationFactory<Program>
{
    public readonly Sat Sat = new();
    public readonly LazniPush Push = new();
    public readonly LaznaPosta Posta = new();
    public readonly LazniGoogle Google = new();
    readonly string fajl = Path.Combine(Path.GetTempPath(), $"naredu-{Guid.NewGuid():N}.db");
    readonly string demo;
    readonly string postgres = "";

    public Server(bool demo = false)
    {
        this.demo = demo ? "1" : "0";
        // Svaki test dobija svoju Postgres bazu, pa mogu da rade paralelno.
        if (Environment.GetEnvironmentVariable("TEST_DATABASE_URL") is { Length: > 0 } adresa)
            postgres = $"{adresa}_{Guid.NewGuid():N}";
    }

    protected override void ConfigureWebHost(IWebHostBuilder b)
    {
        b.UseSetting("DEMO", demo);
        b.UseSetting("RENDER_EXTERNAL_URL", "https://salon.primer.rs");
        b.UseSetting("SQLITE", fajl + ";Pooling=False");
        b.UseSetting("DATABASE_URL", postgres);
        b.UseSetting("PRIJAVA_U_MINUTU", "1000");
        b.UseSetting("LOZINKA_MARKO", "probna-lozinka");
        b.UseSetting("LOZINKA_JELENA", "druga-lozinka");
        b.ConfigureServices(s =>
        {
            s.Replace(ServiceDescriptor.Singleton<TimeProvider>(Sat));
            s.Replace(ServiceDescriptor.Singleton<IPush>(Push));
            s.Replace(ServiceDescriptor.Singleton<IPosta>(Posta));
            s.Replace(ServiceDescriptor.Singleton<IGoogle>(Google));
        });
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing && postgres != "")
        {
            using var baza = new Baza(new DbContextOptionsBuilder<Baza>().UseNpgsql(Baza.IzAdrese(postgres)).Options);
            baza.Database.EnsureDeleted();
        }
        base.Dispose(disposing);
        if (File.Exists(fajl)) File.Delete(fajl);
    }

    public async Task<HttpClient> Klijent(string ime = "Pera", string? email = null, string? preporuka = null)
    {
        var http = CreateClient();
        email ??= $"{Guid.NewGuid():N}@primer.rs";
        (await http.PostAsJsonAsync("/api/prijava/kod", new { email })).EnsureSuccessStatusCode();
        var kod = Posta.Kod(email);
        var nov = await (await http.PostAsJsonAsync("/api/prijava", new { email, kod })).Content.ReadFromJsonAsync<JsonElement>();
        Assert.True(nov.GetProperty("nov").GetBoolean());
        var odgovor = await http.PostAsJsonAsync("/api/prijava", new { email, kod, ime, telefon = "060 123 4567", preporuka });
        odgovor.EnsureSuccessStatusCode();
        return Prijavljen(http, await odgovor.Content.ReadFromJsonAsync<JsonElement>());
    }

    public async Task<HttpClient> Frizer(string id = "marko", string lozinka = "probna-lozinka")
    {
        var http = CreateClient();
        var odgovor = await http.PostAsJsonAsync("/api/frizer/prijava", new { frizer = id, lozinka });
        odgovor.EnsureSuccessStatusCode();
        return Prijavljen(http, await odgovor.Content.ReadFromJsonAsync<JsonElement>());
    }

    static HttpClient Prijavljen(HttpClient http, JsonElement odgovor)
    {
        http.DefaultRequestHeaders.Authorization = new("Bearer", odgovor.GetProperty("token").GetString());
        return http;
    }
}

public abstract class Osnova : IDisposable
{
    protected const string Utorak = "2027-01-05";
    private protected readonly Server server = new();
    public void Dispose() => server.Dispose();

    protected static Task<HttpResponseMessage> Zakazi(HttpClient k, int minut, string usluga = "sisanje", string dan = Utorak, string frizer = "marko") =>
        k.PostAsJsonAsync("/api/moji/termini", new { frizer, usluga, dan, minut });

    protected static async Task<int> Id(HttpResponseMessage o)
    {
        o.EnsureSuccessStatusCode();
        return (await o.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("id").GetInt32();
    }

    protected async Task<List<int>> Slobodno(string dan = Utorak, string usluga = "sisanje")
    {
        var sve = await server.CreateClient().GetFromJsonAsync<Dictionary<string, List<int>>>($"/api/slobodno?frizer=marko&usluga={usluga}");
        return sve![dan];
    }
}

public class DupliTerminiTest : Osnova
{
    [Fact]
    public async Task Od_trideset_istovremenih_zahteva_prolazi_tacno_jedan()
    {
        var klijenti = new List<HttpClient>();
        for (var i = 0; i < 30; i++) klijenti.Add(await server.Klijent($"Klijent {i}"));

        var odgovori = await Task.WhenAll(klijenti.Select(k => Zakazi(k, 600)));

        Assert.Single(odgovori, o => o.StatusCode == HttpStatusCode.OK);
        Assert.Equal(29, odgovori.Count(o => o.StatusCode == HttpStatusCode.Conflict));
    }

    [Fact]
    public async Task Istovremeni_termini_koji_se_samo_delimicno_preklapaju_ne_prolaze_oba()
    {
        var a = await server.Klijent("Ana");
        var b = await server.Klijent("Boba");
        // 10:00–11:00 i 10:30–11:30
        var odgovori = await Task.WhenAll(Zakazi(a, 600, "sisanje-brada"), Zakazi(b, 630, "sisanje-brada"));
        Assert.Single(odgovori, o => o.IsSuccessStatusCode);
    }

    [Fact]
    public async Task Susedni_termini_i_drugi_frizer_ne_smetaju()
    {
        var k = await server.Klijent();
        (await Zakazi(k, 600)).EnsureSuccessStatusCode();
        (await Zakazi(k, 630)).EnsureSuccessStatusCode();
        (await Zakazi(k, 720, frizer: "jelena")).EnsureSuccessStatusCode();
    }

    [Theory]
    [InlineData("2027-01-03", 600)] // juče
    [InlineData("2027-01-04", 480)] // danas, vreme koje je upravo prošlo
    [InlineData("2027-01-05", 525)] // pre početka smene
    [InlineData("2027-01-05", 1005)] // završava se posle kraja smene
    [InlineData("2027-01-05", 607)] // van koraka od 15 minuta
    [InlineData("2027-01-10", 600)] // nedelja
    [InlineData("2027-03-01", 600)] // predaleko
    public async Task Nemoguca_vremena_se_odbijaju(string dan, int minut) =>
        Assert.Equal(HttpStatusCode.BadRequest, (await Zakazi(await server.Klijent(), minut, dan: dan)).StatusCode);
}

public class PravilaTest : Osnova
{
    [Fact]
    public async Task Klijent_ima_najvise_tri_aktivna_termina()
    {
        var k = await server.Klijent();
        foreach (var m in new[] { 540, 570, 600 }) (await Zakazi(k, m)).EnsureSuccessStatusCode();
        Assert.Equal(HttpStatusCode.Conflict, (await Zakazi(k, 630)).StatusCode);
    }

    [Fact]
    public async Task Otkazan_termin_ponovo_postaje_slobodan()
    {
        var k = await server.Klijent();
        var id = await Id(await Zakazi(k, 600));
        Assert.DoesNotContain(600, await Slobodno());
        (await k.PostAsync($"/api/moji/termini/{id}/otkazi", null)).EnsureSuccessStatusCode();
        Assert.Contains(600, await Slobodno());
        Assert.Equal(HttpStatusCode.Conflict, (await k.PostAsync($"/api/moji/termini/{id}/otkazi", null)).StatusCode);
    }
}

public class PomeranjeTest : Osnova
{
    [Fact]
    public async Task Pomeranje_salje_obavestenje_sa_novim_vremenom()
    {
        var k = await server.Klijent();
        (await k.PutAsJsonAsync("/api/moji/telefon", new { token = "telefon-1" })).EnsureSuccessStatusCode();
        var id = await Id(await Zakazi(k, 600));
        var f = await server.Frizer();

        // Pomeranje za 15 minuta preklapa se sa starim mestom istog termina i mora da prođe.
        (await f.PostAsJsonAsync($"/api/raspored/termini/{id}/pomeri", new { dan = Utorak, minut = 615 })).EnsureSuccessStatusCode();

        var (token, podaci) = Assert.Single(server.Push.Poslato);
        Assert.Equal("telefon-1", token);
        Assert.Equal("pomeren", podaci["tip"]);
        Assert.Contains("utorak 5. 1. u 10:15", podaci["tekst"]);
        // 10:15 u Beogradu zimi je 09:15 UTC
        Assert.Equal(new DateTimeOffset(2027, 1, 5, 9, 15, 0, TimeSpan.Zero).ToUnixTimeMilliseconds().ToString(), podaci["pocetak"]);

        var moji = await k.GetFromJsonAsync<JsonElement>("/api/moji/termini");
        Assert.Equal(615, moji[0].GetProperty("minut").GetInt32());
        Assert.Equal(600, moji[0].GetProperty("stariMinut").GetInt32());
        Assert.Contains(645, await Slobodno());
        Assert.DoesNotContain(630, await Slobodno());
    }

    [Fact]
    public async Task Pomeranje_na_zauzeto_mesto_ne_menja_nista()
    {
        var k = await server.Klijent();
        var id = await Id(await Zakazi(k, 600));
        (await Zakazi(k, 660)).EnsureSuccessStatusCode();
        var f = await server.Frizer();
        Assert.Equal(HttpStatusCode.Conflict,
            (await f.PostAsJsonAsync($"/api/raspored/termini/{id}/pomeri", new { dan = Utorak, minut = 660 })).StatusCode);
        Assert.Empty(server.Push.Poslato);
        Assert.DoesNotContain(600, await Slobodno());
    }

    [Fact]
    public async Task Nevazeci_token_telefona_se_brise()
    {
        server.Push.Vazi = false;
        var k = await server.Klijent();
        await k.PutAsJsonAsync("/api/moji/telefon", new { token = "stari-telefon" });
        var prvi = await Id(await Zakazi(k, 600));
        var drugi = await Id(await Zakazi(k, 660));
        var f = await server.Frizer();
        (await f.PostAsync($"/api/raspored/termini/{prvi}/otkazi", null)).EnsureSuccessStatusCode();
        (await f.PostAsync($"/api/raspored/termini/{drugi}/otkazi", null)).EnsureSuccessStatusCode();
        Assert.Single(server.Push.Poslato);
    }
}

public class PauzeTest : Osnova
{
    [Fact]
    public async Task Pauza_ne_moze_preko_termina_a_slobodan_dan_sklanja_sve_termine()
    {
        var k = await server.Klijent();
        var id = await Id(await Zakazi(k, 600));
        var f = await server.Frizer();
        Task<HttpResponseMessage> Pauza(int od, int doKad, bool ceoDan = false) =>
            f.PostAsJsonAsync("/api/raspored/pauze", new { dan = Utorak, od, @do = doKad, ceoDan });

        Assert.Equal(HttpStatusCode.Conflict, (await Pauza(585, 615)).StatusCode);
        Assert.Equal(HttpStatusCode.Conflict, (await Pauza(0, 0, ceoDan: true)).StatusCode);
        (await Pauza(720, 750)).EnsureSuccessStatusCode();
        Assert.Equal(HttpStatusCode.Conflict, (await Zakazi(k, 720)).StatusCode);

        (await f.PostAsync($"/api/raspored/termini/{id}/otkazi", null)).EnsureSuccessStatusCode();
        var slobodanDan = await Id(await Pauza(0, 0, ceoDan: true));
        Assert.Empty(await Slobodno());
        (await f.DeleteAsync($"/api/raspored/pauze/{slobodanDan}")).EnsureSuccessStatusCode();
        Assert.Contains(720, await Slobodno());
    }
}

public class PristupTest : Osnova
{
    [Fact]
    public async Task Niko_ne_dira_tudje_termine()
    {
        var pera = await server.Klijent("Pera");
        var mika = await server.Klijent("Mika");
        var id = await Id(await Zakazi(pera, 600));
        var jelena = await server.Frizer("jelena", "druga-lozinka");

        Assert.Equal(HttpStatusCode.NotFound, (await mika.PostAsync($"/api/moji/termini/{id}/otkazi", null)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await jelena.PostAsync($"/api/raspored/termini/{id}/otkazi", null)).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await pera.GetAsync($"/api/raspored/?dan={Utorak}")).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await server.CreateClient().GetAsync("/api/moji/termini")).StatusCode);
        Assert.Equal(0, (await mika.GetFromJsonAsync<JsonElement>("/api/moji/termini")).GetArrayLength());
    }

    [Theory]
    [InlineData("marko", "pogrešna")]
    [InlineData("marko", null)]
    [InlineData("stefan", "")] // nema postavljenu lozinku na serveru
    [InlineData("nepostojeci", "x")]
    public async Task Frizer_bez_tacne_lozinke_ne_ulazi(string frizer, string? lozinka) =>
        Assert.Equal(HttpStatusCode.Unauthorized,
            (await server.CreateClient().PostAsJsonAsync("/api/frizer/prijava", new { frizer, lozinka })).StatusCode);

    [Fact]
    public async Task Probni_salon_ima_termine_i_pusta_frizera_bez_lozinke()
    {
        using var probni = new Server(demo: true);
        var salon = await probni.CreateClient().GetFromJsonAsync<JsonElement>("/api/salon");
        Assert.True(salon.GetProperty("probni").GetBoolean());
        var f = await probni.Frizer("marko", "");
        var dan = await f.GetFromJsonAsync<JsonElement>($"/api/raspored/?dan={Utorak}");
        Assert.NotEqual(0, dan.GetProperty("termini").GetArrayLength());
    }
}
