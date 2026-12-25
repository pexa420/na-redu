package rs.naredu.app;

import androidx.core.content.ContextCompat;
import androidx.credentials.ClearCredentialStateRequest;
import androidx.credentials.CredentialManager;
import androidx.credentials.CredentialManagerCallback;
import androidx.credentials.GetCredentialRequest;
import androidx.credentials.GetCredentialResponse;
import androidx.credentials.exceptions.ClearCredentialException;
import androidx.credentials.exceptions.GetCredentialCancellationException;
import androidx.credentials.exceptions.GetCredentialException;
import com.getcapacitor.JSObject;
import com.getcapacitor.Plugin;
import com.getcapacitor.PluginCall;
import com.getcapacitor.PluginMethod;
import com.getcapacitor.annotation.CapacitorPlugin;
import com.google.android.libraries.identity.googleid.GetSignInWithGoogleOption;
import com.google.android.libraries.identity.googleid.GoogleIdTokenCredential;

/** Izbor Google naloga na telefonu. Google ne dozvoljava prijavu kroz WebView, pa mora ovuda. */
@CapacitorPlugin(name = "GooglePrijava")
public class GooglePrijava extends Plugin {

    /** Vraća {potvrda} koju proverava server, ili prazan odgovor kad korisnik odustane. */
    @PluginMethod
    public void prijavi(PluginCall call) {
        GetCredentialRequest zahtev = new GetCredentialRequest.Builder()
            .addCredentialOption(new GetSignInWithGoogleOption.Builder(call.getString("klijent", "")).build())
            .build();
        CredentialManager.create(getContext()).getCredentialAsync(getActivity(), zahtev, null, ContextCompat.getMainExecutor(getContext()),
            new CredentialManagerCallback<GetCredentialResponse, GetCredentialException>() {
                @Override
                public void onResult(GetCredentialResponse odgovor) {
                    try {
                        JSObject o = new JSObject();
                        o.put("potvrda", GoogleIdTokenCredential.createFrom(odgovor.getCredential().getData()).getIdToken());
                        call.resolve(o);
                    } catch (RuntimeException e) {
                        call.reject("Google je vratio neočekivan odgovor", e);
                    }
                }

                @Override
                public void onError(GetCredentialException e) {
                    if (e instanceof GetCredentialCancellationException) call.resolve();
                    else call.reject("Google prijava nije uspela", e);
                }
            });
    }

    @PluginMethod
    public void odjavi(PluginCall call) {
        CredentialManager.create(getContext()).clearCredentialStateAsync(new ClearCredentialStateRequest(), null, ContextCompat.getMainExecutor(getContext()),
            new CredentialManagerCallback<Void, ClearCredentialException>() {
                @Override
                public void onResult(Void nista) { call.resolve(); }

                @Override
                public void onError(ClearCredentialException e) { call.reject("Odjava sa Google-a nije uspela", e); }
            });
    }
}
