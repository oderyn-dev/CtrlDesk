package dev.oderyn.ctrldesk;

import java.util.ArrayList;
import java.util.Collections;
import java.util.HashSet;
import java.util.List;
import java.util.Locale;
import java.util.Set;
import java.util.regex.Matcher;
import java.util.regex.Pattern;

/** Selects complete source sentences without rewriting any speech. */
final class MeetingHighlights {
    private static final String STOPS = ".!?。！？";
    private static final Pattern WORD = Pattern.compile("[\\p{L}\\p{N}]+");
    private static final Pattern PARTICLE = Pattern.compile("(에서는|으로는|에서|으로|은|는|을|를|의|와|과|에)$");
    private static final Pattern FILLER =
            Pattern.compile(
                    "네|넵|예|응|음|어|아|자|저|그|맞아요|맞습니다|좋아요|좋습니다|그렇죠|그렇습니다|안녕하세요|반갑습니다|알겠어요|알겠습니다|감사합니다|수고하셨습니다|회의를|시작하겠습니다|마치겠습니다");
    private static final Pattern GREETING =
            Pattern.compile(
                    "(좋은 (아침|오후|저녁)(입니다|이에요)|안녕하십니까|수고(가|들)? (많으셨습니다|하셨습니다)|잘 들리(나요|시나요|십니까)|다들"
                        + " 안녕하세요|그럼 시작(하겠습니다|할까요))[.!?。！？]*");
    private static final Pattern SIGNAL =
            Pattern.compile("비교|차이|조건|영향|원인|필요|부족|제약|문제|달라|다르|때문|기준|대안|제안|가능|검토");
    private static final Pattern NUMERIC = Pattern.compile("\\d");

    private static final class Quote {
        final String original;
        final Set<String> words = new HashSet<>();
        final int position;
        double score;

        Quote(String s, int p) {
            original = s;
            position = p;
        }
    }

    static String extract(String transcript) {
        List<Quote> candidates = new ArrayList<>();
        Set<String> seen = new HashSet<>();
        for (String phrase : sentences(transcript)) {
            String s = phrase.trim();
            if (s.isEmpty()
                    || GREETING.matcher(s).matches()
                    || MeetingFiles.decision(s)
                    || MeetingFiles.action(s)) continue;
            Matcher tokens = WORD.matcher(s.toLowerCase(Locale.ROOT));
            Quote q = new Quote(s, candidates.size());
            StringBuilder sequence = new StringBuilder();
            while (tokens.find()) {
                String token = tokens.group();
                if (FILLER.matcher(token).matches()) continue;
                if (token.length() > 2) token = PARTICLE.matcher(token).replaceFirst("");
                q.words.add(token);
                sequence.append(token).append(' ');
            }
            if (q.words.size() < 2 || !seen.add(sequence.toString())) continue;
            q.score = Math.min(q.words.size(), 8) * 0.55;
            if (NUMERIC.matcher(s).find()) q.score += 3;
            if (SIGNAL.matcher(s).find()) q.score += 2;
            if (s.length() > 160) q.score -= 1;
            candidates.add(q);
        }
        List<Quote> selected = new ArrayList<>();
        while (selected.size() < 3) {
            Quote best = null;
            double highest = Double.NEGATIVE_INFINITY;
            for (Quote q : candidates) {
                double overlap = 0;
                for (Quote old : selected) {
                    int shared = 0;
                    for (String w : q.words) if (old.words.contains(w)) shared++;
                    overlap =
                            Math.max(
                                    overlap,
                                    (double) shared / Math.min(old.words.size(), q.words.size()));
                }
                if (overlap >= 0.72) continue;
                double rank = q.score - 3.5 * overlap;
                if (rank > highest) {
                    highest = rank;
                    best = q;
                }
            }
            if (best == null) break;
            selected.add(best);
            candidates.remove(best);
        }
        Collections.sort(selected, (a, b) -> Integer.compare(a.position, b.position));
        String out = "";
        for (Quote q : selected) out = MeetingFiles.append(out, q.original);
        return out;
    }

    /**
     * Splits speech into sentences the same way as the Apple app's MeetingSummary.sentences, so both
     * platforms quote the same source text: a period inside a number (24.5) or an equipment code
     * (E-PLC.03, R3.A) does not end a sentence, and runs of stops (?!) stay together.
     */
    static List<String> sentences(String words) {
        List<String> parts = new ArrayList<>();
        StringBuilder text = new StringBuilder();
        for (int i = 0; i < words.length(); i++) {
            char c = words.charAt(i);
            if (c == '\n' || c == '\r' || c == '\u2028' || c == '\u2029') {
                flush(text, parts);
                continue;
            }
            text.append(c);
            if (STOPS.indexOf(c) < 0) continue;
            if (c == '.' && internalPeriod(words, i, text)) continue;
            if (i + 1 == words.length() || STOPS.indexOf(words.charAt(i + 1)) < 0) flush(text, parts);
        }
        flush(text, parts);
        return parts;
    }

    private static void flush(StringBuilder text, List<String> parts) {
        String clean = text.toString().trim();
        if (!clean.isEmpty()) parts.add(clean);
        text.setLength(0);
    }

    private static boolean internalPeriod(String words, int dot, CharSequence prefix) {
        int next = dot + 1;
        if (dot == 0 || next >= words.length()) return false;
        char before = words.charAt(dot - 1), after = words.charAt(next);
        if (number(before) && number(after)) return true;
        if (!identifier(before) || !identifier(after)) return false;
        StringBuilder left = new StringBuilder();
        for (int i = prefix.length() - 2; i >= 0; i--) {
            char c = prefix.charAt(i);
            if (!identifier(c) && c != '.') break;
            left.append(c);
        }
        StringBuilder right = new StringBuilder();
        for (int i = next; i < words.length() && identifier(words.charAt(i)); i++) right.append(words.charAt(i));
        if (!any(left, Character::isLetter)) return false;
        boolean equipmentPrefix =
                any(left, c -> number(c) || c == '-' || c == '_')
                        || (number(after) && !any(left, c -> Character.isLetter(c) && !Character.isUpperCase(c)));
        boolean equipmentSuffix =
                number(after)
                        || any(right, MeetingHighlights::number)
                        || !any(right, c -> Character.isLetter(c) && !Character.isUpperCase(c));
        return equipmentPrefix && equipmentSuffix;
    }

    private interface CharTest {
        boolean test(char c);
    }

    private static boolean any(CharSequence s, CharTest test) {
        for (int i = 0; i < s.length(); i++) if (test.test(s.charAt(i))) return true;
        return false;
    }

    private static boolean number(char c) {
        int type = Character.getType(c);
        return type == Character.DECIMAL_DIGIT_NUMBER || type == Character.LETTER_NUMBER || type == Character.OTHER_NUMBER;
    }

    private static boolean identifier(char c) {
        return c < 128 && (Character.isLetterOrDigit(c) || c == '-' || c == '_');
    }

    private MeetingHighlights() {}
}
