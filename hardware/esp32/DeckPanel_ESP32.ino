/*
 * ============================================================================
 * DeckPanel ESP32 Hardware Console Firmware
 * Hercules Stream 200 XLR style Audio Mixer & Macro Controller
 * ============================================================================
 * 
 * Features:
 *  - 4x Rotary Encoders (EC11) with quadrature decoding & step filtering
 *  - 4x Push buttons on encoders (Mute / Secondary action)
 *  - 4x Tactile / Mechanical Action buttons (Run actions / hotkeys / OBS)
 *  - 2x Navigation buttons (Page Prev / Page Next)
 *  - High-speed bidirectional Serial bridge (115200 baud)
 *  - Optional 0.96" / 1.3" I2C OLED (SSD1306 128x64) with 4-track layout:
 *      * Channel names
 *      * Volume bars (0..100%)
 *      * Real-time VU-meter peak bars (25 Hz)
 *      * Mute indicators & current active page
 *  - Optional WS2812B RGB NeoPixels (channel color illumination & mute warning)
 * 
 * Hardware Compatibility:
 *  - ESP32-WROOM-32 / NodeMCU ESP32
 *  - ESP32-S2 / ESP32-S3
 *  - Arduino / RP2040 / STM32 (pins can be remapped in pin config below)
 * ============================================================================
 */

#include <Arduino.h>

// ----------------------------------------------------------------------------
// Options & Features
// ----------------------------------------------------------------------------
#define ENABLE_OLED_DISPLAY  1   // 1 = SSD1306 128x64 I2C OLED enabled, 0 = Serial only
#define ENABLE_NEOPIXEL_LEDS 0   // 1 = WS2812B RGB LEDs enabled, 0 = disabled
#ifndef ENABLE_MIC_I2S
  #define ENABLE_MIC_I2S     0   // 1 = микрофон INMP441 (I2S) для голосового помощника; только ESP32-S3 (окружение esp32s3mic)
#endif

// ----------------------------------------------------------------------------
// Карта пинов. Все назначения в одном месте, на каждой плате свои допустимые GPIO.
// Кнопки и контакты энкодеров замыкаются на GND, подтяжка включается программно (INPUT_PULLUP).
// ----------------------------------------------------------------------------
#if CONFIG_IDF_TARGET_ESP32S3
  // ESP32-S3 DevKitC-1. В S3 нет GPIO 22-25, 19/20 заняты USB, 35-37 заняты PSRAM у модулей R8,
  // 0/3/45/46 это ножки загрузки. I2C на S3 по умолчанию 8 и 9.
  #define PIN_I2C_SDA        8
  #define PIN_I2C_SCL        9
  #define PIN_NEOPIXEL      14
  #define ENCODER_PIN_TABLE { {1, 2, 38}, {4, 5, 39}, {6, 7, 40}, {15, 16, 41} }   // {A, B, кнопка}
  #define ACTION_PIN_TABLE  { 10, 11, 12, 13 }
#else
  // Классический ESP32 (DevKit v1, 30 или 38 выводов). Занято: 21/22 под I2C дисплея, 6-11 под флеш,
  // 34-39 только на вход и без подтяжки, поэтому не используются. GPIO 12 и 15 это ножки загрузки:
  // кнопки на них допустимы, но не ставьте на эти линии внешние подтягивающие резисторы к 3V3.
  #define PIN_I2C_SDA       21
  #define PIN_I2C_SCL       22
  #define PIN_NEOPIXEL       2
  #if ENABLE_MIC_I2S
    // С микрофоном INMP441 линии I2S занимают GPIO 25, 32 и 33: у энкодеров 2 и 3 вращение отключено (255), кнопки остаются.
    #define ENCODER_PIN_TABLE { {18, 19, 23}, {255, 255, 27}, {255, 255, 14}, {16, 17, 13} }   // {A, B, кнопка}
  #else
    #define ENCODER_PIN_TABLE { {18, 19, 23}, {25, 26, 27}, {32, 33, 14}, {16, 17, 13} }   // {A, B, кнопка}
  #endif
  #define ACTION_PIN_TABLE  { 4, 5, 15, 12 }
