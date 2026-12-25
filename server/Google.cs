using Google.Apis.Auth;

namespace NaRedu;

/// <summary>Sigurna: Google garantuje da je ovo i dalje njena adresa (Gmail ili firma na Google-u).</summary>
public record GoogleOsoba(string Email, string? Ime, bool Sigurna)
{
    public static bool JeSigurna(string email, bool potvrdjena, string? firma) =>
        potvrdjena && (email.EndsWith("@gmail.com", StringComparison.OrdinalIgnoreCase) || !string.IsNullOrEmpty(firma));
}

public interface IGoogle
{
    /// <summary>Javna oznaka aplikacije kod Google-a. Prazna kad prijava nije podešena.</summary>
    string KlijentId { get; }

    /// <summary>Vraća null kad potvrda nije prava, istekla je ili je izdata drugoj aplikaciji.</summary>
    Task<GoogleOsoba?> Proveri(string potvrda);
}

public class GooglePrijava(string klijentId, ILogger<GooglePrijava> log) : IGoogle
{
    public string KlijentId => klijentId;

    public async Task<GoogleOsoba?> Proveri(string potvrda)
    {
        // Bez oznake bi biblioteka prihvatila potvrdu izdatu bilo kojoj aplikaciji.
        if (klijentId == "") throw new Odbijeno(404, "Prijava preko Google-a još nije podešena. Nastavi na drugi način.");
        try
        {
            var p = await GoogleJsonWebSignature.ValidateAsync(potvrda, new() { Audience = [klijentId] });
            return p.Email is null ? null : new(p.Email, p.GivenName ?? p.Name,
                GoogleOsoba.JeSigurna(p.Email, p.EmailVerified, p.HostedDomain));
        }
        catch (Exception e) when (e is HttpRequestException or TaskCanceledException)
        {
            log.LogError(e, "Google ključevi nisu dostupni");
            throw new Odbijeno(502, "Google trenutno ne odgovara. Probaj ponovo ili nastavi mejlom.");
        }
        catch (Exception e) // besmislen tekst ne daje samo InvalidJwtException, nego i greške pri čitanju JSON-a
        {
            log.LogWarning("Google potvrda je odbijena: {Razlog}", e.Message);
            return null;
        }
    }
}
