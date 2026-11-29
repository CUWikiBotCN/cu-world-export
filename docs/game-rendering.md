# How the game draws a frame

Created: 2026-11-29.

Notes for anyone who renders `.cuwe.zip` exports and wants the result to look like the game. They describe Casualties Unknown 1.0.2 (Unity 2022.3.62f3, URP 14 with the 2D renderer). The findings come from the game's project settings and assets, the disassembled fragment programs of its shaders, and in-game screenshots compared pixel by pixel with renders of the same view (2026-11-28 to 2026-11-29). Sections marked **open** are not resolved.

## Camera and resolution

- `PixelPerfectCamera` is on by default (game setting `pixelate`): assets at 8 pixels per unit, reference resolution 562 × 316, grid snapping *Upscale Render Texture*. The scene is drawn at 8 px per unit and scaled up by an integer factor. At 1920 × 1080 the factor is 3: the game renders 640 × 360 pixels, the view is 80 × 45 units, and the orthographic size is 22.5. Screenshots show the 3 × 3 pixel blocks.
- A map at 8 px per unit therefore has the game's own scene resolution.
- With `pixelate` off (the case on the machine used for the checks), the scene is drawn at window resolution. The orthographic size stays 22.5, so at 1080p sprites are point-sampled to 3 × 3 pixel blocks while lights, volumes and post-processing are smooth at full resolution. Downscaling a screenshot by 3 still gives an image that lines up with an 8 px per unit render.
- Post-processing and the full-screen passes run at window resolution (film grain varies inside the 3 × 3 blocks).
- The camera centre is kept within ±(half width − 40) of the layer centre.

## Colour space and blending

- The project uses linear colour space. Textures marked sRGB are decoded when sampled, renderer colours (`SpriteRenderer.color`) are converted to linear, and alpha blending happens in linear colour. Blending in sRGB instead makes faint overlays on dark ground far too dim (half white over black is sRGB 188, not 128).
- The camera and the URP asset have HDR on (`m_HDR`, `m_SupportsHDR`), so values above 1 reach bloom and grading.

## 2D lights

All lights in the exports are point or global `Light2D`s with blend style 0 (Multiply), additive overlap, no cookies and no shadows.

