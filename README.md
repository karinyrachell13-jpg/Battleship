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

## NativeAOT (macOS arm64)

```
dotnet publish src/Battleship.App -c Release -r osx-arm64 -p:PublishAot=true -o out/aot
cd out/aot && ln -sf libSDL3.0.dylib libSDL3.dylib
```

Notes: the AOT build runs at 60 fps (verified). If the binary is copied around and gets killed
(exit 137), the `com.apple.provenance` attribute is the cause: copy with `cat src > dst`,
then `codesign -f -s - dst`. AOT warnings remain for SharpGLTF (JSON reflection) and Silk.NET
native-path resolution; these are the main blockers for the Android/iOS ports.

## Balance simulation

`dotnet run --project tests/Battleship.Sim -c Release -- 100 1` plays the 3-wave campaign headless with a bot
(args: games, skill 0..1) and prints per-wave deaths, clear time and damage by source. Current tuning:
skill 1 wins ~43%, skill 0.4 wins ~11% (the bot does not use the aircraft).

## Campaign, armoury and treasures

- 20 levels; level N has N+1 waves. Money is earned per kill (+ chests, + victory bonus) and spent in ARMAMENTO.
- 3 x 20 munitions (torpedoes, missiles, aircraft payloads): the same Tripo models, a different shader look per tier (`ShipPbr`, instance code = kind*20 + style).
- Treasures scattered per wave: repair (flagship + fleet), anti-missile shield (absorbs the next missile), armour (-30% damage for 25 s).
- Debug env: `BATTLESHIP_LEVEL`, `BATTLESHIP_MONEY`, `BATTLESHIP_TIER=0..19` (preview a tier), `BATTLESHIP_LINEUP=0|1|2` (shows the 20 looks), `BATTLESHIP_MENU=levels|armory`.
- Progression balance: `dotnet run --project tests/Battleship.Sim -c Release -- 30 1 0`.

## Misil intercontinental (ICBM)

- Se desbloquea con 5 autorizaciones de misil (cajas rojas del mapa) o 10 enemigos destruidos con misiles normales (`World.AuthNeeded`, `World.KillsNeeded`).
- Boton "ICBM" del HUD o tecla `I`: lanza siempre (modo prueba).
- Cinematica de ~21 s (`Battleship.Game/Icbm.cs`): orbita, satelite, lanzamiento en frio, ignicion, reentrada, picado y hongo nuclear. Inmune al dano hasta el impacto; el juego sigue corriendo.
- Pruebas sin pantalla: `BATTLESHIP_ICBM=0.3 BATTLESHIP_SNAP=2.3,9,20 BATTLESHIP_DEMO=1`.

## Copyright

© 2026 Kariny Rachell. All rights reserved.
