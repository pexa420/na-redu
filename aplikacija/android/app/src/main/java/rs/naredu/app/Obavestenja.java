package rs.naredu.app;

import android.Manifest;
import android.content.Intent;
import android.os.Build;
import androidx.core.app.NotificationManagerCompat;
import com.getcapacitor.JSArray;
import com.getcapacitor.JSObject;
import com.getcapacitor.PermissionState;
import com.getcapacitor.Plugin;
import com.getcapacitor.PluginCall;
import com.getcapacitor.PluginMethod;
import com.getcapacitor.annotation.CapacitorPlugin;
import com.getcapacitor.annotation.Permission;
import com.getcapacitor.annotation.PermissionCallback;
import com.google.firebase.messaging.FirebaseMessaging;
import java.lang.ref.WeakReference;
import org.json.JSONException;
import org.json.JSONObject;

/** Most između ekrana (js/telefon.js) i telefona: dozvola, oznaka za push i podsetnici. */
@CapacitorPlugin(name = "Obavestenja", permissions = @Permission(alias = "obavestenja", strings = { Manifest.permission.POST_NOTIFICATIONS }))
public class Obavestenja extends Plugin {

    private static WeakReference<Obavestenja> otvorena = new WeakReference<>(null);

    @Override
    public void load() {
        otvorena = new WeakReference<>(this);
        Podsetnik.napraviKanal(getContext());
    }

    /** Traži dozvolu za obaveštenja. Pre Androida 13 ona se ne traži. */
    @PluginMethod
    public void trazi(PluginCall call) {
        if (Build.VERSION.SDK_INT >= 33 && getPermissionState("obavestenja") != PermissionState.GRANTED) {
            requestPermissionForAlias("obavestenja", call, "odgovor");
        } else {
            odgovor(call);
        }
    }

    @PermissionCallback
    private void odgovor(PluginCall call) {
        JSObject o = new JSObject();
        o.put("dozvoljeno", NotificationManagerCompat.from(getContext()).areNotificationsEnabled());
        call.resolve(o);
    }

    /** Prijavljuje telefon kod Firebase-a. Oznaka stiže kasnije, u Poruke.onRegistered. */
    @PluginMethod
    public void prijavi(PluginCall call) {
        try {
            FirebaseMessaging.getInstance().register().addOnCompleteListener(t -> {
                if (t.isSuccessful()) call.resolve();
                else call.reject("Prijava za obaveštenja nije uspela", t.getException());
            });
        } catch (IllegalStateException e) {
            // Aplikacija je spakovana bez google-services.json: sve ostalo radi, samo nema push obaveštenja.
            call.reject("Firebase nije podešen", e);
        }
    }

    /** Zamenjuje sve podsetnike datim spiskom {id, pocetak, tekst}. */
    @PluginMethod
    public void podsetnici(PluginCall call) {
        JSArray termini = call.getArray("termini", new JSArray());
        Podsetnik.obrisiSve(getContext());
        try {
            for (int i = 0; i < termini.length(); i++) {
                JSONObject t = termini.getJSONObject(i);
                Podsetnik.postavi(getContext(), t.getInt("id"), t.getLong("pocetak"), t.getString("tekst"));
            }
            call.resolve();
        } catch (JSONException e) {
            call.reject("Neispravan spisak podsetnika", e);
        }
    }

    @PluginMethod
    public void podeli(PluginCall call) {
        Intent slanje = new Intent(Intent.ACTION_SEND).setType("text/plain").putExtra(Intent.EXTRA_TEXT, call.getString("tekst", ""));
        getActivity().startActivity(Intent.createChooser(slanje, null));
        call.resolve();
    }

    static void javiTelefon(String token) {
        Obavestenja o = otvorena.get();
        if (o == null) return;
        JSObject p = new JSObject();
        p.put("token", token);
        o.notifyListeners("telefon", p, true); // čuva se dok se ekran ne učita
    }

    static void javiPromenu() {
        Obavestenja o = otvorena.get();
        if (o != null) o.notifyListeners("promena", new JSObject());
    }
}
