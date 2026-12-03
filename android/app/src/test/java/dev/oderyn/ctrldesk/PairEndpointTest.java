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
    public void relocationRequiresExactlyAPrivateIpv4APortAndAnExistingFingerprint()
            throws Exception {
        String base = "ctrldesk://reconnect?host=10.0.2.2&port=4210&pin=" + PIN;
        for (String good :
                new String[] {"10.0.2.2", "172.16.0.1", "172.31.255.254", "192.168.1.8"}) {
            PairEndpoint pc = PairEndpoint.parse(base.replace("10.0.2.2", good));
            assertTrue(pc.reconnect);
            assertEquals("", pc.code);
            assertEquals(good, pc.host);
        }
        for (String bad :
                new String[] {
                    "127.0.0.1",
                    "8.8.8.8",
                    "172.32.0.1",
                    "172.15.2.2",
                    "169.254.1.1",
                    "10.0.2.333",
                    "10.00.2.2",
                    "localhost",
                    "192.168.1.1.attacker.test",
                    "[::1]"
                })
            assertThrows(Exception.class, () -> PairEndpoint.parse(base.replace("10.0.2.2", bad)));
        for (String extra :
                new String[] {"&code=one_time_code_value", "&port=88", "#x", "&extra=1"})
            assertThrows(Exception.class, () -> PairEndpoint.parse(base + extra));
    }

    @Test
    public void taskIdsStayInOnePathComponent() throws Exception {
        assertEquals("/v1/tasks/a%2Fb%20%2B%3F", DeskApi.taskPath("a/b +?"));
    }

    @org.junit.Test
    public void onlyA200WithIntegerProtocolOneConfirmsAnAddress() {
        org.junit.Assert.assertTrue(DeskApi.confirmsDevice(200, 1));
        org.junit.Assert.assertTrue(DeskApi.confirmsDevice(200, 1L));
        org.junit.Assert.assertFalse(DeskApi.confirmsDevice(202, 1));
        org.junit.Assert.assertFalse(DeskApi.confirmsDevice(200, "1"));
        org.junit.Assert.assertFalse(DeskApi.confirmsDevice(200, 1.1));
        org.junit.Assert.assertFalse(DeskApi.confirmsDevice(200, 2));
        org.junit.Assert.assertFalse(DeskApi.confirmsDevice(200, null));
    }
}
