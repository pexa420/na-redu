package rs.naredu.app;

import androidx.annotation.NonNull;
import com.google.firebase.messaging.FirebaseMessagingService;
import com.google.firebase.messaging.RemoteMessage;
import java.util.Map;

/** Prima poruke sa servera i kad je aplikacija zatvorena: prikaže obaveštenje i odmah pomeri podsetnik. */
public class Poruke extends FirebaseMessagingService {

    @Override
    public void onRegistered(@NonNull String oznaka) {
        Obavestenja.javiTelefon(oznaka);
    }

    @Override
    public void onMessageReceived(@NonNull RemoteMessage poruka) {
        Map<String, String> p = poruka.getData();
        if (p.get("terminId") == null) return;
        int id = Integer.parseInt(p.get("terminId"));
        if ("pomeren".equals(p.get("tip"))) Podsetnik.postavi(this, id, Long.parseLong(p.get("pocetak")), p.get("podsetnik"));
        else Podsetnik.obrisi(this, id);
        Podsetnik.prikazi(this, id, p.get("naslov"), p.get("tekst"));
        Obavestenja.javiPromenu();
    }
}
