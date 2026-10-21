// Поиск подключения микрофона INMP441 на классическом ESP32: перебирает пары выводов BCLK/WS и для каждой пары все выводы SD.
// Нужен, когда не известно, к каким GPIO фактически подключены провода SCK, WS и SD. Результат: строки "MICFOUND bclk ws sd".
// Безопасность: выводы-кандидаты на выход работают с минимальной силой тока (5 мА), GPIO 0, 2 и ножки флеш не трогаются.
#include <Arduino.h>
#include "driver/i2s.h"
#include "driver/gpio.h"

static const int OUT_PINS[] = {4, 5, 12, 13, 14, 15, 16, 17, 18, 19, 21, 22, 23, 25, 26, 27, 32, 33};
static const int IN_PINS[]  = {4, 5, 12, 13, 14, 15, 16, 17, 18, 19, 21, 22, 23, 25, 26, 27, 32, 33, 34, 35, 36, 39};
static const int N_OUT = sizeof(OUT_PINS) / sizeof(OUT_PINS[0]);
static const int N_IN = sizeof(IN_PINS) / sizeof(IN_PINS[0]);
#define PORT I2S_NUM_0

// Похоже ли на звук с микрофона: старшие 4 бита всех отсчётов повторяют знак (24 бита в 32-битном слове), значения меняются
static bool looksLikeMic(const int32_t* v, int n) {
  // Настоящий микрофон даёт непрерывный шумовой фон: почти все отсчёты разные. Редкие всплески от наводок на свободный вывод не подходят.
  int changes = 0;
  for (int i = 0; i < n; i++) {
    int32_t top = v[i] >> 28;
    if (top != 0 && top != -1) return false;
    if (i > 0 && v[i] != v[i - 1]) changes++;
  }
  return changes >= (n * 3) / 4;
}

static bool tryPair(int bclk, int ws) {
  i2s_config_t cfg = {};
  cfg.mode = (i2s_mode_t)(I2S_MODE_MASTER | I2S_MODE_RX);
  cfg.sample_rate = 48000;
  cfg.bits_per_sample = I2S_BITS_PER_SAMPLE_32BIT;
  cfg.channel_format = I2S_CHANNEL_FMT_RIGHT_LEFT;
  cfg.communication_format = I2S_COMM_FORMAT_STAND_I2S;
  cfg.intr_alloc_flags = ESP_INTR_FLAG_LEVEL1;
  cfg.dma_buf_count = 4;
  cfg.dma_buf_len = 64;
  if (i2s_driver_install(PORT, &cfg, 0, NULL) != ESP_OK) return false;
  gpio_set_drive_capability((gpio_num_t)bclk, GPIO_DRIVE_CAP_0);
  gpio_set_drive_capability((gpio_num_t)ws, GPIO_DRIVE_CAP_0);

  bool found = false;
  i2s_pin_config_t pins = {};
  pins.mck_io_num = I2S_PIN_NO_CHANGE;
  pins.bck_io_num = bclk;
  pins.ws_io_num = ws;
  pins.data_out_num = I2S_PIN_NO_CHANGE;
  pins.data_in_num = I2S_PIN_NO_CHANGE;
  i2s_set_pin(PORT, &pins);
  delay(130);                                   // микрофону нужно около 85 мс тактов после включения

  for (int k = 0; k < N_IN; k++) {
    int sd = IN_PINS[k];
    if (sd == bclk || sd == ws) continue;
    pins.data_in_num = sd;
    i2s_set_pin(PORT, &pins);
    gpio_set_pull_mode((gpio_num_t)sd, GPIO_PULLDOWN_ONLY);
    i2s_zero_dma_buffer(PORT);
    int32_t buf[64];
    size_t got = 0;
    i2s_read(PORT, buf, sizeof(buf), &got, 20 / portTICK_PERIOD_MS);   // отбрасываем старые данные
    i2s_read(PORT, buf, sizeof(buf), &got, 20 / portTICK_PERIOD_MS);
    int n = got / sizeof(int32_t);
    if (n >= 16) {
      // слоты чередуются: левый и правый отсчёты проверяем отдельно
      int32_t left[32], right[32];
      int l = 0, r = 0;
      for (int i = 0; i + 1 < n && l < 32; i += 2) { left[l++] = buf[i]; right[r++] = buf[i + 1]; }
      bool okL = looksLikeMic(left, l), okR = looksLikeMic(right, r);
      if (okL || okR) {
        Serial.printf("MICFOUND bclk=%d ws=%d sd=%d slot=%s\n", bclk, ws, sd, okL ? "left" : "right");
        found = true;
      }
    }
    gpio_set_pull_mode((gpio_num_t)sd, GPIO_FLOATING);
  }
  i2s_driver_uninstall(PORT);
  return found;
}

void setup() {
  Serial.begin(115200);
  delay(500);
  Serial.println("MICSCAN старт");
  int hits = 0;
  for (int a = 0; a < N_OUT; a++) {
    for (int b = 0; b < N_OUT; b++) {
      if (a == b) continue;
      if (tryPair(OUT_PINS[a], OUT_PINS[b])) hits++;
    }
    Serial.printf("MICSCAN прогресс %d/%d\n", a + 1, N_OUT);
  }
  Serial.printf("MICSCAN готово, находок: %d\n", hits);
}

void loop() { delay(1000); }
