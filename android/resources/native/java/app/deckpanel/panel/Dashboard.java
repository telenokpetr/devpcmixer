package app.deckpanel.panel;

import android.graphics.Bitmap;
import android.graphics.Canvas;
import android.graphics.Paint;
import android.graphics.RectF;
import android.graphics.Typeface;

import org.json.JSONObject;

/** Приборная панель виджета: четыре круглых прибора (загрузка ЦП, температура ЦП, загрузка ГП, память), рисуются в картинку. */
final class Dashboard {
    private static final int BG_TRACK = 0xFF262C36;
    private static final int TEXT = 0xFFF2F3F5;
    private static final int MUTED = 0xFFA3ABB8;
    private static final int OK = 0xFF7FB069;
    private static final int WARN = 0xFFFFC83D;
    private static final int BAD = 0xFFE5544B;

    private Dashboard() {}

    static Bitmap render(JSONObject state, int width, int height) {
        Bitmap bitmap = Bitmap.createBitmap(width, height, Bitmap.Config.ARGB_8888);
        Canvas canvas = new Canvas(bitmap);
        String[] labels = {"ЦП", "t ЦП", "ГП", "ОЗУ"};
        String[] units = {"%", "°", "%", "%"};
        Double[] values = state == null ? new Double[4] : new Double[] {
            number(state, "cpu"), number(state, "cpuTemp"), number(state, "gpu"), number(state, "ram")
        };
        // температура: шкала до 100 °C, пороги ниже, чем у загрузки
        double[] warn = {70, 70, 70, 75};
        double[] bad = {90, 85, 90, 90};

        float cell = width / 4f;
        float radius = Math.min(cell, height) * 0.36f;
        for (int i = 0; i < 4; i++) {
            float cx = cell * i + cell / 2f;
            float cy = height * 0.48f;
            gauge(canvas, cx, cy, radius, values[i], units[i], labels[i], warn[i], bad[i]);
        }
        return bitmap;
    }

    private static void gauge(Canvas canvas, float cx, float cy, float r, Double value, String unit, String label, double warn, double bad) {
        float stroke = r * 0.22f;
        RectF oval = new RectF(cx - r, cy - r, cx + r, cy + r);

        Paint track = new Paint(Paint.ANTI_ALIAS_FLAG);
        track.setStyle(Paint.Style.STROKE);
        track.setStrokeWidth(stroke);
        track.setStrokeCap(Paint.Cap.ROUND);
        track.setColor(BG_TRACK);
        canvas.drawArc(oval, 135, 270, false, track);

        if (value != null) {
            double v = Math.max(0, Math.min(100, value));
            Paint arc = new Paint(track);
            arc.setColor(v >= bad ? BAD : v >= warn ? WARN : OK);
            canvas.drawArc(oval, 135, (float) (270 * v / 100.0), false, arc);
        }

        Paint number = new Paint(Paint.ANTI_ALIAS_FLAG);
        number.setColor(TEXT);
        number.setTextAlign(Paint.Align.CENTER);
        number.setTypeface(Typeface.create(Typeface.DEFAULT, Typeface.BOLD));
        number.setTextSize(r * 0.62f);
        String text = value == null ? "—" : String.valueOf(Math.round(value));
        canvas.drawText(text, cx, cy + r * 0.22f, number);

        Paint small = new Paint(Paint.ANTI_ALIAS_FLAG);
        small.setColor(MUTED);
        small.setTextAlign(Paint.Align.CENTER);
        small.setTextSize(r * 0.34f);
        canvas.drawText(value == null ? "" : unit, cx, cy + r * 0.62f, small);
        canvas.drawText(label, cx, cy + r + stroke * 1.5f, small);
    }

    private static Double number(JSONObject json, String key) {
        return json.isNull(key) || !json.has(key) ? null : json.optDouble(key);
    }
}
