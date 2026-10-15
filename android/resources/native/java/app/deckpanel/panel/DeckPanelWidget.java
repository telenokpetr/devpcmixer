package app.deckpanel.panel;

import android.app.PendingIntent;
import android.appwidget.AppWidgetManager;
import android.appwidget.AppWidgetProvider;
import android.content.ComponentName;
import android.content.Context;
import android.content.Intent;
import android.widget.RemoteViews;

import org.json.JSONArray;
import org.json.JSONObject;

/**
 * Виджет рабочего стола Android: приборная панель ПК (загрузка и температура ЦП, ГП, память), управление звуком,
 * экранами (чёрный экран по мониторам) и запуск выбранного приложения или скрипта. Кнопки отправляют команды агенту
 * обычными HTTP-запросами. Пока устройство не подключено, виджет предлагает ввести PIN.
 */
public class DeckPanelWidget extends AppWidgetProvider {
    static final String ACTION_CMD = "app.deckpanel.panel.WIDGET_CMD";
    static final String EXTRA_CMD = "cmd";
    static final String EXTRA_ARG = "arg";
    private static final int MAX_MONITORS = 3;

    @Override
    public void onUpdate(Context context, AppWidgetManager manager, int[] ids) {
        render(context, manager, ids, null);
        refreshInBackground(context, "state", null);
    }

    @Override
    public void onReceive(final Context context, Intent intent) {
        if (ACTION_CMD.equals(intent.getAction())) {
            final String cmd = intent.getStringExtra(EXTRA_CMD);
            String arg = intent.getStringExtra(EXTRA_ARG);
            if ("script_toggle".equals(cmd) && (arg == null || arg.isEmpty())) {
                arg = WidgetApi.prefs(context).getString("app_id", "");
                if (arg.isEmpty()) { // приложение ещё не выбрано: открываем выбор
                    Intent pick = new Intent(context, WidgetPickActivity.class);
                    pick.addFlags(Intent.FLAG_ACTIVITY_NEW_TASK);
                    context.startActivity(pick);
                    return;
                }
            }
            final String finalArg = arg;
            final PendingResult pending = goAsync();
            new Thread(new Runnable() {
                @Override public void run() {
                    try {
                        refreshInBackground(context, cmd, finalArg);
                    } finally {
                        pending.finish();
                    }
                }
            }).start();
            return;
        }
        super.onReceive(context, intent);
    }

    static void refreshInBackground(Context context, String cmd) {
        refreshInBackground(context, cmd == null ? "state" : cmd, null);
    }

    /** Выполняет команду (если она не «state»), читает состояние агента и перерисовывает все виджеты. */
    static void refreshInBackground(final Context context, final String cmd, final String arg) {
        if (!WidgetApi.isPaired(context)) {
            AppWidgetManager manager = AppWidgetManager.getInstance(context);
            render(context, manager, manager.getAppWidgetIds(new ComponentName(context, DeckPanelWidget.class)), null);
            return;
        }
        Runnable work = new Runnable() {
            @Override public void run() {
                WidgetApi.Result r;
                if (cmd != null && !"state".equals(cmd)) {
                    r = WidgetApi.command(context, cmd, arg);
                    if (r.ok()) {
                        // Агент применяет команду и отвечает сразу: через мгновение читаем итоговое состояние
                        try { Thread.sleep(400); } catch (InterruptedException ignored) { }
                        r = WidgetApi.state(context);
                    }
                } else {
                    r = WidgetApi.state(context);
                }
                if (r.status == 401) WidgetApi.forget(context); // устройство удалено и не узнано по MAC: нужно подключить заново
                AppWidgetManager manager = AppWidgetManager.getInstance(context);
                render(context, manager, manager.getAppWidgetIds(new ComponentName(context, DeckPanelWidget.class)), r);
            }
        };
        if (android.os.Looper.myLooper() == android.os.Looper.getMainLooper()) new Thread(work).start();
        else work.run();
    }

