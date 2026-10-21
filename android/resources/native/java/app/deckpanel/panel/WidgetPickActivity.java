package app.deckpanel.panel;

import android.app.Activity;
import android.os.Bundle;
import android.view.View;
import android.widget.AdapterView;
import android.widget.ArrayAdapter;
import android.widget.ListView;
import android.widget.TextView;

import org.json.JSONArray;
import org.json.JSONObject;

import java.util.ArrayList;
import java.util.List;

/** Выбор приложения или скрипта, который запускает кнопка на виджете. Список берётся из вкладки «Инструменты» в DeckPanel на ПК. */
public class WidgetPickActivity extends Activity {
    private final List<String> ids = new ArrayList<String>();
    private final List<String> names = new ArrayList<String>();

    @Override
    protected void onCreate(Bundle savedInstanceState) {
        super.onCreate(savedInstanceState);
        int pad = (int) (20 * getResources().getDisplayMetrics().density);
        android.widget.LinearLayout root = new android.widget.LinearLayout(this);
        root.setOrientation(android.widget.LinearLayout.VERTICAL);
        root.setPadding(pad, pad, pad, pad);

        TextView title = new TextView(this);
        title.setText("Что запускать кнопкой на виджете");
        title.setTextSize(18);
        root.addView(title);

        final TextView status = new TextView(this);
        status.setText("Загрузка списка с ПК…");
        status.setPadding(0, pad / 2, 0, pad / 2);
        root.addView(status);

        final ListView list = new ListView(this);
        root.addView(list);
        ConsoleTheme.apply(root);
        setContentView(root);

        list.setOnItemClickListener(new AdapterView.OnItemClickListener() {
            @Override public void onItemClick(AdapterView<?> parent, View view, int position, long id) {
                WidgetApi.prefs(WidgetPickActivity.this).edit()
                    .putString("app_id", ids.get(position)).putString("app_name", names.get(position)).apply();
                DeckPanelWidget.refreshInBackground(getApplicationContext(), "state");
                finish();
            }
        });

        new Thread(new Runnable() {
            @Override public void run() {
                final WidgetApi.Result r = WidgetApi.state(WidgetPickActivity.this);
                runOnUiThread(new Runnable() {
                    @Override public void run() {
                        JSONArray scripts = r.ok() && r.json != null ? r.json.optJSONArray("scripts") : null;
                        if (scripts == null) {
                            status.setText(r.status == 401 ? "Подключите ПК: нажмите на название виджета" : "ПК недоступен");
                            return;
                        }
                        for (int i = 0; i < scripts.length(); i++) {
                            JSONObject s = scripts.optJSONObject(i);
                            if (s == null) continue;
                            ids.add(s.optString("id"));
                            names.add(s.optString("name") + (s.optBoolean("running") ? "  (запущено)" : ""));
                        }
                        status.setText(ids.isEmpty()
                            ? "Список пуст. На ПК откройте DeckPanel, вкладка «Инструменты», добавьте программу или скрипт."
                            : "Выберите программу или скрипт:");
                        list.setAdapter(new ArrayAdapter<String>(WidgetPickActivity.this, android.R.layout.simple_list_item_1, names) {
                            @Override public View getView(int position, View convertView, android.view.ViewGroup parent) {
                                View row = super.getView(position, convertView, parent);
                                ConsoleTheme.apply(row);
                                return row;
                            }
                        });
                    }
                });
            }
        }).start();
    }
}
