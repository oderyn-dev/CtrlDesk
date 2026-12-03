package dev.oderyn.ctrldesk;

import java.text.Normalizer;
import java.util.Locale;
import java.util.UUID;
import java.util.regex.Matcher;
import java.util.regex.Pattern;

final class CardContact {
    String id = UUID.randomUUID().toString();
    long revision;
    String name = "", company = "", role = "", phone = "", email = "", note = "", recognized = "";
    boolean hasPhoto;

    private static final Pattern EMAIL =
            Pattern.compile("[\\w.%+\\-]+@[\\w.\\-]+\\.[\\p{L}]{2,}", Pattern.CASE_INSENSITIVE);
    private static final Pattern PHONE =
            Pattern.compile("(?<![\\p{L}\\d])\\+?\\d(?:[\\d() .\\-]{5,25}\\d)(?!\\d)");
    private static final Pattern COMPANY =
            Pattern.compile(
                    "주식회사|\\(주\\)|㈜|유한회사|\\b(?:co\\.?[, ]+ltd|ltd|inc|company|corporation|vina|công"
                        + " ty)\\b|전자|테크|솔루션|시스템|엔지니어링|기술",
                    Pattern.CASE_INSENSITIVE | Pattern.UNICODE_CASE);
    private static final Pattern POSITION =
            Pattern.compile(
                    "대표이사|팀장|부장|차장|과장|대리|사원|실장|이사|대표|책임|선임|연구원|매니저|엔지니어|\\b(?:manager|director|engineer|president|trưởng"
                        + " phòng|kỹ sư)\\b",
                    Pattern.CASE_INSENSITIVE | Pattern.UNICODE_CASE);
    private static final Pattern PERSON =
            Pattern.compile(
                    "(?:[가-힣]{2,4}|[가-힣](?:\\s[가-힣]){1,3}|[\\p{Lu}][\\p{L}'’.-]+(?:\\s+[\\p{Lu}][\\p{L}'’.-]+){1,4})");
    private static final Pattern NON_NAME =
            Pattern.compile("사무실|주소|모바일|연락처|영업부|설계팀|연구소|홈페이지|팩스|전화|이메일");

    String displayName() {
        if (!name.isEmpty()) return name;
        if (!company.isEmpty()) return company;
        if (!phone.isEmpty()) return phone;
        if (!email.isEmpty()) return email;
        return "사진 명함";
    }

    boolean matches(String query) {
        String words =
                fold(name + " " + company + " " + role + " " + phone + " " + email + " " + note);
        String digits = phone.replaceAll("\\D", "");
        for (String token : fold(query).split("\\s+")) {
            if (words.contains(token)) continue;
            String requested = token.replaceAll("[()+.\\-]", "");
            if (!requested.matches("[0-9]+") || !digits.contains(requested)) return false;
        }
        return true;
    }

    private static String fold(String value) {
        return Normalizer.normalize(value, Normalizer.Form.NFKC).toLowerCase(Locale.ROOT).trim();
    }

    static CardContact suggest(String raw) {
        CardContact result = new CardContact();
        result.recognized = raw.length() > 8000 ? raw.substring(0, 8000) : raw;
        // OCR can split an address at @ or a dot. Keep the original lines for review.
        String emailText = result.recognized.replaceAll("[\\p{Zs}\\t]*([@.])[\\p{Zs}\\t]*", "$1");
        Matcher email = EMAIL.matcher(emailText);
        if (email.find()) result.email = email.group();
        String fallbackPhone = "";
        String[] lines = result.recognized.split("\\r?\\n");
        for (String rawLine : lines) {
            String line = rawLine.trim().replaceAll("\\s+", " ");
            if (line.isEmpty()) continue;
            String lower = line.toLowerCase(Locale.ROOT);
            if (!lower.contains("fax") && !line.contains("팩스")) {
                Matcher phone = PHONE.matcher(line);
                if (phone.find()) {
                    String candidate = phone.group().trim();
                    int digits = candidate.replaceAll("\\D", "").length();
                    if (digits >= 7 && digits <= 15) {
                        if (fallbackPhone.isEmpty()) fallbackPhone = candidate;
                        if (result.phone.isEmpty()
                                && (lower.contains("mobile")
                                        || lower.contains("휴대")
                                        || lower.startsWith("m.")
                                        || candidate.startsWith("010"))) result.phone = candidate;
                    }
                }
            }
            if (line.length() <= 80
                    && !line.contains("@")
                    && !lower.contains("www.")
                    && COMPANY.matcher(line).find()
                    && result.company.isEmpty()) {
                result.company = line;
            } else if (line.length() <= 70
                    && POSITION.matcher(line).find()
                    && result.role.isEmpty()) {
                Matcher title = POSITION.matcher(line);
                if (title.find()) {
                    String person =
                            (line.substring(0, title.start()) + " " + line.substring(title.end()))
                                    .trim();
                    if (PERSON.matcher(person).matches() && !NON_NAME.matcher(person).find()) {
                        if (result.name.isEmpty()) result.name = person;
                        result.role = title.group();
                    } else {
                        result.role = line;
                    }
                }
            }
        }
        if (result.phone.isEmpty()) result.phone = fallbackPhone;
        if (result.name.isEmpty()) {
            for (String rawLine : lines) {
                String line = rawLine.trim();
                if (!line.equals(result.company)
                        && !line.equals(result.role)
                        && PERSON.matcher(line).matches()
                        && !NON_NAME.matcher(line).find()
                        && !POSITION.matcher(line).find()) {
                    result.name = line;
                    break;
                }
            }
        }
        return result;
    }
}
