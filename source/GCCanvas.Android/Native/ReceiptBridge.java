package kr.gccanvas.android;

import android.app.Activity;
import android.content.Context;
import android.content.pm.PackageManager;
import android.content.pm.ProviderInfo;
import android.content.pm.Signature;
import android.net.Uri;
import android.os.Build;
import android.os.Bundle;
import org.json.JSONObject;

import java.io.ByteArrayOutputStream;
import java.io.InputStream;
import java.nio.charset.StandardCharsets;
import java.security.MessageDigest;
import java.util.Locale;
import java.util.concurrent.ExecutorService;
import java.util.concurrent.Executors;
import java.util.concurrent.ThreadFactory;

/**
 * Minimal KoPatcher RuntimeReceipt reporter for GCCanvas.Android.
 * Runs off the Unity main thread and distinguishes queued vs acknowledged vs retryable_failure.
 */
public final class ReceiptBridge {
    private static final String PATCHER = "kr.kopatcher.app";
    private static final String CERT = "cd90ac8ff1ed0173defe6b8033e2edc6ba2acc17729cd19a126c73846d414e69";
    private static final int MAX_BUILD_JSON_BYTES = 8192;

    private static final ExecutorService EXECUTOR = Executors.newSingleThreadExecutor(new ThreadFactory() {
        @Override
        public Thread newThread(Runnable r) {
            Thread t = new Thread(r, "GCCanvas-Receipt");
            t.setDaemon(true);
            return t;
        }
    });

    private static final Object STATE_LOCK = new Object();
    private static long generation = 0L;
    private static volatile String lastState = "pending";

    private ReceiptBridge() {
    }

    public static String getLastState() {
        return lastState;
    }

    private static void setStateIfCurrent(long gen, String value) {
        synchronized (STATE_LOCK) {
            if (generation == gen) {
                lastState = value;
            }
        }
    }

    private static boolean isCurrent(long gen) {
        synchronized (STATE_LOCK) {
            return generation == gen;
        }
    }

    public static void report(Activity activity, final String status) {
        if (activity == null || status == null || status.isEmpty()) {
            synchronized (STATE_LOCK) {
                ++generation;
                lastState = "retryable_failure||invalid-args";
            }
            return;
        }
        final Context ctx = activity.getApplicationContext();
        final long gen;
        synchronized (STATE_LOCK) {
            gen = ++generation;
            lastState = "queued|" + status;
        }
        EXECUTOR.execute(new Runnable() {
            @Override
            public void run() {
                if (!isCurrent(gen)) {
                    return;
                }
                try {
                    PackageManager pm = ctx.getPackageManager();
                    ProviderInfo provider = pm.resolveContentProvider(PATCHER + ".runtime", 0);
                    if (provider == null || !PATCHER.equals(provider.packageName)) {
                        setStateIfCurrent(gen, "retryable_failure|" + status + "|provider-missing");
                        return;
                    }
                    Signature[] sigs = getSignerSignatures(pm);
                    if (sigs == null || sigs.length != 1) {
                        setStateIfCurrent(gen, "retryable_failure|" + status + "|signer-count");
                        return;
                    }
                    if (!CERT.equals(sha256Hex(sigs[0].toByteArray()))) {
                        setStateIfCurrent(gen, "retryable_failure|" + status + "|signer-mismatch");
                        return;
                    }
                    String job = readJobId(ctx);
                    if (job == null || job.isEmpty()) {
                        setStateIfCurrent(gen, "retryable_failure|" + status + "|job-missing");
                        return;
                    }
                    if (!isCurrent(gen)) {
                        return;
                    }
                    Uri uri = Uri.parse("content://" + PATCHER + ".runtime");
                    Bundle reply = ctx.getContentResolver().call(uri, "report-v1", job + "|" + status, null);
                    if (reply != null) {
                        setStateIfCurrent(gen, "acknowledged|" + status);
                    } else {
                        setStateIfCurrent(gen, "retryable_failure|" + status + "|rejected");
                    }
                } catch (Exception ex) {
                    setStateIfCurrent(gen, "retryable_failure|" + status + "|" + ex.getClass().getSimpleName());
                }
            }
        });
    }

    @SuppressWarnings("deprecation")
    private static Signature[] getSignerSignatures(PackageManager pm) throws PackageManager.NameNotFoundException {
        if (Build.VERSION.SDK_INT >= 28) {
            android.content.pm.SigningInfo info = pm.getPackageInfo(PATCHER, PackageManager.GET_SIGNING_CERTIFICATES).signingInfo;
            return info != null ? info.getApkContentsSigners() : null;
        }
        return pm.getPackageInfo(PATCHER, PackageManager.GET_SIGNATURES).signatures;
    }

    private static String readJobId(Context ctx) throws Exception {
        try (InputStream in = ctx.getAssets().open("kopatcher/build.json")) {
            ByteArrayOutputStream out = new ByteArrayOutputStream();
            byte[] buf = new byte[1024];
            int total = 0;
            int n;
            while ((n = in.read(buf)) >= 0) {
                total += n;
                if (total > MAX_BUILD_JSON_BYTES) {
                    throw new IllegalStateException("build.json exceeds size limit");
                }
                out.write(buf, 0, n);
            }
            JSONObject obj = new JSONObject(new String(out.toByteArray(), StandardCharsets.UTF_8));
            return obj.getString("job");
        }
    }

    private static String sha256Hex(byte[] data) throws Exception {
        byte[] digest = MessageDigest.getInstance("SHA-256").digest(data);
        StringBuilder sb = new StringBuilder(digest.length * 2);
        for (byte b : digest) {
            sb.append(String.format(Locale.ROOT, "%02x", b & 0xff));
        }
        return sb.toString();
    }
}
