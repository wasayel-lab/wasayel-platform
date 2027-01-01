package com.wasayel.app;

import java.util.Locale;

final class ErrorText {
    static final String GENERIC = "تعذّر إتمام الطلب الآن. أعد المحاولة بعد قليل.";
    static final String NETWORK = "تعذّر الاتصال بالخادم. تحقق من الإنترنت وحاول مرة أخرى.";
    static final String TOOL_FAILED = "تعذّر تنفيذ الإجراء. راجع البيانات وحاول مرة أخرى.";
    static final String LOAD_FAILED = "تعذّر فتح هذه الصفحة الآن. تحقق من اتصالك بالإنترنت ثم أعد المحاولة.";

    private ErrorText() {}

    static boolean isDiagnostic(String message) {
        if (message == null) return true;
        String s = message.trim();
        if (s.isEmpty()) return true;
        String lower = s.toLowerCase(Locale.ROOT);
        return s.startsWith("⚠")
                || lower.contains("tool_use_failed")
                || lower.contains("tool call validation")
                || lower.contains("did not match schema")
                || lower.contains("parameters for tool")
                || lower.contains("missing properties")
                || lower.contains("failed_generation")
                || lower.contains("exception")
                || lower.contains("traceback")
                || lower.contains("stack trace")
                || lower.contains("system.")
                || lower.contains("\"error\"")
                || lower.contains("json")
                || lower.contains("http://")
                || lower.contains("https://")
                || lower.contains("groq")
                || lower.contains("openai")
                || lower.contains("cloudflare")
                || lower.contains("schema")
                || s.contains("تالِف")
                || s.contains("مُخالَفَة")
                || s.contains("تَعَذَّرَت قِراءَة التَعريف");
    }

    static boolean containsArabic(String s) {
        for (int i = 0; i < s.length(); i++) {
            char c = s.charAt(i);
            if (c >= '\u0600' && c <= '\u06FF') return true;
        }
        return false;
    }

    static String clean(String message, String fallback) {
        if (isDiagnostic(message)) return fallback;
        String s = message.trim();
        if (s.length() > 400) return fallback;
        if (!containsArabic(s)) {
            String lower = s.toLowerCase(Locale.ROOT);
            if (s.length() > 40 || lower.contains("error") || lower.contains("fail")
                    || lower.contains("invalid") || lower.contains("missing")
                    || lower.contains("bad") || lower.contains("request")) return fallback;
        }
        return s;
    }

    static String cleanAssistant(String text) {
        if (text == null) return "";
        return isDiagnostic(text) ? GENERIC : text;
    }
}
