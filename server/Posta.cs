namespace NaRedu;

public interface IPosta
{
    bool Radi { get; }

    /// <summary>Vraća false kad mejl nije primljen za slanje. Nikad ne baca grešku.</summary>
    Task<bool> Posalji(string adresa, string naslov, string tekst, string html);
}

/// <summary>
/// Kad slanje nije podešeno. Uz POSTA=konzola (samo za rad na računaru) mejlovi se ispisuju u konzoli,
/// da prijava može da se isproba bez pravog slanja.
/// </summary>
public class BezPoste(bool konzola, ILogger<BezPoste> log) : IPosta
{
    public bool Radi => konzola;

    public Task<bool> Posalji(string adresa, string naslov, string tekst, string html)
    {
        if (konzola) log.LogWarning("Mejl za {Adresa}: {Naslov}\n{Tekst}", adresa, naslov, tekst);
        return Task.FromResult(konzola);
    }
}

/// <summary>Brevo preko HTTPS-a, jer besplatan Render blokira SMTP.</summary>
public class BrevoPosta(string kljuc, string posiljalac, Salon salon, ILogger<BrevoPosta> log) : IPosta
{
    static readonly HttpClient Http = new() { Timeout = TimeSpan.FromSeconds(15) };

    public bool Radi => true;

    public async Task<bool> Posalji(string adresa, string naslov, string tekst, string html)
    {
        try
        {
            using var zahtev = new HttpRequestMessage(HttpMethod.Post, "https://api.brevo.com/v3/smtp/email")
            {
                Content = JsonContent.Create(new
                {
                    sender = new { name = salon.Naziv, email = posiljalac },
                    to = new[] { new { email = adresa } },
                    subject = naslov,
                    htmlContent = html,
                    // Za programe koji ne prikazuju HTML.
                    textContent = $"{tekst}\n\n{salon.Naziv}\n{salon.Adresa}",
                }),
            };
            zahtev.Headers.Add("api-key", kljuc);
            using var odgovor = await Http.SendAsync(zahtev);
            if (odgovor.IsSuccessStatusCode) return true;
            log.LogError("Brevo je odbio mejl: {Kod} {Razlog}", (int)odgovor.StatusCode, await odgovor.Content.ReadAsStringAsync());
        }
        catch (Exception e)
        {
            log.LogError(e, "Slanje mejla nije uspelo");
        }
        return false;
    }
}
