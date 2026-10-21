package app.deckpanel.panel;

import android.app.Activity;
import android.appwidget.AppWidgetManager;
import android.content.Intent;
import android.os.Build;
import android.os.Bundle;
import android.text.InputType;
import android.view.View;
import android.widget.Button;
import android.widget.EditText;
import android.widget.LinearLayout;
import android.widget.TextView;

/** Подключение виджета к ПК: адрес агента и PIN из панели (кнопка 📱) или из меню значка в трее. */
public class WidgetSetupActivity extends Activity {
    private int widgetId = AppWidgetManager.INVALID_APPWIDGET_ID;

    @Override
    protected void onCreate(Bundle savedInstanceState) {
        super.onCreate(savedInstanceState);
        Bundle extras = getIntent().getExtras();
        if (extras != null) widgetId = extras.getInt(AppWidgetManager.EXTRA_APPWIDGET_ID, AppWidgetManager.INVALID_APPWIDGET_ID);
        // Если пользователь закроет окно без подключения, добавление виджета отменяется
        setResult(RESULT_CANCELED, new Intent().putExtra(AppWidgetManager.EXTRA_APPWIDGET_ID, widgetId));

        int pad = (int) (20 * getResources().getDisplayMetrics().density);
        LinearLayout root = new LinearLayout(this);
        root.setOrientation(LinearLayout.VERTICAL);
        root.setPadding(pad, pad, pad, pad);

        TextView title = new TextView(this);
        title.setText("Подключить виджет к ПК");
        title.setTextSize(20);
        root.addView(title);

        TextView hint = new TextView(this);
        hint.setText("Адрес и PIN: в панели DeckPanel на ПК кнопка 📱. ПК и телефон должны быть в одной сети Wi-Fi.");
        hint.setPadding(0, pad / 2, 0, pad / 2);
        root.addView(hint);

        final EditText address = new EditText(this);
        address.setHint("Адрес, например 192.168.1.10:4780");
        address.setInputType(InputType.TYPE_CLASS_TEXT | InputType.TYPE_TEXT_VARIATION_URI);
        address.setText(WidgetApi.prefs(this).getString("address", ""));
        root.addView(address);

        final EditText pin = new EditText(this);
        pin.setHint("PIN из 6 цифр (не нужен, если уже подключались)");
        pin.setInputType(InputType.TYPE_CLASS_NUMBER);
        root.addView(pin);

        final TextView status = new TextView(this);
        status.setPadding(0, pad / 2, 0, pad / 2);
        root.addView(status);

        final Button connect = new Button(this);
        connect.setText("Подключить");
        root.addView(connect);
        ConsoleTheme.apply(root);
        setContentView(root);

        connect.setOnClickListener(new View.OnClickListener() {
            @Override public void onClick(View v) {
                final String addr = WidgetApi.normalizeAddress(address.getText().toString());
                final String code = pin.getText().toString().trim();
                if (addr.isEmpty() || (code.length() != 6 && code.length() != 0)) {
                    status.setText("Введите адрес и PIN из 6 цифр (PIN можно пропустить, если это устройство уже подключалось)");
                    return;
                }
                connect.setEnabled(false);
                status.setText("Подключаемся…");
                new Thread(new Runnable() {
                    @Override public void run() {
                        final WidgetApi.Result r = WidgetApi.pair(addr, code, "Виджет " + Build.MODEL);
                        runOnUiThread(new Runnable() {
                            @Override public void run() {
                                connect.setEnabled(true);
                                if (r.ok() && r.json != null && r.json.optString("token").length() > 0) {
                                    WidgetApi.save(WidgetSetupActivity.this, addr, r.json.optString("token"));
                                    setResult(RESULT_OK, new Intent().putExtra(AppWidgetManager.EXTRA_APPWIDGET_ID, widgetId));
                                    DeckPanelWidget.refreshInBackground(getApplicationContext(), null);
                                    finish();
                                } else if (r.status == 0) {
                                    status.setText("ПК не отвечает. Проверьте адрес, Wi-Fi и что агент запущен.");
                                } else {
                                    status.setText(r.json != null ? r.json.optString("message", "PIN не подошёл") : "PIN не подошёл");
                                }
                            }
                        });
                    }
                }).start();
            }
        });
    }
}
