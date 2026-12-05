package dev.oderyn.ctrldesk;

import static org.junit.Assert.*;

import org.junit.Rule;
import org.junit.Test;
import org.junit.rules.TemporaryFolder;

import java.io.File;
import java.nio.ByteBuffer;
import java.nio.ByteOrder;
import java.nio.file.Files;
import java.util.Arrays;

public final class MeetingFilesTest {
    @Rule public TemporaryFolder temp = new TemporaryFolder();

    @Test
    public void sourceSentencesRetainNegationAndNeverTurnSuggestionsIntoAssignments() {
        MeetingFiles.Notes n = new MeetingFiles.Notes();
        String decision = "변경을 보류하기로 했습니다.";
        String task = "제가 내일까지 검토하겠습니다.";
        MeetingFiles.classify(n, decision + " " + task);
        MeetingFiles.classify(n, decision);
        MeetingFiles.classify(n, task);
        MeetingFiles.classify(n, "금요일이 좋겠습니다. 검토할까요? 아직 승인하지 않았습니다. 확인 중입니다.");
        assertEquals(decision, n.decisions);
        assertEquals(task, n.actions);
        assertEquals("", n.transcript);
        assertEquals("", n.memo);
    }

    @Test
    public void discussionPicksDistinctVerbatimSourceInOrderWithoutInventingOutcomes() {
        String first = "커넥터 간격은 12mm로 측정했습니다.";
        String repeated = "커넥터 간격은 12mm로 측정했습니다.";
        String second = "케이블 굽힘 반경은 40mm와 55mm에서 차이가 납니다.";
        String third = "현장 간섭은 후면 브래킷 위치와 관련이 있습니다.";
        String input =
                "안녕하세요. 네. "
                        + first
                        + "\n"
                        + repeated
                        + "\n"
                        + second
                        + "\n"
                        + third
                        + "\n제가 내일 전달하겠습니다.";
        assertEquals(first + "\n" + second + "\n" + third, MeetingHighlights.extract(input));
        MeetingFiles.Notes n = new MeetingFiles.Notes();
        MeetingFiles.classify(n, first + " " + second + " " + third);
        assertEquals("", n.decisions);
        assertEquals("", n.actions);
        assertEquals(
                "", MeetingHighlights.extract("네. 좋은 아침입니다. 잘 들리시나요? 알겠습니다. 감사합니다. 수고 많으셨습니다."));
        assertEquals(first, MeetingHighlights.extract(first));
    }

    @Test
    public void notesRoundTripAndStaySeparateAcrossMeetingsAndPCs() throws Exception {
        File root = temp.getRoot();
        MeetingFiles f = new MeetingFiles(root, "pc-A", "../meeting");
        MeetingFiles.Notes n = new MeetingFiles.Notes();
        n.transcript = "가상 확정 발화";
        n.discussion = "사용자 발췌";
        n.discussionEdited = true;
        n.decisions = "직접 수정";
        n.actions = "내가 적은 할 일";
        n.memo = "비공개 메모";
        f.save(n);
        n.memo = "수정";
        f.save(n);
        MeetingFiles.Notes reloaded = new MeetingFiles(root, "pc-A", "../meeting").read();
        assertEquals(n.transcript, reloaded.transcript);
        assertEquals(n.decisions, reloaded.decisions);
        assertEquals(n.discussion, reloaded.discussion);
        assertTrue(reloaded.discussionEdited);
        assertEquals(n.actions, reloaded.actions);
        assertEquals(n.memo, reloaded.memo);
        assertEquals("", new MeetingFiles(root, "pc-B", "../meeting").read().memo);
        assertEquals("", new MeetingFiles(root, "pc-A", "another").read().memo);
    }

    @Test
    public void recordingSurvivesInterruptedHeaderAndNeverRecoversALiveCapture() throws Exception {
        File root = temp.getRoot();
        MeetingFiles f = new MeetingFiles(root, "pc", "meeting");
        byte[] pcm = new byte[4096];
        for (int i = 0; i < pcm.length; i += 2) {
            short value = (short) (Math.sin(i * 0.13) * 8000);
            pcm[i] = (byte) value;
            pcm[i + 1] = (byte) (value >> 8);
        }
        try (MeetingFiles.Recording live = f.newRecording()) {
            live.write(pcm, pcm.length);
            assertEquals(0, new MeetingFiles(root, "pc", "meeting").clips().length);
        }
        File first = f.clips()[0];
        byte[] wav = Files.readAllBytes(first.toPath());
        assertEquals("RIFF", new String(wav, 0, 4, "US-ASCII"));
        ByteBuffer h = ByteBuffer.wrap(wav).order(ByteOrder.LITTLE_ENDIAN);
        assertEquals(pcm.length + 36, h.getInt(4));
        assertEquals(1, h.getShort(22));
        assertEquals(16000, h.getInt(24));
        assertEquals(16, h.getShort(34));
        assertEquals(pcm.length, h.getInt(40));
        assertArrayEquals(pcm, Arrays.copyOfRange(wav, 44, wav.length));
        // A killed process left complete samples plus one torn byte and a header declaring zero
        // bytes.
        byte[] torn = Arrays.copyOf(wav, wav.length + 1);
        Arrays.fill(torn, 40, 44, (byte) 0);
        Files.write(new File(first.getParentFile(), "crash.part").toPath(), torn);
        Files.write(new File(first.getParentFile(), "empty.part").toPath(), new byte[30]);
        MeetingFiles reopened = new MeetingFiles(root, "pc", "meeting");
        assertEquals(2, reopened.clips().length);
        assertArrayEquals(
                wav, Files.readAllBytes(new File(first.getParentFile(), "crash.wav").toPath()));
        assertFalse(new File(first.getParentFile(), "empty.part").exists());
        assertFalse(reopened.delete(new File(root, "unrelated.wav")));
        assertTrue(reopened.delete(first));
        assertEquals(1, reopened.clips().length);
        try (MeetingFiles.Recording empty = reopened.newRecording()) {
            empty.close();
        }
        assertEquals(1, reopened.clips().length);
    }

    @Test
    public void sentencesKeepDesignCodesAndDecimalsLikeTheAppleApp() {
        // Same cases as apple/Tests/MeetingTests.swift testDesignCodesDecimalsAndSentenceStopsStayInTheQuotedSource.
        java.util.List<String> codes =
                Arrays.asList("E-PLC.03 도면 간격은 12 mm입니다.", "X10.2 기준 전압은 24.5 V입니다.", "R3.A 현장 시험은 내일입니다.");
        assertEquals(codes, MeetingHighlights.sentences(String.join(" ", codes)));
        assertEquals(
                Arrays.asList("Linked R3.A.", "Next meeting begins at noon!"),
                MeetingHighlights.sentences("Linked R3.A.Next meeting begins at noon!"));
        assertEquals(
                Arrays.asList("도면 PLC.03은 2차 변경입니다.", "현장 기준은 12.75 mm입니다."),
                MeetingHighlights.sentences("도면 PLC.03은 2차 변경입니다. 현장 기준은 12.75 mm입니다."));
        assertEquals(Arrays.asList("정말요?!", "네."), MeetingHighlights.sentences("정말요?! 네."));
    }
}