#endif

// ----------------------------------------------------------------------------
// Микрофон I2S (INMP441): 16 кГц, моно. Агент включает поток командой MIC_ON и выключает MIC_OFF.
// Звук уходит строками "MIC <base64 из 320 отсчётов int16>" каждые 20 мс (около 43 КБ/с), поэтому на классическом ESP32 через
// UART-мост нужна скорость 921600 (окружение esp32mic). Подключение INMP441: SCK -> BCLK, WS -> WS, SD -> SD, L/R -> GND, VDD -> 3V3, GND -> GND.
// ----------------------------------------------------------------------------
#if ENABLE_MIC_I2S
  #include "driver/i2s.h"
  #if CONFIG_IDF_TARGET_ESP32S3
    #define PIN_MIC_BCLK 17
    #define PIN_MIC_WS   18
    #define PIN_MIC_SD   21
  #else
    // Классический ESP32: SCK -> GPIO 32, WS -> GPIO 25, SD -> GPIO 33. Эти линии занимали вращение энкодеров 2 и 3 (см. ENCODER_PIN_TABLE).
    // Если микрофон подключён иначе, найдите выводы утилитой tools/micscan (окружение micscan).
    #define PIN_MIC_BCLK 32
    #define PIN_MIC_WS   25
    #define PIN_MIC_SD   33
  #endif
  #define MIC_PORT     I2S_NUM_0
  #define MIC_FRAME    320               // отсчётов в кадре (20 мс при 16 кГц)
  bool micStreaming = false;
  int16_t micFrame[MIC_FRAME];
  int micFrameFill = 0;
  float dcPrevX = 0, dcPrevY = 0;   // блокировка постоянной составляющей: у INMP441 она заметна (около -3% шкалы)

  void micInit() {
    i2s_config_t cfg = {};
    cfg.mode = (i2s_mode_t)(I2S_MODE_MASTER | I2S_MODE_RX);
    cfg.sample_rate = 16000;
    cfg.bits_per_sample = I2S_BITS_PER_SAMPLE_32BIT;
    cfg.channel_format = I2S_CHANNEL_FMT_RIGHT_LEFT;   // читаем оба слота, берём левый (L/R на GND): так же найден микрофон утилитой micscan
    cfg.communication_format = I2S_COMM_FORMAT_STAND_I2S;
    cfg.intr_alloc_flags = ESP_INTR_FLAG_LEVEL1;
    cfg.dma_buf_count = 6;
    cfg.dma_buf_len = 160;
    cfg.use_apll = false;
    i2s_pin_config_t pins = {};
    pins.mck_io_num = I2S_PIN_NO_CHANGE;
    pins.bck_io_num = PIN_MIC_BCLK;
    pins.ws_io_num = PIN_MIC_WS;
    pins.data_out_num = I2S_PIN_NO_CHANGE;
    pins.data_in_num = PIN_MIC_SD;
    if (i2s_driver_install(MIC_PORT, &cfg, 0, NULL) == ESP_OK) {
      i2s_set_pin(MIC_PORT, &pins);
      i2s_zero_dma_buffer(MIC_PORT);
    }
  }

  static const char B64[] = "ABCDEFGHIJKLMNOPQRSTUVWXYZabcdefghijklmnopqrstuvwxyz0123456789+/";

  void micSendFrame() {
    const uint8_t* raw = (const uint8_t*)micFrame;
    const int n = MIC_FRAME * 2;               // 640 байт, кратно 3 не является: добиваем символами '='
    static char out[(((MIC_FRAME * 2) + 2) / 3) * 4 + 8];
    int o = 0;
    for (int i = 0; i < n; i += 3) {
      uint32_t v = (uint32_t)raw[i] << 16;
      if (i + 1 < n) v |= (uint32_t)raw[i + 1] << 8;
      if (i + 2 < n) v |= raw[i + 2];
      out[o++] = B64[(v >> 18) & 63];
      out[o++] = B64[(v >> 12) & 63];
      out[o++] = (i + 1 < n) ? B64[(v >> 6) & 63] : '=';
      out[o++] = (i + 2 < n) ? B64[v & 63] : '=';
    }
    out[o] = '\0';
    Serial.print("MIC ");
    Serial.println(out);
  }

  // Забирает готовые отсчёты из DMA без ожидания и отправляет полный кадр
  void micPump() {
    if (!micStreaming) return;
    int32_t chunk[64];
    size_t got = 0;
    while (i2s_read(MIC_PORT, chunk, sizeof(chunk), &got, 0) == ESP_OK && got > 0) {
      int count = got / sizeof(int32_t);
      for (int i = 0; i + 1 < count; i += 2) {   // слоты чередуются: левый, правый
        // INMP441 отдаёт 24 бита в старших разрядах 32-битного слова; >>14 даёт 16 бит с запасом усиления
        float x = (float)(chunk[i] >> 14);
        float y = x - dcPrevX + 0.995f * dcPrevY;      // фильтр высоких частот около 13 Гц убирает смещение
        dcPrevX = x;
        dcPrevY = y;
        int32_t v = (int32_t)y;
        if (v > 32767) v = 32767;
        if (v < -32768) v = -32768;
        micFrame[micFrameFill++] = (int16_t)v;
        if (micFrameFill == MIC_FRAME) {
          micSendFrame();
          micFrameFill = 0;
        }
      }
    }
  }
