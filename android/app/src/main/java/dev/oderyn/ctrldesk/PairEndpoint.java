package dev.oderyn.ctrldesk;

import java.net.Inet6Address;
import java.net.InetAddress;
import java.net.URI;
import java.net.URL;
import java.net.URLDecoder;
import java.nio.charset.StandardCharsets;
import java.util.Arrays;
import java.util.HashMap;
import java.util.Locale;
import java.util.Map;

final class PairEndpoint {
    final String host, pin, code;
    final int port;
    final boolean reconnect;

    PairEndpoint(String host, int port, String pin, String code) {
        this(host, port, pin, code, false);
    }

    private PairEndpoint(String host, int port, String pin, String code, boolean reconnect) {
        this.host = host;
        this.port = port;
        this.pin = pin;
        this.code = code;
        this.reconnect = reconnect;
    }

    static PairEndpoint parse(String link) throws Exception {
        String input = link.trim();
        if (input.length() > 2048) throw invalid();
        URI uri = new URI(input);
        boolean move = "reconnect".equalsIgnoreCase(uri.getRawAuthority());
        if (!"ctrldesk".equalsIgnoreCase(uri.getScheme())
                || (!move && !"pair".equalsIgnoreCase(uri.getRawAuthority()))
                || uri.getFragment() != null
                || (uri.getPath() != null && !uri.getPath().isEmpty() && !"/".equals(uri.getPath()))
                || uri.getRawQuery() == null) throw invalid();
        Map<String, String> fields = new HashMap<>();
        for (String part : uri.getRawQuery().split("&", -1)) {
            String[] pair = part.split("=", 2);
            if (pair.length != 2
                    || fields.put(
                                    pair[0],
                                    URLDecoder.decode(pair[1], StandardCharsets.UTF_8.name()))
                            != null) throw invalid();
        }
        if (fields.size() != (move ? 3 : 4)
                || !fields.keySet().containsAll(Arrays.asList("host", "port", "pin")))
            throw invalid();
        String host = fields.get("host");
        if (move) {
            if (!privateIpv4(host) || fields.containsKey("code")) throw invalid();
        } else {
            if (!fields.containsKey("code") || !fields.get("code").matches("[A-Za-z0-9_-]{16,256}"))
                throw invalid();
            if (host.startsWith("[") && host.endsWith("]"))
                host = host.substring(1, host.length() - 1);
            if (host.contains(":")) {
                if (!host.matches("[a-fA-F0-9:.]+")
                        || !(InetAddress.getByName(host) instanceof Inet6Address)) throw invalid();
            } else {
                if (host.length() > 253 || !host.matches("[a-zA-Z0-9-]+(\\.[a-zA-Z0-9-]+)*"))
                    throw invalid();
                for (String label : host.split("\\."))
                    if (label.length() > 63 || label.startsWith("-") || label.endsWith("-"))
                        throw invalid();
            }
        }
        String port = fields.get("port"), pin = fields.get("pin");
        if (!port.matches("[0-9]{1,5}") || !pin.matches("[a-fA-F0-9]{64}")) throw invalid();
        int number = Integer.parseInt(port);
        if (number < 1 || number > 65535) throw invalid();
        return new PairEndpoint(
                host, number, pin.toLowerCase(Locale.ROOT), move ? "" : fields.get("code"), move);
    }

    private static boolean privateIpv4(String host) {
        String[] parts = host.split("\\.", -1);
        if (parts.length != 4) return false;
        int[] ip = new int[4];
        for (int i = 0; i < 4; i++) {
            if (!parts[i].matches("0|[1-9][0-9]{0,2}")) return false;
            ip[i] = Integer.parseInt(parts[i]);
            if (ip[i] > 255) return false;
        }
        return ip[0] == 10
                || (ip[0] == 172 && ip[1] >= 16 && ip[1] <= 31)
                || (ip[0] == 192 && ip[1] == 168);
    }

    String address() {
        return (host.indexOf(':') >= 0 ? "[" + host + "]" : host) + ":" + port;
    }

    URL url(String path) throws Exception {
        return new URL("https", host, port, path);
    }

    private static IllegalArgumentException invalid() {
        return new IllegalArgumentException("PC 연결 링크 형식을 확인하세요.");
    }
}