    static void render(Context context, AppWidgetManager manager, int[] ids, WidgetApi.Result result) {
        boolean paired = WidgetApi.isPaired(context);
        JSONObject state = result != null && result.ok() ? result.json : null;

        String status;
        if (!paired) status = "Нажмите, чтобы подключить ПК";
        else if (result == null) status = "Загрузка…";
        else if (state == null) status = result.status == 401 ? "Подключите ПК заново" : "ПК недоступен";
        else status = describe(state);

        for (int id : ids) {
            RemoteViews v = new RemoteViews(context.getPackageName(), R.layout.widget_deckpanel);
            v.setTextViewText(R.id.widget_status, status);
            v.setImageViewBitmap(R.id.widget_dash, Dashboard.render(state, 640, 230));

            Intent setup = new Intent(context, WidgetSetupActivity.class);
            setup.putExtra(AppWidgetManager.EXTRA_APPWIDGET_ID, id);
            PendingIntent setupIntent = PendingIntent.getActivity(context, id, setup, PendingIntent.FLAG_UPDATE_CURRENT | PendingIntent.FLAG_IMMUTABLE);
            v.setOnClickPendingIntent(R.id.widget_title, setupIntent);
            v.setOnClickPendingIntent(R.id.widget_status, setupIntent);

            // Звук
            bind(context, v, R.id.btn_vol_down, "volume_down", null, 1);
            bind(context, v, R.id.btn_vol_up, "volume_up", null, 2);
            bind(context, v, R.id.btn_mute_all, "mute_all", null, 3);
            bind(context, v, R.id.btn_mic, "mic_mute", null, 4);
            bind(context, v, R.id.btn_play, "media_play_pause", null, 5);
            // Нажатие на приборы обновляет показания
            bind(context, v, R.id.widget_dash, "state", null, 6);

            // Экраны: по кнопке на монитор (до трёх), «снять» убирает затемнение везде
            int[] monitorButtons = {R.id.btn_mon1, R.id.btn_mon2, R.id.btn_mon3};
            JSONArray monitors = state == null ? null : state.optJSONArray("monitors");
            for (int i = 0; i < MAX_MONITORS; i++) {
                boolean present = monitors != null && i < monitors.length();
                boolean show = present || (state == null && i < 2);
                v.setViewVisibility(monitorButtons[i], show ? android.view.View.VISIBLE : android.view.View.GONE);
                if (present) {
                    JSONObject m = monitors.optJSONObject(i);
                    boolean blank = m != null && m.optInt("dim") >= 100;
                    v.setTextViewText(monitorButtons[i], (blank ? "▣ " : "⬛ ") + (i + 1));
                } else {
                    v.setTextViewText(monitorButtons[i], "⬛ " + (i + 1));
                }
                bind(context, v, monitorButtons[i], "monitor_blank", String.valueOf(i), 10 + i);
            }
            bind(context, v, R.id.btn_release, "monitor_release", null, 20);

            // Запуск приложения по выбору
            String appName = WidgetApi.prefs(context).getString("app_name", "");
            boolean running = false;
            String appId = WidgetApi.prefs(context).getString("app_id", "");
            JSONArray scripts = state == null ? null : state.optJSONArray("scripts");
            if (scripts != null) {
                for (int i = 0; i < scripts.length(); i++) {
                    JSONObject s = scripts.optJSONObject(i);
                    if (s != null && appId.equals(s.optString("id"))) { running = s.optBoolean("running"); appName = s.optString("name", appName); }
                }
            }
            v.setTextViewText(R.id.btn_app, appName.isEmpty() ? "🚀 Выбрать" : (running ? "⏹ " : "🚀 ") + appName);
            bind(context, v, R.id.btn_app, "script_toggle", null, 30);
            Intent pick = new Intent(context, WidgetPickActivity.class);
            v.setOnClickPendingIntent(R.id.btn_pick, PendingIntent.getActivity(context, 31, pick, PendingIntent.FLAG_UPDATE_CURRENT | PendingIntent.FLAG_IMMUTABLE));

            manager.updateAppWidget(id, v);
        }
    }

    private static String describe(JSONObject s) {
        StringBuilder sb = new StringBuilder();
        if (s.optBoolean("muteAll")) sb.append("Звук выключен");
        else sb.append("Звук ").append(s.optInt("volume")).append('%');
        if (s.optBoolean("micMuted")) sb.append(" · микрофон выкл");
        String title = s.optString("title", "");
        if (title.length() > 0 && !s.isNull("title")) sb.append("\n").append(title.length() > 40 ? title.substring(0, 40) + "…" : title);
        return sb.toString();
    }

    private static void bind(Context context, RemoteViews v, int viewId, String cmd, String arg, int requestCode) {
        Intent i = new Intent(context, DeckPanelWidget.class);
        i.setAction(ACTION_CMD);
        i.putExtra(EXTRA_CMD, cmd);
        if (arg != null) i.putExtra(EXTRA_ARG, arg);
        PendingIntent p = PendingIntent.getBroadcast(context, requestCode, i, PendingIntent.FLAG_UPDATE_CURRENT | PendingIntent.FLAG_IMMUTABLE);
        v.setOnClickPendingIntent(viewId, p);
    }
}
