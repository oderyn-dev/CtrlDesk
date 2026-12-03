package dev.oderyn.ctrldesk;

import java.net.Inet6Address;
import java.net.InetAddress;
import java.net.URI;
import java.net.URL;
import java.net.URLDecoder;
import java.nio.charset.StandardCharsets;
import java.util.HashMap;
import java.util.Locale;
import java.util.Map;

final class PairEndpoint {
    final String host, pin, code;
    final int port;

    PairEndpoint(String host, int port, String pin, String code) {
        this.host = host;
        this.port = port;
        this.pin = pin;
        this.code = code;
    }

    static PairEndpoint parse(String link) throws Exception {
        String input = link.trim();
        if (input.length() > 2048) throw invalid();
        URI uri = new URI(input);
        if (!"ctrldesk".equalsIgnoreCase(uri.getScheme())
                || !"pair".equalsIgnoreCase(uri.getRawAuthority())
                || uri.getFragment() != null
                || (uri.getPath() != null && !uri.getPath().isEmpty() && !"/".equals(uri.getPath()))
                || uri.getRawQuery() == null) throw invalid();
        Map<String, String> fields = new HashMap<>();
        for (String part : uri.getRawQuery().split("&", -1)) {
            String[] kv = part.split("=", 2);
            if (kv.length != 2
                    || fields.put(kv[0], URLDecoder.decode(kv[1], StandardCharsets.UTF_8.name()))
                            != null) throw invalid();
        }
        if (fields.size() != 4
                || !fields.keySet()
                        .containsAll(java.util.Arrays.asList("host", "port", "pin", "code")))
            throw invalid();
        String host = fields.get("host");
        if (host.startsWith("[") && host.endsWith("]")) host = host.substring(1, host.length() - 1);
        if (host.contains(":")) {
            if (!host.matches("[A-Fa-f0-9:.]+")
                    || !(InetAddress.getByName(host) instanceof Inet6Address)) throw invalid();
        } else {
            if (host.length() > 253 || !host.matches("[a-zA-Z0-9-]+(\\.[a-zA-Z0-9-]+)*"))
                throw invalid();
            for (String label : host.split("\\."))
                if (label.length() > 63 || label.startsWith("-") || label.endsWith("-"))
                    throw invalid();
        }
        String port = fields.get("port"), pin = fields.get("pin"), code = fields.get("code");
        if (!port.matches("[0-9]{1,5}")
                || !pin.matches("[a-fA-F0-9]{64}")
                || !code.matches("[A-Za-z0-9_-]{16,256}")) throw invalid();
        int number = Integer.parseInt(port);
        if (number < 1 || number > 65535) throw invalid();
        return new PairEndpoint(host, number, pin.toLowerCase(Locale.ROOT), code);
    }

    URL url(String path) throws Exception {
        return new URL("https", host, port, path);
    }

    private static IllegalArgumentException invalid() {
        return new IllegalArgumentException("PC 연결 링크 형식을 확인하세요.");
    }
}
