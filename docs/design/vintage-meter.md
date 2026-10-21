# Vintage live audio meter

Built-in ImageGen supplied the high-resolution static housing and blank dial, saved as `panel/public/textures/vintage-meter-face.png`. Live scale marks, labels, readout and needle are rendered by the shared ES5 canvas engine `panel/public/vintage-meter.js`; the image contains no baked-in pointer or scale. The full web panel, Lite mixer and screensaver use the same engine.

The scale has zero at the center: 0 VU = -18 dBFS. This is a relative peak audio display, not an electrical voltage or radiation reading. Animation is capped at 30 frames per second, with exponential attack/release smoothing and at least 14 rendered transition frames. There is no simulated input signal.

Reference: user attachment `codex-clipboard-58a06206-ae01-47a5-977a-cd123d285549.png`.

## Exact ImageGen prompt

Use case: precise-object-edit. Create an upscaled, beautifully restored high-resolution instrument asset from the reference vintage Soviet analog radiation meter, for a live audio meter in a real dashboard. Preserve the distinctive squat round black metal housing and the warm ivory fan-shaped upper dial window. Straight-on orthographic view, centered and symmetrical, restrained authentic industrial design, subtle bronze edge wear, crisp brushed dark graphite metal, softly illuminated ivory enamel, realistic glass with very faint reflections. Make the lower half solid dark graphite metal with a small adjustment screw near the bottom center. IMPORTANT: the ivory dial window should occupy the top fan/semicircle of a round 1024x1024 housing, with its pivot at the center of the circular housing (50% x, 51% y) and its arc radius roughly 40% of image width. The scale, all text, all tick marks and moving needle will be drawn dynamically in code, so REMOVE ALL TEXT, numbers, tick marks, logos, radiation icons and the needle from this asset: leave a clean blank ivory dial. No surrounding device panel. Transparent exterior outside the circular housing. High-resolution 2048x2048 quality, polished but tactile, no neon. Reference image role: shape, materials and period aesthetic only.

The generated output is used at its native resolution; the requested resolution in the prompt is not a claim about the dimensions returned by ImageGen.

Renderer revision 4 keeps the cached housing and dial on a static canvas. A small
transparent canvas contains the moving needle and pivot; both sprites are cached
at the current pixel density. The readout restores only its own small patch at
most five times per second. Repeated identical VU messages do not restart a settled
animation. Both desktop and legacy iPad use these separate layers.

The Lite 6 clock separates its static face from the hands and seconds. It uses a
wall-clock-aligned timeout and refreshes after visibility/focus changes independently
from the audio meter. Home Screen mode on iOS 9 uses a timer for meter frames;
other clients use requestAnimationFrame capped at 30 fps. The Lite footer reports
the observed meter callback rate while the needle is moving; hardware FPS must
still be checked on the device.
