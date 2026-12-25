using FirebaseAdmin;
using FirebaseAdmin.Messaging;
using Google.Apis.Auth.OAuth2;

namespace NaRedu;

public interface IPush
{
    /// <summary>Vraća false samo kad telefon više ne postoji, pa token treba obrisati.</summary>
    /// <param name="token">Firebase Installation ID telefona.</param>
    Task<bool> Posalji(string token, Dictionary<string, string> podaci);
}

/// <summary>Kad Firebase nije podešen: termin se svejedno menja, a klijent promenu vidi kad otvori aplikaciju.</summary>
public class BezPusha(ILogger<BezPusha> log) : IPush
{
    public Task<bool> Posalji(string token, Dictionary<string, string> podaci)
    {
        log.LogWarning("Firebase nije podešen, obaveštenje nije poslato: {Naslov}", podaci["naslov"]);
        return Task.FromResult(true);
    }
}

public class FirebasePush : IPush
{
    readonly FirebaseMessaging poruke;
    readonly ILogger<FirebasePush> log;

    public FirebasePush(string kljucJson, ILogger<FirebasePush> log)
    {
        this.log = log;
        var app = FirebaseApp.Create(new AppOptions
        {
            Credential = CredentialFactory.FromJson<ServiceAccountCredential>(kljucJson).ToGoogleCredential(),
        });
        poruke = FirebaseMessaging.GetMessaging(app);
    }

    public async Task<bool> Posalji(string token, Dictionary<string, string> podaci)
    {
        try
        {
            // Samo "data", bez "notification": tako kod u telefonu radi i kad je aplikacija zatvorena.
            await poruke.SendAsync(new Message
            {
                Fid = token,
                Data = podaci,
                Android = new AndroidConfig { Priority = Priority.High, TimeToLive = TimeSpan.FromDays(2) },
            }).WaitAsync(TimeSpan.FromSeconds(10));
            return true;
        }
        catch (FirebaseMessagingException e) when (e.MessagingErrorCode == MessagingErrorCode.Unregistered)
        {
            return false;
        }
        catch (Exception e)
        {
            // Termin je već sačuvan; neuspelo obaveštenje ne sme da ga poništi.
            log.LogError(e, "Slanje obaveštenja nije uspelo");
            return true;
        }
    }
}
