using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Npgsql;

namespace NaRedu;

public enum Status { Zakazan, OtkazaoKlijent, OtkazaoFrizer, NijeDosao }

public class Klijent
{
    public int Id { get; set; }
    public required string Ime { get; set; }
    public required string Telefon { get; set; }
    /// <summary>Null samo za probne naloge.</summary>
    public string? Email { get; set; }
    /// <summary>Kod koji klijent deli sa drugarima.</summary>
    public required string Kod { get; set; }
    public int? DoveoId { get; set; }
    /// <summary>Ukupan broj poseta koje su donele pečat.</summary>
    public int Pecata { get; set; }
}

/// <summary>Prijava na jednom uređaju, klijenta ili frizera. U bazi je samo heš tokena.</summary>
public class Sesija
{
    public int Id { get; set; }
    public required string TokenHash { get; set; }
    public int? KlijentId { get; set; }
    public string? FrizerId { get; set; }
    public DateTime Istice { get; set; }
    public string? PushToken { get; set; }
}

public class PrijavniKod
{
    public required string Email { get; set; }
    public required string KodHash { get; set; }
    public DateTime Poslat { get; set; }
    public int Pokusaja { get; set; }
}

public class Kupon
{
    public int Id { get; set; }
    public int KlijentId { get; set; }
    /// <summary>Zbog čega je dodeljen. Jedinstven je, pa ista zasluga ne može da donese dva kupona.</summary>
    public required string Izvor { get; set; }
    public int Popust { get; set; }
    public required string UslugaId { get; set; }
    /// <summary>Termin na kome je iskorišćen. Kad se termin otkaže, kupon ponovo važi.</summary>
    public int? TerminId { get; set; }
}

public class Termin
{
    public int Id { get; set; }
    public required string FrizerId { get; set; }
    public int KlijentId { get; set; }
    public Klijent? Klijent { get; set; }
    public required string UslugaId { get; set; }
    public DateOnly Dan { get; set; }
    public int Minut { get; set; }
    public int Trajanje { get; set; }
    public int Cena { get; set; }
    public Status Status { get; set; }
    /// <summary>Termin je prošao i nagrade za njega su dodeljene.</summary>
    public bool Obracunat { get; set; }

    /// <summary>Gde je termin bio pre nego što ga je frizer pomerio, dok klijent to ne vidi.</summary>
    public DateOnly? StariDan { get; set; }
    public int? StariMinut { get; set; }
    /// <summary>Frizer je pomerio ili otkazao termin, a klijent to još nije potvrdio.</summary>
    public bool NovaPromena { get; set; }
}

public class Blokada
{
    public int Id { get; set; }
    public required string FrizerId { get; set; }
    public DateOnly Dan { get; set; }
    public int Od { get; set; }
    public int Do { get; set; }
    public bool CeoDan { get; set; }
}

/// <summary>
/// Jedan zauzet korak od 15 minuta. Primarni ključ (frizer, dan, minut) je ono što sprečava
/// duple termine: baza odbija drugi upis, ma koliko zahteva stiglo u istom trenutku.
/// </summary>
public class Zauzeto
{
    public required string FrizerId { get; set; }
    public DateOnly Dan { get; set; }
    public int Minut { get; set; }
    public int? TerminId { get; set; }
    public int? BlokadaId { get; set; }
}

public class Baza(DbContextOptions<Baza> opcije) : DbContext(opcije)
{
    public DbSet<Klijent> Klijenti => Set<Klijent>();
    public DbSet<Sesija> Sesije => Set<Sesija>();
    public DbSet<PrijavniKod> Kodovi => Set<PrijavniKod>();
    public DbSet<Kupon> Kuponi => Set<Kupon>();
    public DbSet<Termin> Termini => Set<Termin>();
    public DbSet<Blokada> Blokade => Set<Blokada>();
    public DbSet<Zauzeto> Zauzeto => Set<Zauzeto>();

    protected override void OnModelCreating(ModelBuilder m)
    {
        m.Entity<Zauzeto>().HasKey(z => new { z.FrizerId, z.Dan, z.Minut });
        m.Entity<Zauzeto>().HasIndex(z => z.TerminId);
        m.Entity<Klijent>().HasIndex(k => k.Email).IsUnique();
        m.Entity<Klijent>().HasIndex(k => k.Kod).IsUnique();
        m.Entity<Sesija>().HasIndex(s => s.TokenHash).IsUnique();
        m.Entity<Sesija>().HasIndex(s => s.KlijentId);
        m.Entity<PrijavniKod>().HasKey(k => k.Email);
        m.Entity<Kupon>().HasIndex(k => k.Izvor).IsUnique();
        m.Entity<Kupon>().HasIndex(k => k.KlijentId);
        m.Entity<Termin>().HasIndex(t => t.KlijentId);
        m.Entity<Termin>().HasIndex(t => new { t.FrizerId, t.Dan });
        m.Entity<Blokada>().HasIndex(b => new { b.FrizerId, b.Dan });
    }

    public static bool VecPostoji(DbUpdateException e) =>
        e.InnerException is SqliteException { SqliteErrorCode: 19 }
            or PostgresException { SqlState: PostgresErrorCodes.UniqueViolation };

    /// <summary>Neon i Render daju adresu oblika postgres://ime:lozinka@host/baza, a Npgsql traži parove ključ=vrednost.</summary>
    public static string IzAdrese(string adresa)
    {
        var u = new Uri(adresa);
        var nalog = u.UserInfo.Split(':', 2);
        return new NpgsqlConnectionStringBuilder
        {
            Host = u.Host,
            Port = u.Port > 0 ? u.Port : 5432,
            Username = Uri.UnescapeDataString(nalog[0]),
            Password = Uri.UnescapeDataString(nalog.ElementAtOrDefault(1) ?? ""),
            Database = u.AbsolutePath.TrimStart('/'),
            SslMode = u.IsLoopback ? SslMode.Prefer : SslMode.VerifyFull,
        }.ConnectionString;
    }
}