#endif

#if ENABLE_OLED_DISPLAY
  #include <Wire.h>
  #include <Adafruit_GFX.h>
  #include <Adafruit_SSD1306.h>

  #define SCREEN_WIDTH 128
  #define SCREEN_HEIGHT 64
  #define OLED_RESET    -1
  #define SCREEN_ADDRESS 0x3C
  Adafruit_SSD1306 display(SCREEN_WIDTH, SCREEN_HEIGHT, &Wire, OLED_RESET);
#endif

#if ENABLE_NEOPIXEL_LEDS
  #include <Adafruit_NeoPixel.h>
  #define NEOPIXEL_PIN   PIN_NEOPIXEL
  #define NUM_PIXELS     4
  Adafruit_NeoPixel strip(NUM_PIXELS, NEOPIXEL_PIN, NEO_GRB + NEO_KHZ800);
#endif

// ----------------------------------------------------------------------------
// Pin Definitions (ESP32 Standard)
// ----------------------------------------------------------------------------
struct EncoderPins {
  uint8_t pinA;
  uint8_t pinB;
  uint8_t pinBtn;
};

// 4 Rotary Encoders (CLK, DT, SW)
const EncoderPins ENCODERS[4] = ENCODER_PIN_TABLE;

// 4 Action Buttons (Cherry MX / Tactile switches)
const uint8_t ACTION_PINS[4] = ACTION_PIN_TABLE;

// Page Navigation (Optional dedicated buttons, -1 if not used)
const int8_t PIN_PAGE_PREV = -1; // на классическом ESP32 GPIO 34/35 без внутренней подтяжки: нужен внешний резистор 10 кОм к 3V3
const int8_t PIN_PAGE_NEXT = -1; // то же ограничение, что у GPIO 35

// ----------------------------------------------------------------------------
// Data Structures
// ----------------------------------------------------------------------------
struct TrackData {
  char channel[16];
  char name[16];
  int volume;
  bool muted;
  int vu;
  uint32_t color;
};

TrackData tracks[4];
char currentPageName[24] = "Page 1";
int currentPageIdx = 0;
bool oledReady = false;

