package dev.oderyn.ctrldesk;

import org.json.JSONObject;

import java.io.ByteArrayOutputStream;
import java.io.IOException;
import java.io.InputStream;
import java.io.OutputStream;
import java.net.URLEncoder;
import java.nio.charset.StandardCharsets;
import java.security.MessageDigest;
import java.security.cert.CertificateException;
import java.security.cert.X509Certificate;
import java.time.LocalDate;

import javax.net.ssl.HttpsURLConnection;
import javax.net.ssl.SSLContext;
import javax.net.ssl.SSLSession;
import javax.net.ssl.TrustManager;
import javax.net.ssl.X509TrustManager;

final class DeskApi {
    static final class Rejected extends IOException {
        final int status;

        Rejected(int status) {
            super("HTTP " + status);
            this.status = status;
        }
    }

    private final PairEndpoint pc;
    private final SSLContext tls;
    private final byte[] pin;

    DeskApi(PairEndpoint endpoint) throws Exception {
        pc = endpoint;
        pin = new byte[32];
        for (int i = 0; i < pin.length; i++)
            pin[i] = (byte) Integer.parseInt(pc.pin.substring(2 * i, 2 * i + 2), 16);
        X509TrustManager pinned =
                new X509TrustManager() {
                    @Override
                    public void checkClientTrusted(X509Certificate[] chain, String auth)
                            throws CertificateException {
                        throw new CertificateException();
                    }

                    @Override
                    public void checkServerTrusted(X509Certificate[] chain, String auth)
                            throws CertificateException {
                        if (chain == null || chain.length == 0 || !matches(chain[0]))
                            throw new CertificateException("PC certificate changed");
                    }

                    @Override
                    public X509Certificate[] getAcceptedIssuers() {
                        return new X509Certificate[0];
                    }
                };
        tls = SSLContext.getInstance("TLS");
        tls.init(null, new TrustManager[] {pinned}, null);
    }

    private boolean matches(X509Certificate leaf) {
        try {
            leaf.checkValidity();
            return MessageDigest.isEqual(
                    pin, MessageDigest.getInstance("SHA-256").digest(leaf.getEncoded()));
        } catch (Exception e) {
            return false;
        }
    }

    private boolean verifiesHost(String name, SSLSession session) {
        String host =
                name.startsWith("[") && name.endsWith("]")
                        ? name.substring(1, name.length() - 1)
                        : name;
        try {
            return host.equalsIgnoreCase(pc.host)
                    && matches((X509Certificate) session.getPeerCertificates()[0]);
        } catch (Exception e) {
            return false;
        }
    }

    JSONObject call(String method, String path, String token, JSONObject input) throws Exception {
        return request(method, path, token, input, false);
    }

    void verifyDevice(String token) throws Exception {
        request("GET", "/v1/device", token, null, true);
    }

    static boolean confirmsDevice(int status, Object version) {
        return status == 200
                && (version instanceof Integer || version instanceof Long)
                && ((Number) version).longValue() == 1;
    }

    private JSONObject request(String method, String path, String token, JSONObject input, boolean deviceProbe)
            throws Exception {
        HttpsURLConnection link =
                (HttpsURLConnection) pc.url(path).openConnection(java.net.Proxy.NO_PROXY);
        try {
            link.setSSLSocketFactory(tls.getSocketFactory());
            link.setHostnameVerifier(this::verifiesHost);
            link.setInstanceFollowRedirects(false);
            link.setUseCaches(false);
            link.setConnectTimeout(4500);
            link.setReadTimeout(9000);
            link.setRequestMethod(method);
            link.setRequestProperty("Accept", "application/json");
            if (token != null) link.setRequestProperty("Authorization", "Bearer " + token);
            if (input != null) {
                byte[] body = input.toString().getBytes(StandardCharsets.UTF_8);
                link.setDoOutput(true);
                link.setFixedLengthStreamingMode(body.length);
                link.setRequestProperty("Content-Type", "application/json; charset=utf-8");
                try (OutputStream out = link.getOutputStream()) {
                    out.write(body);
                }
            }
            int status = link.getResponseCode();
            if (status < 200 || status >= 300) throw new Rejected(status);
            try (InputStream in = link.getInputStream();
                    ByteArrayOutputStream out = new ByteArrayOutputStream()) {
                byte[] block = new byte[8192];
                int count;
                while ((count = in.read(block)) != -1) {
                    if (out.size() + count > 8 * 1024 * 1024)
                        throw new IOException("Response too large");
                    out.write(block, 0, count);
                }
                JSONObject response = new JSONObject(out.toString("UTF-8"));
                if (deviceProbe && !confirmsDevice(status, response.opt("version")))
                    throw new org.json.JSONException("Unexpected device probe response");
                return response;
            }
        } finally {
            link.disconnect();
        }
    }

    JSONObject agenda(LocalDate first, LocalDate last, String token) throws Exception {
        return call("GET", "/v1/agenda?from=" + first + "&to=" + last, token, null);
    }

    static String taskPath(String id) throws Exception {
        return "/v1/tasks/" + URLEncoder.encode(id, "UTF-8").replace("+", "%20");
    }
}
