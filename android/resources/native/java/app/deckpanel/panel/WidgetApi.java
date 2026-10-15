package app.deckpanel.panel;

import android.content.Context;
import android.content.SharedPreferences;
import android.os.Build;

import org.json.JSONObject;

import java.io.ByteArrayOutputStream;
import java.io.InputStream;
import java.io.OutputStream;
import java.net.HttpURLConnection;
import java.net.URL;
import java.nio.charset.StandardCharsets;

/** Обращения виджета к агенту DeckPanel на ПК: подключение по PIN и команды. Вызывать только из фонового потока. */
final class WidgetApi {
    private static final String PREFS = "deckpanel_widget";

    static final class Result {
        final int status;
        final JSONObject json;
        Result(int status, JSONObject json) { this.status = status; this.json = json; }
        boolean ok() { return status >= 200 && status < 300; }
    }

    private WidgetApi() {}

    static SharedPreferences prefs(Context ctx) {
        return ctx.getSharedPreferences(PREFS, Context.MODE_PRIVATE);
    }

    static boolean isPaired(Context ctx) {
        SharedPreferences p = prefs(ctx);
        return p.getString("address", "").length() > 0 && p.getString("token", "").length() > 0;
    }

    static boolean hasAddress(Context ctx) {
        return prefs(ctx).getString("address", "").length() > 0;
    }

    static void save(Context ctx, String address, String token) {
        prefs(ctx).edit().putString("address", address).putString("token", token).apply();
    }

    static void forget(Context ctx) {
        prefs(ctx).edit().remove("token").apply();
    }

    /** Адрес вида 192.168.1.10 получает порт по умолчанию; схему и путь вводить не нужно. */
    static String normalizeAddress(String text) {
        String t = text.trim().replaceFirst("^https?://", "");
        int slash = t.indexOf('/');
        if (slash >= 0) t = t.substring(0, slash);
        if (t.isEmpty()) return "";
        return t.matches(".*:\\d+$") ? t : t + ":4780";
    }

    static Result pair(String address, String pin, String deviceName) {
        try {
            JSONObject body = new JSONObject();
            body.put("pin", pin);
            body.put("name", deviceName);
            return request(address, "POST", "/api/widget/pair", null, body);
        } catch (Exception e) {
            return new Result(0, null);
        }
    }

    static Result command(Context ctx, String cmd, String arg) {
        Result r = commandOnce(ctx, cmd, arg);
        if (r.status == 401 && reconnect(ctx)) r = commandOnce(ctx, cmd, arg);
        return r;
    }

    static Result state(Context ctx) {
        Result r = stateOnce(ctx);
        if (r.status == 401 && reconnect(ctx)) r = stateOnce(ctx);
        return r;
    }

    /**
     * Токен не подошёл (приложение переустановили или устройство удалили в DeckPanel): просим агента узнать это устройство
     * без PIN. Агент делает это по MAC-адресу, если устройство подключалось раньше и находится в той же сети.
     */
    private static boolean reconnect(Context ctx) {
        String address = prefs(ctx).getString("address", "");
        if (address.isEmpty()) return false;
        Result r = pair(address, "", "Виджет " + Build.MODEL);
        if (r.ok() && r.json != null && r.json.optString("token").length() > 0) {
            save(ctx, address, r.json.optString("token"));
            return true;
        }
        return false;
    }

    private static Result commandOnce(Context ctx, String cmd, String arg) {
        SharedPreferences p = prefs(ctx);
        try {
            JSONObject body = new JSONObject();
            body.put("cmd", cmd);
            if (arg != null) body.put("arg", arg);
            return request(p.getString("address", ""), "POST", "/api/widget/command", p.getString("token", ""), body);
        } catch (Exception e) {
            return new Result(0, null);
        }
    }

    private static Result stateOnce(Context ctx) {
        SharedPreferences p = prefs(ctx);
        return request(p.getString("address", ""), "GET", "/api/widget/state", p.getString("token", ""), null);
    }

    private static Result request(String address, String method, String path, String token, JSONObject body) {
        HttpURLConnection c = null;
        try {
            c = (HttpURLConnection) new URL("http://" + address + path).openConnection();
            c.setConnectTimeout(4000);
            c.setReadTimeout(6000);
            c.setRequestMethod(method);
            if (token != null && token.length() > 0) c.setRequestProperty("Authorization", "Bearer " + token);
            if (body != null) {
                c.setDoOutput(true);
                c.setRequestProperty("Content-Type", "application/json");
                byte[] data = body.toString().getBytes(StandardCharsets.UTF_8);
                try (OutputStream out = c.getOutputStream()) { out.write(data); }
            }
            int status = c.getResponseCode();
            InputStream in = status >= 400 ? c.getErrorStream() : c.getInputStream();
            JSONObject json = null;
            if (in != null) {
                ByteArrayOutputStream buf = new ByteArrayOutputStream();
                byte[] chunk = new byte[1024];
                int n;
                while ((n = in.read(chunk)) > 0) buf.write(chunk, 0, n);
                try { json = new JSONObject(new String(buf.toByteArray(), StandardCharsets.UTF_8)); } catch (Exception ignored) { }
            }
            return new Result(status, json);
        } catch (Exception e) {
            return new Result(0, null);
        } finally {
            if (c != null) c.disconnect();
        }
    }
}