// ----------------------------------------------------------------------------
// Encoder & Button Debouncing State
// ----------------------------------------------------------------------------
struct EncoderState {
  uint8_t prevState;
  int8_t subStep;
  int8_t deltaAcc;
  unsigned long lastTurnTime;
};

EncoderState encStates[4];

struct ButtonState {
  bool isPressed;
  unsigned long lastChangeTime;
  unsigned long pressStartTime;
  bool longPressHandled;
};

ButtonState encBtnStates[4];
ButtonState actBtnStates[4];

// Half-step / Full-step gray code state table for EC11
// 0: Invalid, 1: CW, -1: CCW
static const int8_t ENC_TABLE[16] = {
   0, -1,  1,  0,
   1,  0,  0, -1,
  -1,  0,  0,  1,
   0,  1, -1,  0
};

// Helper: parse hex color string "#RRGGBB" into 24-bit RGB
uint32_t parseHexColor(const char* hex) {
  if (!hex || hex[0] != '#' || strlen(hex) < 7) return 0xFFC83D;
  long val = strtol(hex + 1, NULL, 16);
  return (uint32_t)val;
}

// ----------------------------------------------------------------------------
// Display Rendering
// ----------------------------------------------------------------------------
#if ENABLE_OLED_DISPLAY
void drawDisplay() {
  if (!oledReady) return;

  display.clearDisplay();
  display.setTextColor(SSD1306_WHITE);

  // --- Header: Current Page ---
  display.setTextSize(1);
  display.setCursor(0, 0);
  display.print("P");
  display.print(currentPageIdx + 1);
  display.print(":");
  display.print(currentPageName);

  // Status icon
  display.setCursor(110, 0);
  display.print("DP");
  display.drawLine(0, 9, 127, 9, SSD1306_WHITE);

  // --- 4 Channel Strips ---
  // Width per channel: 32 px (32 * 4 = 128 px)
  for (int i = 0; i < 4; i++) {
    int x = i * 32;

    // Track Name (Truncated to 4-5 chars)
    display.setCursor(x + 2, 12);
    char shortName[6];
    strncpy(shortName, tracks[i].name[0] ? tracks[i].name : tracks[i].channel, 5);
    shortName[5] = '\0';
    display.print(shortName);

    // Volume or Mute Status
    display.setCursor(x + 2, 22);
    if (tracks[i].muted) {
      display.print("[M]");
    } else {
      display.print(tracks[i].volume);
      display.print("%");
    }

    // Volume Bar (Vertical, x+4, y=32..61, h=30, w=10)
    int barX = x + 4;
    int barY = 33;
    int barW = 10;
    int barH = 29;
    display.drawRect(barX, barY, barW, barH, SSD1306_WHITE);
    int fillH = map(constrain(tracks[i].volume, 0, 100), 0, 100, 0, barH - 2);
    if (fillH > 0 && !tracks[i].muted) {
      display.fillRect(barX + 1, barY + barH - 1 - fillH, barW - 2, fillH, SSD1306_WHITE);
    }

    // VU Peak Bar (Vertical thin, x+16, y=32..61, h=30, w=4)
    int vuX = x + 18;
    int vuW = 4;
    display.drawRect(vuX, barY, vuW, barH, SSD1306_WHITE);
    int vuFill = map(constrain(tracks[i].vu, 0, 100), 0, 100, 0, barH - 2);
    if (vuFill > 0) {
      display.fillRect(vuX + 1, barY + barH - 1 - vuFill, vuW - 2, vuFill, SSD1306_WHITE);
    }

    // Channel separator line
    if (i < 3) {
      display.drawFastVLine(x + 31, 10, 54, SSD1306_WHITE);
    }
  }

  display.display();
}
#endif

