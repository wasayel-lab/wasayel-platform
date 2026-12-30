package com.wasayel.app;

import org.json.JSONArray;
import org.json.JSONObject;

final class Json {
    private Json() {}

    static String str(JSONObject o, String... keys) {
        if (o == null) return "";
        for (String key : keys) {
            if (!o.has(key) || o.isNull(key)) continue;
            Object v = o.opt(key);
            if (v == null || v == JSONObject.NULL) continue;
            String s = String.valueOf(v);
            if (!s.isEmpty()) return s;
        }
        return "";
    }

    static boolean bool(JSONObject o, boolean fallback, String... keys) {
        if (o == null) return fallback;
        for (String key : keys) {
            if (o.has(key) && !o.isNull(key)) return o.optBoolean(key, fallback);
        }
        return fallback;
    }

    static long num(JSONObject o, long fallback, String... keys) {
        if (o == null) return fallback;
        for (String key : keys) {
            if (o.has(key) && !o.isNull(key)) return o.optLong(key, fallback);
        }
        return fallback;
    }

    static JSONObject obj(JSONObject o, String... keys) {
        if (o == null) return null;
        for (String key : keys) {
            JSONObject v = o.optJSONObject(key);
            if (v != null) return v;
        }
        return null;
    }

    static JSONArray arr(JSONObject o, String... keys) {
        if (o == null) return null;
        for (String key : keys) {
            JSONArray v = o.optJSONArray(key);
            if (v != null) return v;
        }
        return null;
    }

    static String shortDate(String raw) {
        if (raw == null || raw.length() < 10) return raw == null ? "" : raw;
        return raw.substring(0, 10);
    }
}
