package app.deckpanel.panel;

import android.app.PendingIntent;
import android.appwidget.AppWidgetManager;
import android.appwidget.AppWidgetProvider;
import android.content.ComponentName;
import android.content.Context;
import android.content.Intent;
import android.widget.RemoteViews;

import org.json.JSONObject;

/**
 * Виджет рабочего стола Android: громкость, mute всего звука, микрофон и медиа на ПК с DeckPanel.
 * Кнопки отправляют команды агенту обычными HTTP-запросами. Пока устройство не подключено, виджет предлагает ввести PIN.
 */
public class DeckPanelWidget extends AppWidgetProvider {
    static final String ACTION_CMD = "app.deckpanel.panel.WIDGET_CMD";
    static final String EXTRA_CMD = "cmd";

    @Override
    public void onUpdate(Context context, AppWidgetManager manager, int[] ids) {
        render(context, manager, ids, null);
        refreshInBackground(context, null);
    }

    @Override
    public void onReceive(final Context context, Intent intent) {
        if (ACTION_CMD.equals(intent.getAction())) {
            final String cmd = intent.getStringExtra(EXTRA_CMD);
            final PendingResult pending = goAsync();
            new Thread(new Runnable() {
                @Override public void run() {
                    try {
                        refreshInBackground(context, cmd);
                    } finally {
                        pending.finish();
                    }
                }
            }).start();
            return;
        }
        super.onReceive(context, intent);
    }

    /** Выполняет команду (если она есть), читает состояние агента и перерисовывает все виджеты. */
    static void refreshInBackground(final Context context, final String cmd) {
        if (!WidgetApi.isPaired(context)) return;
        Runnable work = new Runnable() {
            @Override public void run() {
                WidgetApi.Result r = cmd != null ? WidgetApi.command(context, cmd) : WidgetApi.state(context);
                if (r.status == 401) WidgetApi.forget(context); // устройство удалено в DeckPanel: нужно подключить заново
                // Агент применяет команду и отвечает сразу: через мгновение читаем итоговое состояние
                if (cmd != null && r.ok()) {
                    try { Thread.sleep(400); } catch (InterruptedException ignored) { }
                    r = WidgetApi.state(context);
                }
                AppWidgetManager manager = AppWidgetManager.getInstance(context);
                int[] ids = manager.getAppWidgetIds(new ComponentName(context, DeckPanelWidget.class));
                render(context, manager, ids, r);
            }
        };
        if (android.os.Looper.myLooper() == android.os.Looper.getMainLooper()) new Thread(work).start();
        else work.run();
    }

    static void render(Context context, AppWidgetManager manager, int[] ids, WidgetApi.Result result) {
        for (int id : ids) {
            RemoteViews v = new RemoteViews(context.getPackageName(), R.layout.widget_deckpanel);
            boolean paired = WidgetApi.isPaired(context);

            String status;
            if (!paired) status = "Нажмите, чтобы подключить ПК";
            else if (result == null) status = "Загрузка…";
            else if (!result.ok() || result.json == null) status = result.status == 401 ? "Подключите ПК заново" : "ПК недоступен";
            else status = describe(result.json);
            v.setTextViewText(R.id.widget_status, status);

            Intent setup = new Intent(context, WidgetSetupActivity.class);
            setup.putExtra(AppWidgetManager.EXTRA_APPWIDGET_ID, id);
            PendingIntent setupIntent = PendingIntent.getActivity(context, id, setup, PendingIntent.FLAG_UPDATE_CURRENT | PendingIntent.FLAG_IMMUTABLE);
            v.setOnClickPendingIntent(R.id.widget_title, setupIntent);
            v.setOnClickPendingIntent(R.id.widget_status, setupIntent);

            bind(context, v, R.id.btn_vol_down, "volume_down", 1);
            bind(context, v, R.id.btn_vol_up, "volume_up", 2);
            bind(context, v, R.id.btn_mute_all, "mute_all", 3);
            bind(context, v, R.id.btn_mic, "mic_mute", 4);
            bind(context, v, R.id.btn_play, "media_play_pause", 5);
            bind(context, v, R.id.btn_next, "media_next", 6);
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

    private static void bind(Context context, RemoteViews v, int viewId, String cmd, int requestCode) {
        Intent i = new Intent(context, DeckPanelWidget.class);
        i.setAction(ACTION_CMD);
        i.putExtra(EXTRA_CMD, cmd);
        PendingIntent p = PendingIntent.getBroadcast(context, requestCode, i, PendingIntent.FLAG_UPDATE_CURRENT | PendingIntent.FLAG_IMMUTABLE);
        v.setOnClickPendingIntent(viewId, p);
    }
}