// ----------------------------------------------------------------------------
// NeoPixel Update
// ----------------------------------------------------------------------------
void updateLeds() {
#if ENABLE_NEOPIXEL_LEDS
  for (int i = 0; i < 4; i++) {
    if (tracks[i].muted) {
      // Red blinking or solid red on mute
      strip.setPixelColor(i, strip.Color(200, 0, 0));
    } else {
      uint32_t col = tracks[i].color;
      uint8_t r = (col >> 16) & 0xFF;
      uint8_t g = (col >> 8) & 0xFF;
      uint8_t b = col & 0xFF;

      // Brightness scaling based on volume
      float scale = tracks[i].volume / 100.0f;
      strip.setPixelColor(i, strip.Color((uint8_t)(r * scale), (uint8_t)(g * scale), (uint8_t)(b * scale)));
    }
  }
  strip.show();
#endif
}

// ----------------------------------------------------------------------------
// Serial Command Processing (Agent -> Controller)
// ----------------------------------------------------------------------------
void processSerialLine(char* line) {
  // Trim trailing whitespace
  int len = strlen(line);
  while (len > 0 && (line[len - 1] == '\r' || line[len - 1] == '\n' || line[len - 1] == ' ')) {
    line[--len] = '\0';
  }
  if (len == 0) return;

  // 1. PING -> PONG
  if (strcmp(line, "PING") == 0) {
    Serial.println("PONG");
    return;
  }

#if ENABLE_MIC_I2S
  if (strcmp(line, "MIC_ON") == 0) { micStreaming = true; micFrameFill = 0; return; }
  if (strcmp(line, "MIC_OFF") == 0) { micStreaming = false; return; }
#endif

  // 2. WELCOME DeckPanel <version>
  if (strncmp(line, "WELCOME", 7) == 0) {
    Serial.println("DECKPANEL_HW_OK ESP32");
    return;
  }

  // 3. TRACK <idx> <channel> <vol> <mute> <name> <color>
  if (strncmp(line, "TRACK ", 6) == 0) {
    int idx = -1, vol = 0, mute = 0;
    char ch[16] = {0}, name[16] = {0}, color[10] = {0};
    int parsed = sscanf(line + 6, "%d %15s %d %d %15s %9s", &idx, ch, &vol, &mute, name, color);
    if (parsed >= 4 && idx >= 0 && idx < 4) {
      strncpy(tracks[idx].channel, ch, 15);
      tracks[idx].volume = constrain(vol, 0, 100);
      tracks[idx].muted = (mute == 1);
      if (parsed >= 5) {
        // Replace underscores back with spaces
        for (int c = 0; name[c]; c++) if (name[c] == '_') name[c] = ' ';
        strncpy(tracks[idx].name, name, 15);
      }
      if (parsed >= 6) {
        tracks[idx].color = parseHexColor(color);
      }
      updateLeds();
#if ENABLE_OLED_DISPLAY
      drawDisplay();
#endif
    }
    return;
  }

  // 4. VU <v0>,<v1>,<v2>,<v3>
  if (strncmp(line, "VU ", 3) == 0) {
    int v[4] = {0, 0, 0, 0};
    sscanf(line + 3, "%d,%d,%d,%d", &v[0], &v[1], &v[2], &v[3]);
    for (int i = 0; i < 4; i++) {
      tracks[i].vu = constrain(v[i], 0, 100);
    }
#if ENABLE_OLED_DISPLAY
    static unsigned long lastVuDraw = 0;
    if (millis() - lastVuDraw >= 40) { // Max 25 FPS display redraw
      lastVuDraw = millis();
      drawDisplay();
    }
#endif
    return;
  }

  // 5. PAGE <idx> <name>
  if (strncmp(line, "PAGE ", 5) == 0) {
    int pIdx = 0;
    char pName[24] = {0};
    if (sscanf(line + 5, "%d %23[^\r\n]", &pIdx, pName) >= 1) {
      currentPageIdx = pIdx;
      if (strlen(pName) > 0) {
        for (int c = 0; pName[c]; c++) if (pName[c] == '_') pName[c] = ' ';
        strncpy(currentPageName, pName, 23);
      }
#if ENABLE_OLED_DISPLAY
      drawDisplay();
#endif
    }
    return;
  }
}

