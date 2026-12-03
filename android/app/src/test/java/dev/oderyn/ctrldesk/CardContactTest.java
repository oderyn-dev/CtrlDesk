package dev.oderyn.ctrldesk;

import static org.junit.Assert.*;

import org.junit.Test;

public class CardContactTest {
    @Test
    public void suggestsFieldsWithoutMistakingFaxForMobile() {
        CardContact c =
                CardContact.suggest(
                        "가상전장 주식회사\n"
                            + "박가람\n"
                            + "전장설계팀 · 차장\n"
                            + "FAX 02-0000-0099\n"
                            + "Mobile +82 10-0000-0042\n"
                            + "card@example.test");
        assertEquals("박가람", c.name);
        assertEquals("가상전장 주식회사", c.company);
        assertEquals("전장설계팀 · 차장", c.role);
        assertEquals("+82 10-0000-0042", c.phone);
        assertEquals("card@example.test", c.email);
        assertTrue(c.matches("가상전장 00000042"));
        assertTrue(c.matches("PLe.Test"));
        assertFalse(c.matches("도면취합"));
    }

    @Test
    public void recoversOcrSpacesInEmailAndPreservesThePrintedText() {
        String raw = "가상전장 주식회사\ncard @example . test";
        CardContact contact = CardContact.suggest(raw);
        assertEquals("card@example.test", contact.email);
        assertEquals(raw, contact.recognized);
        assertEquals("", CardContact.suggest("메일 card\n@example.test").email);
    }

    @Test
    public void handlesVietnameseNamesAndEmptyRecognition() {
        CardContact c =
                CardContact.suggest("Công ty Vina Test\nNguyễn Bảo An\nEngineer\n+84 900 000 000");
        assertEquals("Nguyễn Bảo An", c.name);
        assertEquals("Engineer", c.role);
        assertTrue(c.matches("công an"));
        assertEquals("", CardContact.suggest("").name);
        assertEquals("사진 명함", CardContact.suggest("").displayName());
    }
}
