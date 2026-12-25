using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Npgsql;

namespace NaRedu;

public enum Status { Zakazan, OtkazaoKlijent, OtkazaoFrizer }

public class Klijent
{
    public int Id { get; set; }
    public required string Ime { get; set; }
    public required string Telefon { get; set; }
    public required string TokenHash { get; set; }
    public string? PushToken { get; set; }
}

public class FrizerSesija
{
    public int Id { get; set; }
    public required string TokenHash { get; set; }
    public required string FrizerId { get; set; }
    public DateTime Istice { get; set; }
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
    public DbSet<FrizerSesija> Sesije => Set<FrizerSesija>();
    public DbSet<Termin> Termini => Set<Termin>();
    public DbSet<Blokada> Blokade => Set<Blokada>();
    public DbSet<Zauzeto> Zauzeto => Set<Zauzeto>();

    protected override void OnModelCreating(ModelBuilder m)
    {
        m.Entity<Zauzeto>().HasKey(z => new { z.FrizerId, z.Dan, z.Minut });
        m.Entity<Zauzeto>().HasIndex(z => z.TerminId);
        m.Entity<Klijent>().HasIndex(k => k.TokenHash).IsUnique();
        m.Entity<FrizerSesija>().HasIndex(s => s.TokenHash).IsUnique();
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