- **Colour**: URP uploads `intensity × color.a × color` with `SetGlobalColor`. Global shader colours are not converted to linear, so the inspector values act as linear values. Converting them makes lights about 3 times too dark at intensity 0.4.
- **Attenuation**: `saturate((1 − d / outer) / (1 − inner / outer))`, times the spot term for cones under 360° (the cone points along the light's local up axis), then looked up in `FalloffLookupTexture` (x: attenuation, y: `falloffIntensity`).
- **The falloff texture is sRGB** (`sRGBTexture: 1` in URP's package and in the game), so every lookup is decoded to linear. With falloff 0.5 the light at half the radius is 0.21 of full, not 0.5. A render that skips the decode lights far too much.
- **Lit sprites**: `colour × light` for Multiply. Unlit materials ignore lights.
- **Light volumes** (`volumeIntensityEnabled`): URP adds `volumeIntensity × light colour × attenuation` to the camera image (blend One One) after the batch of the highest sorting layer the light applies to.
- Checked against a screenshot of the layer 0 spawn: the light recovered from the screenshot (inverse grading divided by sprite colour) matches this model with a median ratio of 0.85; the alternatives (no decode, or converted colours) are off by factors of 2 to 3.

## Backgrounds

- Each chunk has a `ChunkBack` sprite renderer, tiled over the chunk, colour 0.5 grey (0.2 with the game setting `darkerbackground`). Some layers stack a second one: layer 8 adds an unlit `ventsBackgroundGlow` (sorting order −9998) over the lit `ventsBackground`. `chunks.json` only describes the first renderer; the objects of category `terrain` named `ChunkBack` have all of them.
- The layer 8 glow texture puts the cracks in its alpha channel (median alpha 2/255, a faint orange fringe, near-white cores). It is drawn as a normal unlit sprite: colour × 0.5, alpha blended in linear colour. A renderer that tiles sprites must keep partial alpha intact; compositing a tile onto a transparent image with itself as the mask multiplies colour by alpha and squares the alpha, which made the cracks about 3.7 times too dark.

## Liquids

`FluidManager.RenderFluids` draws one particle per liquid cell (only `1 ≤ x < width − 2`, `1 ≤ y < height − 2`):

- Full cells: 1.25 × 1.25 units, centred, so neighbours overlap by 0.125 units on each side.
- Surface cells (no liquid above and at least one side open): 1.25 × 0.625 units, moved down 0.3125. A flat surface's middle cells have liquid on both sides and stay full.
- Particles are drawn in x-then-y order with alpha blending.

The particle materials are shader graphs:

| Liquid | Look |
|---|---|
| Groundwater, dirty water, sap, oil, algae | A texture sampled in screen space, displaced per particle by two layers of value noise that move with time; alpha from the texture's blue channel and the 10 × 10 `LIQUIDCIRCLE` mask, so overlaps are denser and particle corners fainter. The colour is multiplied by the particle's start colour. Algae adds bright green Voronoi dots, one cell per unit in world space |
| Groundwater | Blends 50 % of the camera sorting layer texture (the image after the Default layer, `m_CameraSortingLayersTextureBound: 0`), sampled at `(x + 0.15 r, 1.1 − y + 0.15 g)` in screen uv with `r`, `g` from the water texture: the screen mirrored about the line 55 % up from the bottom. It depends on the camera |
| Magma | World-space texture displaced by Perlin noise, multiplied by the larger of the 2D light and an emission map, opaque, no mask |
| Red sludge | World-space texture, opaque |

Exports keep liquids where the game stopped simulating them; liquid near the camera keeps flowing in game, so a renderer may want to settle the grid first (port of `FluidManager.SimulationStep`).

## Post-processing

- One global `Volume` (`ProcessVolume`). Its `sharedProfile` stays the tutorial profile; `WorldGeneration.UpdateBiomePostProcess` sets `volume.profile` (the instance that takes effect) to `biomeProfiles[biomeDepth]` (layers 0–1 Gravel, 2 Sand, 3 Wasteland, 4 Jungle, 5 Ice, 6 Fungus, 7 Crystal, 8 Hot, 9 WWMR, 10 Ascent) or the tutorial profile.
- Colour grading is LDR (`m_ColorGradingMode: 0`): a 32³ LUT built by `LutBuilderLdr`, indexed with linear colour after post exposure and a clamp to [0, 1].
- Bloom (game setting `bloom`, on by default): profiles use threshold 0.975, intensity 8, scatter 0.7, clamp 1.2 (one profile has intensity 12, another threshold 1.2). It runs at window resolution with at most 6 mips, so its radius in world units shrinks on larger screens.
- Film grain (game setting `filmgrain`) and lens dirt are screen effects.

## Overlays and special lights

- Fog (`FogShader`), rain (`RainShader`) and the blue heart's pulse ring (`BlueHeartPulseShader`, a 1000-unit square under `DOSPAWN` on layers 9 and 10 whose alpha is a ring around a moving radius) are sprite renderers that cover the whole layer and follow the view or time. Drawn as plain sprites they hide everything (layer 5 has fog at alpha 0.88); a map should skip them.
- The Observer (the snail, `Observer`, sorting layer `Top`) follows the camera at `60 − biomeDepth` units (47.5 on layer 7) with alpha `clamp(1 − (d − 10) × 0.04, 0.1, 1)`, so it is normally off screen and faint and does not affect play. Only in an `immortalsnail` run does it chase the character at full alpha. A map can leave it out outside such runs.
- Layer 9 lights the terrain with `WWMRLight`, a sprite light (cookie `wwmrLightmap`, 700 × 700 px at 2 px per unit, intensity 1.25) that `WWMRLight.Update` moves to 0.74 times the camera position. It has no fixed place on the map. The layer 9 profile also enables chromatic aberration and vignette.

## Full-screen passes

`Renderer2D` has four `FullScreenPassRendererFeature`s after post-processing (injection point 600): `BonusScreenPass` (blur, hunger, droplets), `DamagePass` (blood loss, eye damage, radiation), `EffectsPass` (shader `ScreenPass`) and `AberPass` (aberration, distortion). `PlayerCamera.HandleScreenShaders` sets their parameters every frame from the character's state; for a healthy, rested character outside fog they are mostly neutral.

`ScreenPass` ends with:

1. `c = saturate(c × _BrightMult)` (on layer 0, `_BrightMult` rises from 0 to 1 within about 7.5 s after the layer finished generating);
2. `c = lerp(c, sqrt(c), _NightVisAmount)`;
3. **posterize**: `c = floor(c × _PosterizeSteps) / _PosterizeSteps`, with `_PosterizeSteps` 124 (800 for character type 1);
4. `c = lerp(c, sqrt(c), _Brightness)`, `_Brightness` being the game setting `brightness`.

The posterize gives dark areas their look: only the sRGB codes of the 1/124 levels appear (0, 22, 34, 43, 50, 56, …), dim greys that grade to blue lose red and green entirely, and light volumes end in a hard edge where they fall below 1/124 (the lifepod light, radius 35, stops at about 24 to 26 units). Earlier in the pass there is a sharpen at screen resolution (amount 0.4 at full stamina), a white balance driven by body temperature, saturation driven by blood and stimulants, and other state effects.

## Game settings and state that change the picture

| Setting or state | Default | Effect |
|---|---|---|
| `pixelate` | on | Pixel-perfect upscale (see Camera) |
| resolution, full screen | — | Upscale factor, view size, bloom radius |
| `bloom` | on | Bloom |
| `filmgrain` | 1 | Film grain strength |
| `brightness` | 0 | Square-root brightening after the posterize |
| `darkerbackground` | off | Background colour 0.5 or 0.2 |
| run setting `ambientlight` | none | Global light |
| character type | — | Type 1: 800 posterize levels, night vision 0.2 |
| layer 0 start | — | Fades in over about 7.5 s |
| body state | healthy | Pain, blood loss, stamina, cold, heat, hunger, thirst, insanity, dirt, stimulants and fog all change the full-screen passes |

## Comparing a render with a screenshot

- Take screenshots with `ScreenCapture.CaptureScreenshot` (the frame buffer without the window frame) and record `Camera.main.transform.position`. At 1920 × 1080, scale the screenshot down by 3 to get the game's 8 px per unit image and render the same 80 × 45 unit view.
- Record the settings above and the full-screen pass parameters with each set of screenshots; compare dark areas with the posterize levels in mind.
- Compare area means rather than single pixels: film grain adds strong per-pixel noise. Turning off the full-screen passes and film grain at runtime (renderer features `SetActive(false)`, `FilmGrain.active = false` on `volume.profile`, not `sharedProfile`) gives clean images for calibration; turn them back on afterwards.
- A screenshot taken after the character moved away from where it stood at export time has the character's own light (`EyeLight`, intensity 1, radius 26) in a different place; move the character's lights to the screenshot position before comparing.
- Results on 2026-11-29 (layer 0, clean screenshot, same export): lighting and grading within 6 % (median linear luminance ratio 0.94, log deviation 0.056); bloom adds 0.00132 on average in the game and 0.00127 in the renderer (spatial correlation 0.88); the full-screen passes darken by 0.00286 and 0.00268.
- Layer 9 (`WWMRProfile`) has a vignette (intensity 0.336, blue, rounded) and chromatic aberration. They are screen effects: on 2026-11-29 the game / render luminance ratio was 0.94–0.99 at the screen centre and about 0.6 at the edges. Compare layer 9 at the screen centre. The `WWMRLight` cookie matched the game with the light at camera × 0.74 at its native size.
- The `fullbright` console command does not turn lighting off: `WorldGeneration.UpdateAmbientLight` sets the global light intensity to 0.7, and point lights still add. Compare a fullbright screenshot with a lit render whose ambient light is raised by 0.7, not with an unlit render (that one is about 1.5 times brighter).
- Screenshots and exports must come from the same generated layer; going back to a layer with `skiplayer` generates a new one.
- The blue heart belongs to layer 9. In normal play the standing character comes within 10 units of it, and the cutscene (`BlueHeart.Cutscene`) destroys it after about 5 s and embeds it in the character, who then has a special look. The heart sits under `DOSPAWN`, which survives layer regeneration, so a run that skips layers still has it on layer 10 and later. Fix this when exporting, not when rendering: export layer 9, then let the character stand next to the heart until the cutscene ends, `heal`, and change layers; or destroy `BlueHeart.main.gameObject` before exporting a later layer (the character then lacks the embedded look). In an endless run the cutscene resets the world to layer 0.
