"""Добавляет в сгенерированный Capacitor-проект Android нативный виджет DeckPanel.

Запуск (в CI после `npx cap add android`): python apply_native.py
Копирует исходники и ресурсы из android/resources/native и дописывает в AndroidManifest.xml приёмник виджета,
окно подключения и разрешение на обычный HTTP (агент в домашней сети работает без HTTPS).
"""
import shutil
import sys
from pathlib import Path

ROOT = Path(__file__).resolve().parent
NATIVE = ROOT / "resources" / "native"
APP = ROOT / "android" / "app" / "src" / "main"

if not APP.exists():
    sys.exit("Проект Android не создан: сначала npx cap add android")

shutil.copytree(NATIVE / "java", APP / "java", dirs_exist_ok=True)
shutil.copytree(NATIVE / "res", APP / "res", dirs_exist_ok=True)

manifest = APP / "AndroidManifest.xml"
text = manifest.read_text(encoding="utf-8")
if "DeckPanelWidget" in text:
    sys.exit(0)

declarations = """
        <receiver android:name="app.deckpanel.panel.DeckPanelWidget" android:exported="true" android:label="DeckPanel">
            <intent-filter>
                <action android:name="android.appwidget.action.APPWIDGET_UPDATE" />
            </intent-filter>
            <meta-data android:name="android.appwidget.provider" android:resource="@xml/deckpanel_widget_info" />
        </receiver>
        <activity android:name="app.deckpanel.panel.WidgetPickActivity" android:exported="false"
            android:label="Приложение для виджета" android:theme="@android:style/Theme.DeviceDefault.Dialog" />
        <activity android:name="app.deckpanel.panel.WidgetSetupActivity" android:exported="true"
            android:label="Подключить виджет DeckPanel" android:theme="@android:style/Theme.DeviceDefault.Dialog">
            <intent-filter>
                <action android:name="android.appwidget.action.APPWIDGET_CONFIGURE" />
            </intent-filter>
        </activity>
"""
text = text.replace("</application>", declarations + "    </application>", 1)
if "usesCleartextTraffic" not in text:
    text = text.replace("<application", '<application android:usesCleartextTraffic="true"', 1)
manifest.write_text(text, encoding="utf-8")
print("Виджет добавлен в проект Android")