// ----------------------------------------------------------------------------
// Hardware Input Scanning (Encoders & Buttons)
// ----------------------------------------------------------------------------
void scanEncoders() {
  unsigned long now = millis();

  for (int i = 0; i < 4; i++) {
    if (ENCODERS[i].pinA == 255) continue;   // вращение отключено (линии заняты микрофоном)
    uint8_t a = digitalRead(ENCODERS[i].pinA);
    uint8_t b = digitalRead(ENCODERS[i].pinB);
    uint8_t curState = (a << 1) | b;

    if (curState != (encStates[i].prevState & 0x03)) {
      uint8_t transition = ((encStates[i].prevState & 0x03) << 2) | curState;
      int8_t step = ENC_TABLE[transition];

      if (step != 0) {
        encStates[i].subStep += step;
        // Standard mechanical EC11 detent has 2 or 4 sub-steps per click
        if (encStates[i].subStep >= 2) {
          encStates[i].deltaAcc += 1;
          encStates[i].subStep = 0;
        } else if (encStates[i].subStep <= -2) {
          encStates[i].deltaAcc -= 1;
          encStates[i].subStep = 0;
        }
      }
      encStates[i].prevState = curState;
      encStates[i].lastTurnTime = now;
    }

    // Flush accumulated delta
    if (encStates[i].deltaAcc != 0 && (now - encStates[i].lastTurnTime >= 10 || abs(encStates[i].deltaAcc) >= 3)) {
      Serial.print("ENC ");
      Serial.print(i);
      Serial.print(" ");
      if (encStates[i].deltaAcc > 0) Serial.print("+");
      Serial.println(encStates[i].deltaAcc);
      encStates[i].deltaAcc = 0;
    }
  }
}

void scanButtons() {
  unsigned long now = millis();

  // 1. Encoder Push-Buttons (Mute / Select)
  for (int i = 0; i < 4; i++) {
    bool rawDown = (digitalRead(ENCODERS[i].pinBtn) == LOW); // Active LOW with pullup

    if (rawDown != encBtnStates[i].isPressed) {
      if (now - encBtnStates[i].lastChangeTime >= 35) { // 35ms debounce
        encBtnStates[i].isPressed = rawDown;
        encBtnStates[i].lastChangeTime = now;

        if (rawDown) {
          encBtnStates[i].pressStartTime = now;
          encBtnStates[i].longPressHandled = false;
        } else {
          // Button released
          if (!encBtnStates[i].longPressHandled) {
            // Short click -> Send ENC_BTN <i>
            Serial.print("ENC_BTN ");
            Serial.println(i);
          }
        }
      }
    } else if (rawDown && !encBtnStates[i].longPressHandled && (now - encBtnStates[i].pressStartTime >= 800)) {
      // Долгое нажатие (>800 мс): энкодер 0 / 3 листают страницы, энкодер 1 / 2 листают профили
      encBtnStates[i].longPressHandled = true;
      if (i == 0) {
        Serial.println("PAGE_PREV");
      } else if (i == 3) {
        Serial.println("PAGE_NEXT");
      } else if (i == 1) {
        Serial.println("PROFILE_PREV");
      } else if (i == 2) {
        Serial.println("PROFILE_NEXT");
      }
    }
  }

  // 2. Action Buttons (Slots 0..3)
  for (int i = 0; i < 4; i++) {
    bool rawDown = (digitalRead(ACTION_PINS[i]) == LOW);

    if (rawDown != actBtnStates[i].isPressed) {
      if (now - actBtnStates[i].lastChangeTime >= 35) {
        actBtnStates[i].isPressed = rawDown;
        actBtnStates[i].lastChangeTime = now;

        if (rawDown) {
          // Action button clicked -> Send BTN <i>
          Serial.print("BTN ");
          Serial.println(i);
        }
      }
    }
  }

  // 3. Optional Dedicated Page Buttons
  if (PIN_PAGE_PREV >= 0) {
    static bool prevDown = false;
    bool down = (digitalRead(PIN_PAGE_PREV) == LOW);
    if (down && !prevDown) Serial.println("PAGE_PREV");
    prevDown = down;
  }
  if (PIN_PAGE_NEXT >= 0) {
    static bool nextDown = false;
    bool down = (digitalRead(PIN_PAGE_NEXT) == LOW);
    if (down && !nextDown) Serial.println("PAGE_NEXT");
    nextDown = down;
  }
}

