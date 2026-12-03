package dev.oderyn.ctrldesk;

import static org.junit.Assert.*;

import org.junit.Test;

public class PairEndpointTest {
    private static final String PIN =
            "0102030405060708090a0b0c0d0e0f100102030405060708090a0b0c0d0e0f10";

    private String link(String host) {
        return "ctrldesk://pair?host="
                + host
                + "&port=60408&pin="
                + PIN
                + "&code=offlineFixture_123456789";
    }

    @Test
    public void parsesPcAndIpv6WithoutResolvingHost() throws Exception {
        PairEndpoint p = PairEndpoint.parse(link("office-pc.local"));
        assertEquals(60408, p.port);
        assertEquals("office-pc.local", p.host);
        assertEquals("https://office-pc.local:60408/v1/pair", p.url("/v1/pair").toString());
        assertEquals("::1", PairEndpoint.parse(link("%5B%3A%3A1%5D")).host);
    }

    @Test
    public void neverAcceptsAlternateSourceOrCredentialSmuggling() {
        for (String text :
                new String[] {
                    link("a@evil"),
                    link("a/b"),
                    link("a").replace("ctrldesk://", "http://"),
                    link("a") + "&host=other",
                    link("a") + "#fragment",
                    link("a").replace("&port=60408", "&port=65536"),
                    link("a").replace(PIN, "bad"),
                    link("a").replace("offlineFixture_123456789", "x")
                }) assertThrows(Exception.class, () -> PairEndpoint.parse(text));
    }

    @Test
    public void taskIdsStayInOnePathComponent() throws Exception {
        assertEquals("/v1/tasks/a%2Fb%20%2B%3F", DeskApi.taskPath("a/b +?"));
    }
}
