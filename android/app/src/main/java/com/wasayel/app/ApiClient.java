package com.wasayel.app;

import org.json.JSONArray;
import org.json.JSONObject;

import java.io.BufferedReader;
import java.io.IOException;
import java.io.InputStream;
import java.io.InputStreamReader;
import java.io.OutputStream;
import java.net.HttpURLConnection;
import java.net.URL;
import java.nio.charset.StandardCharsets;

final class ApiClient {
    private final String base;

    ApiClient() {
        this.base = BuildConfig.API_BASE;
    }

    static final class ApiException extends Exception {
        final String code;
        final int status;
        final JSONObject details;

        ApiException(String message, String code, int status, JSONObject details) {
            super(message);
            this.code = code;
            this.status = status;
            this.details = details;
        }
    }

    JSONObject get(String path, String token) throws IOException, ApiException {
        return request("GET", path, null, token);
    }

    JSONObject post(String path, JSONObject body, String token) throws IOException, ApiException {
        return request("POST", path, body, token);
    }

    JSONObject request(String method, String path, JSONObject body, String token)
            throws IOException, ApiException {
        HttpURLConnection conn = (HttpURLConnection) new URL(base + path).openConnection();
        conn.setRequestMethod(method);
        conn.setConnectTimeout(20000);
        conn.setReadTimeout(45000);
        conn.setRequestProperty("Accept", "application/json");
        conn.setRequestProperty("Accept-Language", "ar");
        if (token != null && !token.isEmpty()) {
            conn.setRequestProperty("Authorization", "Bearer " + token);
        }
        if (body != null) {
            conn.setDoOutput(true);
            conn.setRequestProperty("Content-Type", "application/json; charset=utf-8");
            byte[] payload = body.toString().getBytes(StandardCharsets.UTF_8);
            try (OutputStream out = conn.getOutputStream()) {
                out.write(payload);
            }
        }
        int status = conn.getResponseCode();
        InputStream stream = status >= 400 ? conn.getErrorStream() : conn.getInputStream();
        String raw = readAll(stream);
        conn.disconnect();
        JSONObject parsed;
        try {
            parsed = raw.isEmpty() ? new JSONObject() : new JSONObject(raw);
        } catch (Exception e) {
            if (status >= 400) throw new ApiException("تعذّر قراءة رد الخادم", "server_error", status, null);
            throw new IOException("رد غير صالح من الخادم", e);
        }
        if (status >= 400) {
            JSONObject err = parsed.optJSONObject("error");
            String code = err != null ? Json.str(err, "code") : "server_error";
            String message = err != null ? Json.str(err, "message_ar") : "";
            if (message.isEmpty()) message = "تعذّر إتمام الطلب";
            throw new ApiException(message, code, status, err != null ? err.optJSONObject("details") : null);
        }
        return parsed;
    }

    private static String readAll(InputStream stream) throws IOException {
        if (stream == null) return "";
        StringBuilder sb = new StringBuilder();
        try (BufferedReader reader = new BufferedReader(new InputStreamReader(stream, StandardCharsets.UTF_8))) {
            String line;
            while ((line = reader.readLine()) != null) sb.append(line).append('\n');
        }
        return sb.toString();
    }
}