// ----------------------------------------------------------------------------
// Setup & Loop
// ----------------------------------------------------------------------------
#ifndef DECKPANEL_BAUD
  #define DECKPANEL_BAUD 115200
#endif

void setup() {
  Serial.begin(DECKPANEL_BAUD);
  delay(100);
#if ENABLE_MIC_I2S
  micInit();
#endif

  // Initialize tracks defaults
  for (int i = 0; i < 4; i++) {
    tracks[i].volume = 50;
    tracks[i].muted = false;
    tracks[i].vu = 0;
    tracks[i].color = 0xFFC83D;
    sprintf(tracks[i].channel, "ch%d", i + 1);
    sprintf(tracks[i].name, "Track%d", i + 1);
  }

  // Configure Encoder Pins with Internal Pullup
  for (int i = 0; i < 4; i++) {
    pinMode(ENCODERS[i].pinBtn, INPUT_PULLUP);
    if (ENCODERS[i].pinA == 255) continue;
    pinMode(ENCODERS[i].pinA, INPUT_PULLUP);
    pinMode(ENCODERS[i].pinB, INPUT_PULLUP);
    encStates[i].prevState = (digitalRead(ENCODERS[i].pinA) << 1) | digitalRead(ENCODERS[i].pinB);
  }

  // Configure Action Button Pins
  for (int i = 0; i < 4; i++) {
    pinMode(ACTION_PINS[i], INPUT_PULLUP);
  }

  if (PIN_PAGE_PREV >= 0) pinMode(PIN_PAGE_PREV, INPUT_PULLUP);
  if (PIN_PAGE_NEXT >= 0) pinMode(PIN_PAGE_NEXT, INPUT_PULLUP);

#if ENABLE_NEOPIXEL_LEDS
  strip.begin();
  strip.setBrightness(120);
  strip.show();
#endif

#if ENABLE_OLED_DISPLAY
  Wire.begin(PIN_I2C_SDA, PIN_I2C_SCL);
  Wire.setClock(400000); // 400 kHz fast I2C
  if (display.begin(SSD1306_SWITCHCAPVCC, SCREEN_ADDRESS)) {
    oledReady = true;
    display.clearDisplay();
    display.setTextColor(SSD1306_WHITE);
    display.setTextSize(1);
    display.setCursor(20, 20);
    display.println("DeckPanel ESP32");
    display.setCursor(26, 36);
    display.println("Connecting...");
    display.display();
  }
#endif

  // Handshake with Agent
  Serial.println("HELLO");
  Serial.println("DECKPANEL_CONSOLE_READY");
}

void loop() {
  // 1. Scan Inputs
  scanEncoders();
  scanButtons();
#if ENABLE_MIC_I2S
  micPump();
#endif

  // 2. Read Incoming Serial Commands from DeckPanel Agent
  static char serialBuf[128];
  static uint8_t bufIdx = 0;

  while (Serial.available() > 0) {
    char c = (char)Serial.read();
    if (c == '\n' || c == '\r') {
      if (bufIdx > 0) {
        serialBuf[bufIdx] = '\0';
        processSerialLine(serialBuf);
        bufIdx = 0;
      }
    } else if (bufIdx < sizeof(serialBuf) - 1) {
      serialBuf[bufIdx++] = c;
    }
  }

  delay(1); // Small yield for RTOS stability
}
