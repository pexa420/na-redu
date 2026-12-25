package rs.naredu.app;

import android.app.AlarmManager;
import android.app.NotificationChannel;
import android.app.NotificationManager;
import android.app.PendingIntent;
import android.content.BroadcastReceiver;
import android.content.Context;
import android.content.Intent;
import android.content.SharedPreferences;
import androidx.core.app.NotificationCompat;
import androidx.core.app.NotificationManagerCompat;
import java.util.Map;

/** Podsetnik dva sata pre termina. Radi bez interneta, a preživi i gašenje telefona. */
public class Podsetnik extends BroadcastReceiver {

    private static final String KANAL = "termini";
    private static final long UNAPRED = 2 * 60 * 60 * 1000L;

    /** Budi se kad dođe vreme podsetnika, ali i posle paljenja telefona ili nove verzije, kad Android obriše alarme. */
    @Override
    public void onReceive(Context c, Intent namera) {
        if (namera.getAction() != null) {
            for (Map.Entry<String, ?> e : zapisi(c).getAll().entrySet()) {
                String[] delovi = ((String) e.getValue()).split("\\|", 2);
                postavi(c, Integer.parseInt(e.getKey()), Long.parseLong(delovi[0]), delovi[1]);
            }
            return;
        }
        int id = namera.getIntExtra("id", 0);
        zapisi(c).edit().remove(String.valueOf(id)).apply();
        prikazi(c, id, "Uskoro si na redu", namera.getStringExtra("tekst"));
    }

    static void postavi(Context c, int id, long pocetak, String tekst) {
        obrisi(c, id);
        long kada = pocetak - UNAPRED;
        if (kada <= System.currentTimeMillis()) return;
        zapisi(c).edit().putString(String.valueOf(id), pocetak + "|" + tekst).apply();
        // Android sme da ga pomeri za nekoliko minuta, pa nije potrebna posebna dozvola za tačan alarm.
        c.getSystemService(AlarmManager.class).setAndAllowWhileIdle(AlarmManager.RTC_WAKEUP, kada, namera(c, id, tekst));
    }

    static void obrisi(Context c, int id) {
        zapisi(c).edit().remove(String.valueOf(id)).apply();
        c.getSystemService(AlarmManager.class).cancel(namera(c, id, ""));
    }

    static void obrisiSve(Context c) {
        for (String id : zapisi(c).getAll().keySet()) obrisi(c, Integer.parseInt(id));
    }

    static void napraviKanal(Context c) {
        c.getSystemService(NotificationManager.class).createNotificationChannel(
            new NotificationChannel(KANAL, "Tvoji termini", NotificationManager.IMPORTANCE_HIGH));
    }

    static void prikazi(Context c, int id, String naslov, String tekst) {
        napraviKanal(c);
        NotificationManagerCompat obavestenja = NotificationManagerCompat.from(c);
        if (!obavestenja.areNotificationsEnabled()) return;
        PendingIntent otvori = PendingIntent.getActivity(c, 0,
            new Intent(c, MainActivity.class).addFlags(Intent.FLAG_ACTIVITY_NEW_TASK),
            PendingIntent.FLAG_IMMUTABLE | PendingIntent.FLAG_UPDATE_CURRENT);
        try {
            obavestenja.notify(id, new NotificationCompat.Builder(c, KANAL)
                .setSmallIcon(R.drawable.ic_obavestenje)
                .setColor(0xFF1C4736)
                .setContentTitle(naslov)
                .setContentText(tekst)
                .setStyle(new NotificationCompat.BigTextStyle().bigText(tekst))
                .setPriority(NotificationCompat.PRIORITY_HIGH)
                .setContentIntent(otvori)
                .setAutoCancel(true)
                .build());
        } catch (SecurityException e) {
            // Dozvola je povučena baš između provere i slanja.
        }
    }

    private static SharedPreferences zapisi(Context c) {
        return c.getSharedPreferences("podsetnici", Context.MODE_PRIVATE);
    }

    private static PendingIntent namera(Context c, int id, String tekst) {
        return PendingIntent.getBroadcast(c, id,
            new Intent(c, Podsetnik.class).putExtra("id", id).putExtra("tekst", tekst),
            PendingIntent.FLAG_IMMUTABLE | PendingIntent.FLAG_UPDATE_CURRENT);
    }
}
