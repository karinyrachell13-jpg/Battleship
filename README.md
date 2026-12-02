# Battleship

Real-time naval battle game, mobile-first (macOS desktop build first, touch controls emulated with the mouse).
C# / .NET 10, SDL3 (window, input, audio), Vulkan through Silk.NET (MoltenVK on macOS), shaders written in C# with Yotsuba Shader and compiled to SPIR-V.

## Run
```bash
DYLD_FALLBACK_LIBRARY_PATH=/usr/local/lib:/usr/lib dotnet run --project src/Battleship.App
```
Keyboard: WASD move, J cannon, K torpedo, L missile, U aircraft, Esc pause. Pilot mode: J bomb, K gun, L missile, U return.

Useful environment variables: `BATTLESHIP_QUALITY=High|Medium|Low`, `BATTLESHIP_PERF=1` (fps log), `BATTLESHIP_DEMO=1|2|3`, `BATTLESHIP_MENU=pause|settings`.

## Layout
- `src/Battleship.Shaders` Yotsuba shaders (ocean, ships, HUD, bloom, 30 ultimate layers, 10 sprite shaders)
- `src/Battleship.Render` Vulkan renderer, GLB loader, particles, bloom
- `src/Battleship.Game` simulation, AI, waves, HUD, menus, bitmap font
- `src/Battleship.Platform` SDL3 window/input
- `src/Battleship.App` entry point, audio synthesis

## Assets
Models come from Tripo (full HD, no retopology). They are git-ignored because each is ~150 MB; keep them in `assets/models/*.glb`.
Mobile tiers (Media/Baja) use reduced copies: run `scripts/make-mobile-models.sh`. Particle sprites are Kenney (CC0), see `assets/fx/KENNEY_LICENSE.txt`.
