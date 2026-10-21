#include <Arduino.h>
// Поиск проводов на выводах ESP32: какие GPIO соединены с GND и с 3V3 (безопасно: выводы только читаются, подтяжки слабые).
// Нужен, чтобы найти, куда фактически подключён микрофон. Результат печатается в Serial раз в 2 секунды.
const int PINS[] = {0, 2, 4, 5, 12, 13, 14, 15, 16, 17, 18, 19, 21, 22, 23, 25, 26, 27, 32, 33};
const int N = sizeof(PINS) / sizeof(PINS[0]);

void setup() {
  Serial.begin(115200);
  delay(300);
}

void loop() {
  String gnd, vcc, other;
  for (int i = 0; i < N; i++) {
    int p = PINS[i];
    pinMode(p, INPUT_PULLUP);
    delay(2);
    int up = digitalRead(p);
    pinMode(p, INPUT_PULLDOWN);
    delay(2);
    int down = digitalRead(p);
    pinMode(p, INPUT);
    if (up == LOW) gnd += String(p) + " ";          // тянется к земле даже против подтяжки к 3V3
    else if (down == HIGH) vcc += String(p) + " ";  // тянется к 3V3 даже против подтяжки к земле
    else if (up != down) { }                        // свободный вывод: следует за подтяжкой
    else other += String(p) + " ";                  // не следует ни за одной подтяжкой
  }
  Serial.println("PINSCAN GND: " + gnd + "| 3V3: " + vcc + "| прочие: " + other);
  delay(2000);
}
