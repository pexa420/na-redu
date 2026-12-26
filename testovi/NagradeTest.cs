using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using NaRedu;
using Xunit;

namespace NaRedu.Testovi;

public class NaloziTest : Osnova
{
    Task<HttpResponseMessage> Prijava(object telo) => server.CreateClient().PostAsJsonAsync("/api/prijava", telo);

    async Task<string> TraziKod(string email)
    {
        (await server.CreateClient().PostAsJsonAsync("/api/prijava/kod", new { email })).EnsureSuccessStatusCode();
        return server.Posta.Kod(email);
    }

    [Fact]
    public async Task Isti_mejl_na_drugom_telefonu_otvara_isti_nalog()
    {
        var prvi = await server.Klijent("Pera", "pera@primer.rs");
        (await Zakazi(prvi, 600)).EnsureSuccessStatusCode();
        server.Sat.Trenutak += TimeSpan.FromMinutes(2);

        var kod = await TraziKod(" Pera@Primer.rs ");
        var odgovor = await (await Prijava(new { email = "pera@primer.rs", kod })).Content.ReadFromJsonAsync<JsonElement>();
        var drugi = server.CreateClient();
        drugi.DefaultRequestHeaders.Authorization = new("Bearer", odgovor.GetProperty("token").GetString());
        Assert.Equal(1, (await drugi.GetFromJsonAsync<JsonElement>("/api/moji/termini")).GetArrayLength());

        // Odjava na jednom telefonu ne dira drugi.
        (await drugi.PostAsync("/api/moji/odjava", null)).EnsureSuccessStatusCode();
        Assert.Equal(HttpStatusCode.Unauthorized, (await drugi.GetAsync("/api/moji/termini")).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await prvi.GetAsync("/api/moji/termini")).StatusCode);
    }

    [Fact]
    public async Task Kod_ne_moze_da_se_pogadja_ni_da_se_koristi_dvaput()
    {
        var email = "mika@primer.rs";
        var kod = await TraziKod(email);
        var pogresan = kod == "000000" ? "000001" : "000000";
        for (var i = 0; i < 5; i++) Assert.Equal(HttpStatusCode.BadRequest, (await Prijava(new { email, kod = pogresan })).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await Prijava(new { email, kod, ime = "Mika", telefon = "0601234567" })).StatusCode);

        Assert.Equal(HttpStatusCode.TooManyRequests, (await server.CreateClient().PostAsJsonAsync("/api/prijava/kod", new { email })).StatusCode);
        server.Sat.Trenutak += TimeSpan.FromMinutes(2);
        kod = await TraziKod(email);
        var telo = new { email, kod, ime = "Mika", telefon = "0601234567" };
        Assert.Equal(HttpStatusCode.OK, (await Prijava(telo)).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await Prijava(telo)).StatusCode);

        server.Sat.Trenutak += TimeSpan.FromMinutes(2);
        kod = await TraziKod(email);
        server.Sat.Trenutak += TimeSpan.FromMinutes(11);
        Assert.Equal(HttpStatusCode.BadRequest, (await Prijava(new { email, kod })).StatusCode);
    }

    [Fact]
    public async Task Isti_zahtev_vise_puta_odjednom_zakazuje_jedan_termin()
    {
        var k = await server.Klijent("Pera", "pera@primer.rs");
        var odgovori = await Task.WhenAll(Enumerable.Range(0, 10).Select(_ => Zakazi(k, 600)));
        var ids = await Task.WhenAll(odgovori.Select(Id));
        Assert.Single(ids.Distinct());
        Assert.Single((await k.GetFromJsonAsync<JsonElement>("/api/moji/termini")).EnumerateArray());
        Assert.Single(server.Posta.Poslato, m => m.Naslov == "Termin je zakazan");
    }

    Task<HttpResponseMessage> Google(object telo) => server.CreateClient().PostAsJsonAsync("/api/prijava/google", telo);

    [Fact]
    public async Task Google_i_mejl_sa_istom_adresom_otvaraju_isti_nalog()
    {
        var mejlom = await server.Klijent("Pera", "pera@gmail.com");
        (await Zakazi(mejlom, 600)).EnsureSuccessStatusCode();
        server.Google.Osobe["pera"] = new("Pera@Gmail.com", "Petar", Sigurna: true);

        var odgovor = await (await Google(new { google = "pera" })).Content.ReadFromJsonAsync<JsonElement>();
        Assert.Equal("Pera", odgovor.GetProperty("ime").GetString());
        var googlom = server.CreateClient();
        googlom.DefaultRequestHeaders.Authorization = new("Bearer", odgovor.GetProperty("token").GetString());
        Assert.Equal(1, (await googlom.GetFromJsonAsync<JsonElement>("/api/moji/termini")).GetArrayLength());
    }

    [Fact]
    public async Task Prvi_put_preko_Googla_nalog_nastaje_tek_kad_stigne_ime()
    {
        server.Google.Osobe["mika"] = new("mika@gmail.com", "Mika", Sigurna: true);
        var prvi = await (await Google(new { google = "mika" })).Content.ReadFromJsonAsync<JsonElement>();
        Assert.True(prvi.GetProperty("nov").GetBoolean());
        Assert.Equal("Mika", prvi.GetProperty("ime").GetString());

        Assert.Equal(HttpStatusCode.BadRequest, (await Google(new { google = "mika", ime = "Mika", telefon = "0601234567", preporuka = "NEMA99" })).StatusCode);
        var drugi = await (await Google(new { google = "mika", ime = "Mika", telefon = "0601234567" })).Content.ReadFromJsonAsync<JsonElement>();
        Assert.False(string.IsNullOrEmpty(drugi.GetProperty("token").GetString()));
    }

    [Fact]
    public async Task Google_ne_moze_da_otvori_nalog_ako_adresa_nije_sigurno_njegova()
    {
        await server.Klijent("Pera", "pera@firma.rs");
        server.Google.Osobe["tudja"] = new("pera@firma.rs", "Pera", Sigurna: false);
        Assert.Equal(HttpStatusCode.BadRequest, (await Google(new { google = "tudja" })).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await Google(new { google = "lazna" })).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await Google(new { })).StatusCode);
    }

    [Theory]
    [InlineData("pera@gmail.com", true, null, true)]
    [InlineData("pera@firma.rs", true, "firma.rs", true)]
    [InlineData("pera@firma.rs", true, null, false)]
    [InlineData("pera@gmail.com", false, null, false)]
    [InlineData("pera@gmail.com.lazno.rs", true, null, false)]
    public void Google_adresa_je_sigurna_samo_kad_je_vodi_Google(string email, bool potvrdjena, string? firma, bool sigurna) =>
        Assert.Equal(sigurna, GoogleOsoba.JeSigurna(email, potvrdjena, firma));

    [Fact]
    public async Task Prava_provera_odbija_izmisljenu_potvrdu()
    {
        var log = Microsoft.Extensions.Logging.Abstractions.NullLogger<GooglePrijava>.Instance;
        Assert.Null(await new GooglePrijava("oznaka", log).Proveri("nije.prava.potvrda"));
        Assert.Null(await new GooglePrijava("oznaka", log).Proveri(""));
        await Assert.ThrowsAsync<Odbijeno>(() => new GooglePrijava("", log).Proveri("bilo.sta.ovde"));
    }

    [Theory]
    [InlineData("nije-mejl")]
    [InlineData("a@b")]
    [InlineData("Pera <pera@primer.rs>")]
    [InlineData(null)]
    public async Task Neispravna_adresa_se_odbija(string? email)
    {
        Assert.Equal(HttpStatusCode.BadRequest, (await server.CreateClient().PostAsJsonAsync("/api/prijava/kod", new { email })).StatusCode);
        Assert.Empty(server.Posta.Poslato);
    }

    [Fact]
    public async Task Klijent_dobija_mejl_za_svaku_promenu_termina()
    {
        var k = await server.Klijent("Pera", "pera@primer.rs");
        var f = await server.Frizer();
        var id = await Id(await Zakazi(k, 600));
        (await f.PostAsJsonAsync($"/api/raspored/termini/{id}/pomeri", new { dan = Utorak, minut = 660 })).EnsureSuccessStatusCode();
        (await f.PostAsync($"/api/raspored/termini/{id}/otkazi", null)).EnsureSuccessStatusCode();
        Assert.Equal(["Termin je zakazan", "Termin je pomeren", "Termin je otkazan"],
            server.Posta.Poslato.Where(m => m.Adresa == "pera@primer.rs").Skip(1).Select(m => m.Naslov));

        string Html(string naslov) => server.Posta.Poslato.Single(m => m.Naslov == naslov).Html;
        Assert.Contains("https://salon.primer.rs/#/termini", Html("Termin je zakazan"));
        Assert.Contains("1.200 din", Html("Termin je zakazan"));
        Assert.Contains("11:00</div>", Html("Termin je pomeren"));
        Assert.Contains("u 10:00</td>", Html("Termin je pomeren"));
        Assert.Contains("line-through", Html("Termin je otkazan"));
    }

    [Fact]
    public void Ime_u_mejlu_ne_moze_da_ubaci_html()
    {
        var salon = Salon.Ucitaj(Path.Combine(AppContext.BaseDirectory, "salon.json"));
        var html = new Mejl(salon, null).Html(new Pismo("Nagrada", "50%", "Popust", "<a href='http://zlo.rs'>Pera</a> je na šišanju.", []));
        Assert.DoesNotContain("<a ", html);
    }

    [Fact]
    public async Task Brisanje_naloga_uklanja_podatke_i_oslobadja_termin()
    {
        var k = await server.Klijent("Pera", "pera@primer.rs");
        (await Zakazi(k, 600)).EnsureSuccessStatusCode();
        (await k.DeleteAsync("/api/moji/nalog")).EnsureSuccessStatusCode();

        Assert.Contains(600, await Slobodno());
        Assert.Equal(HttpStatusCode.Unauthorized, (await k.GetAsync("/api/moji/nalog")).StatusCode);
        using var opseg = server.Services.CreateScope();
        Assert.False(await opseg.ServiceProvider.GetRequiredService<Baza>().Klijenti.AnyAsync(x => x.Ime == "Pera" || x.Email != null || x.Telefon != ""));
    }

    [Fact]
    public async Task Gost_postoji_samo_u_probnom_salonu()
    {
        Assert.Equal(HttpStatusCode.NotFound, (await server.CreateClient().PostAsJsonAsync("/api/gost", new { ime = "Gost" })).StatusCode);

        using var probni = new Server(demo: true);
        var o = await (await probni.CreateClient().PostAsJsonAsync("/api/gost", new { ime = "Gost" })).Content.ReadFromJsonAsync<JsonElement>();
        var http = probni.CreateClient();
        http.DefaultRequestHeaders.Authorization = new("Bearer", o.GetProperty("token").GetString());
        var nalog = await http.GetFromJsonAsync<JsonElement>("/api/moji/nalog");
        Assert.Equal(2, nalog.GetProperty("pecata").GetInt32());
        Assert.Equal(100, Assert.Single(nalog.GetProperty("kuponi").EnumerateArray()).GetProperty("popust").GetInt32());
    }
}

public class NagradeTest : Osnova
{
    static Task<JsonElement> Nalog(HttpClient k) => k.GetFromJsonAsync<JsonElement>("/api/moji/nalog");
    static List<(int Id, int Popust, string Vrsta)> Kuponi(JsonElement nalog) => nalog.GetProperty("kuponi").EnumerateArray()
        .Select(k => (k.GetProperty("id").GetInt32(), k.GetProperty("popust").GetInt32(), k.GetProperty("vrsta").GetString()!)).ToList();

    static Task<HttpResponseMessage> SaKuponom(HttpClient k, int minut, int kupon, string usluga = "sisanje") =>
        k.PostAsJsonAsync("/api/moji/termini", new { frizer = "marko", usluga, dan = Utorak, minut, kupon });

    static async Task<int> Cena(HttpResponseMessage o)
    {
        o.EnsureSuccessStatusCode();
        return (await o.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("cena").GetInt32();
    }

    async Task Obracunaj()
    {
        using var opseg = server.Services.CreateScope();
        await opseg.ServiceProvider.GetRequiredService<Nagrade>().Obracunaj();
    }

    /// <summary>Upisuje posete iz prošlosti, da test ne mora da zakazuje i čeka svaku.</summary>
    async Task Posete(string ime, int koliko, string usluga = "sisanje", int cena = 1200)
    {
        using var opseg = server.Services.CreateScope();
        var baza = opseg.ServiceProvider.GetRequiredService<Baza>();
        var id = await baza.Klijenti.Where(k => k.Ime == ime).Select(k => k.Id).SingleAsync();
        for (var i = 1; i <= koliko; i++)
            baza.Termini.Add(new Termin { KlijentId = id, FrizerId = "marko", UslugaId = usluga, Dan = new DateOnly(2026, 12, i), Minut = 600, Trajanje = 30, Cena = cena });
        await baza.SaveChangesAsync();
    }

    [Fact]
    public async Task Pet_poseta_donosi_tacno_jedno_besplatno_sisanje()
    {
        var k = await server.Klijent("Pera");
        await Posete("Pera", 4);
        await Obracunaj();
        Assert.Equal(4, (await Nalog(k)).GetProperty("pecata").GetInt32());
        Assert.Empty(Kuponi(await Nalog(k)));

        await Posete("Pera", 1);
        // Obračun iz više mesta odjednom ne sme da dodeli dva kupona.
        await Task.WhenAll(Enumerable.Range(0, 5).Select(_ => Obracunaj()));
        var nalog = await Nalog(k);
        Assert.Equal(0, nalog.GetProperty("pecata").GetInt32());
        var kupon = Assert.Single(Kuponi(nalog));
        Assert.Equal((100, "pecati"), (kupon.Popust, kupon.Vrsta));
        Assert.Contains(server.Posta.Poslato, m => m.Naslov == "Imaš besplatno šišanje");
        Assert.Equal(0, await Cena(await SaKuponom(k, 600, kupon.Id)));
        // Isti zahtev još jednom (odgovor se izgubio): isti termin i ista cena, a ne „zauzeto“.
        Assert.Equal(0, await Cena(await SaKuponom(k, 600, kupon.Id)));
    }

    [Fact]
    public async Task Besplatne_posete_i_usluge_bez_pecata_se_ne_broje()
    {
        var k = await server.Klijent("Pera");
        await Posete("Pera", 3, cena: 0);
        await Posete("Pera", 3, usluga: "brada");
        await Obracunaj();
        Assert.Equal(0, (await Nalog(k)).GetProperty("pecata").GetInt32());
    }

    [Fact]
    public async Task Pecat_stize_dva_sata_posle_termina_a_ne_stize_ako_klijent_nije_dosao()
    {
        var k = await server.Klijent("Pera");
        var f = await server.Frizer();
        (await Zakazi(k, 600)).EnsureSuccessStatusCode();
        var propusten = await Id(await Zakazi(k, 630));
        Assert.Equal(HttpStatusCode.Conflict, (await f.PostAsync($"/api/raspored/termini/{propusten}/nije-dosao", null)).StatusCode);

        // Utorak 11:30 u Beogradu
        server.Sat.Trenutak = new(2027, 1, 5, 10, 30, 0, TimeSpan.Zero);
        await Obracunaj();
        Assert.Equal(0, (await Nalog(k)).GetProperty("pecata").GetInt32());
        (await f.PostAsync($"/api/raspored/termini/{propusten}/nije-dosao", null)).EnsureSuccessStatusCode();

        server.Sat.Trenutak = new(2027, 1, 5, 13, 0, 0, TimeSpan.Zero);
        await Obracunaj();
        Assert.Equal(1, (await Nalog(k)).GetProperty("pecata").GetInt32());
    }

    [Fact]
    public async Task Preporuka_daje_popust_drugaru_odmah_a_onome_ko_je_preporucio_posle_sisanja()
    {
        var pera = await server.Klijent("Pera");
        var kod = (await Nalog(pera)).GetProperty("kod").GetString()!;
        var mika = await server.Klijent("Mika", preporuka: kod.ToLowerInvariant());

        var popust = Assert.Single(Kuponi(await Nalog(mika)));
        Assert.Equal((20, "drugar"), (popust.Popust, popust.Vrsta));
        Assert.Equal(960, await Cena(await SaKuponom(mika, 600, popust.Id)));
        (await Zakazi(mika, 660)).EnsureSuccessStatusCode();
        await Obracunaj();
        Assert.Empty(Kuponi(await Nalog(pera))); // samo zakazivanje nije dovoljno

        server.Sat.Trenutak += TimeSpan.FromDays(2);
        await Obracunaj();
        var nagrada = Assert.Single(Kuponi(await Nalog(pera))); // dva Mikina termina, jedan kupon
        Assert.Equal((50, "preporuka"), (nagrada.Popust, nagrada.Vrsta));
        Assert.Equal(1, (await Nalog(pera)).GetProperty("dovedeno").GetInt32());
    }

    [Fact]
    public async Task Svoj_nepostojeci_i_zakasneli_kod_se_odbijaju()
    {
        var pera = await server.Klijent("Pera");
        var mika = await server.Klijent("Mika");
        var perinKod = (await Nalog(pera)).GetProperty("kod").GetString();
        var mikinKod = (await Nalog(mika)).GetProperty("kod").GetString();
        async Task<HttpStatusCode> Upisi(HttpClient k, string? preporuka) =>
            (await k.PostAsJsonAsync("/api/moji/preporuka", new { preporuka })).StatusCode;

        Assert.Equal(HttpStatusCode.BadRequest, await Upisi(pera, perinKod));
        Assert.Equal(HttpStatusCode.BadRequest, await Upisi(pera, "NEMA00"));
        Assert.Equal(HttpStatusCode.OK, await Upisi(mika, perinKod));
        Assert.Equal(HttpStatusCode.Conflict, await Upisi(mika, perinKod));
        (await Zakazi(pera, 600)).EnsureSuccessStatusCode();
        Assert.Equal(HttpStatusCode.Conflict, await Upisi(pera, mikinKod));
    }

    [Fact]
    public async Task Kupon_vazi_jednom_samo_vlasniku_i_vraca_se_posle_otkazivanja()
    {
        var pera = await server.Klijent("Pera");
        var mika = await server.Klijent("Mika", preporuka: (await Nalog(pera)).GetProperty("kod").GetString());
        var kupon = Assert.Single(Kuponi(await Nalog(mika))).Id;

        Assert.Equal(HttpStatusCode.Conflict, (await SaKuponom(pera, 600, kupon)).StatusCode);
        Assert.Equal(HttpStatusCode.Conflict, (await SaKuponom(mika, 600, kupon, usluga: "brada")).StatusCode);
        Assert.Contains(600, await Slobodno()); // odbijen kupon ne ostavlja zauzeto mesto

        var odgovori = await Task.WhenAll(SaKuponom(mika, 600, kupon), SaKuponom(mika, 660, kupon));
        var uspeo = Assert.Single(odgovori, o => o.IsSuccessStatusCode);
        Assert.Empty(Kuponi(await Nalog(mika)));

        (await mika.PostAsync($"/api/moji/termini/{await Id(uspeo)}/otkazi", null)).EnsureSuccessStatusCode();
        Assert.Single(Kuponi(await Nalog(mika)));
    }
}
