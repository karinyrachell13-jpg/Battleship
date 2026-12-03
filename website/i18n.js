// ES/EN for the promo site. The HTML is written in Spanish; English is applied from this table (keyed by the exact Spanish text).
// Language: saved choice (shared with the game under /play/), else the browser's language.
(() => {
  const EN = {
    "El juego": "The game", "La flota": "The fleet", "Armamento": "Armoury", "Rendimiento": "Performance", "Plataformas": "Platforms", "Tecnología": "Technology",
    "Jugar": "Play", "COMANDA TU FLOTA": "COMMAND YOUR FLEET", "JUGAR AHORA": "PLAY NOW", "Desciende": "Scroll down", "Secciones": "Sections", "Ultimates": "Ultimates", "60 fps": "60 fps",
    "Combate naval en tiempo real": "Real-time naval combat", "Estrategia y acción en": "Strategy and action on the", "alta mar": "high seas",
    "Un buque insignia, una flota y un mar que reacciona. Si tu insignia cae, pierdes.": "One flagship, one fleet and a sea that reacts. If your flagship falls, you lose.",
    "Una flota que responde": "A fleet that answers back",
    "Diriges el buque insignia mientras tu flota flanquea y los enemigos te cazan a ti. El humo, la espuma y las ondas dibujan lo que pasa.": "You steer the flagship while your fleet flanks and the enemy hunts you. Smoke, foam and ripples show what is happening.",
    "Cada disparo, un plano": "Every shot, a cinematic",
    "Torpedos, misiles y bombardeos cortan la acción con su propia cámara y su propio acabado visual. Nada se repite.": "Torpedoes, missiles and air strikes cut the action with their own camera and their own look. Nothing repeats.",
    "Desde la órbita": "From orbit",
    "Un satélite, un lanzamiento en frío y un misil intercontinental que cae en picado mientras el juego sigue corriendo.": "A satellite, a cold launch and an intercontinental missile diving in while the game keeps running.",
    "Armas": "Weapons", "Tres armas": "Three", "únicas": "unique weapons",
    "Cada una se juega distinto, tiene su recarga y su cámara. Elige cómo hundir al enemigo.": "Each plays differently, with its own reload and camera. Choose how to sink the enemy.",
    "Mar abierto con espuma": "Open sea with foam", "Torpedos": "Torpedoes",
    "Se deslizan bajo la superficie con cámara lateral y levantan una columna de agua al impactar. Recargan más despacio que la munición, pero golpean más fuerte.": "They glide beneath the surface with a side camera and throw up a column of water on impact. They reload slower than ammo but hit harder.",
    "Explosión de un misil sobre el mar": "Missile explosion over the sea", "Misiles": "Missiles",
    "Guiados, con cámara de persecución que sigue el vuelo hasta el blanco. Fijas el objetivo, disparas y ves cómo llega.": "Guided, with a chase camera that follows the flight to the target. Lock on, fire and watch it arrive.",
    "Combate con escudo y explosión": "Combat with shield and explosion", "Aviones": "Aircraft",
    "Despegan de tu cubierta y los pilotas tú durante 30 segundos, con bombas, ametralladora y misiles. Luego regresan.": "They take off from your deck and you pilot them for 30 seconds, with bombs, machine gun and missiles. Then they return.",
    "Cuando todo": "When everything", "cambia": "changes",
    "Cada habilidad canaliza su poder en un corte de cámara: núcleo emisivo, estela, onda de choque, distorsión, aberración cromática y halftone, apilados en capas de shaders.": "Each ability channels its power into a camera cut: emissive core, trail, shockwave, distortion, chromatic aberration and halftone, stacked as shader layers.",
    "capas de ultimate": "ultimate layers", "shaders por habilidad": "shaders per ability", "misil intercontinental": "intercontinental missile",
    "Armamento y tesoros": "Armoury and treasure", "Forja tu": "Forge your", "arsenal": "arsenal",
    "Gana dinero por cada baja y cada cofre, y gástalo en el armamento. Por el mapa aparecen tesoros: reparación para la flota, escudo antimisil y armadura que reduce el daño un 30 % durante 25 segundos.": "Earn money for every kill and every chest, and spend it on weapons. Treasures appear on the map: fleet repair, an anti-missile shield and armour that cuts damage by 30% for 25 seconds.",
    "niveles": "levels", "armamentos": "weapons", "tesoros": "treasures",
    "Capturas": "Screenshots", "Capturas del": "Screenshots from the", "juego": "game",
    "Todo lo que ves está capturado del propio juego en ejecución, a 60 fps.": "Everything you see is captured from the running game, at 60 fps.",
    "Explosión sobre el mar durante una oleada": "Explosion over the sea during a wave", "Impacto": "Impact", "Nivel 8 · Oleada 1": "Level 8 · Wave 1",
    "Buques enemigos marcados con anillos rojos": "Enemy ships marked with red rings", "Enemigos": "Enemies", "Blancos fijados": "Targets locked",
    "Agua del mar con ondas y espuma": "Sea water with ripples and foam", "Mar": "Sea", "Olas y espuma": "Waves and foam",
    "Pantalla de oleada superada": "Wave cleared screen", "Oleada superada": "Wave cleared", "Corte de cámara": "Camera cut",
    "Satélite en órbita antes del lanzamiento": "Satellite in orbit before launch", "Órbita": "Orbit", "Misil intercontinental": "Intercontinental missile",
    "Selector de niveles": "Level select", "Campaña": "Campaign", "20 niveles": "20 levels", "Escudo": "Shield", "Antimisil": "Anti-missile",
    "Hecho para": "Built for", "CUADROS POR SEGUNDO": "FRAMES PER SECOND", "Tiempo de cuadro de esta página · meta: 16,7 ms": "Frame time of this page · target: 16.7 ms",
    "Para 60 fps estables": "For a steady 60 fps", "Mínimo": "Minimum", "Recomendado": "Recommended",
    "Móvil": "Mobile", "iPhone 12 o equivalente · 4 GB de RAM": "iPhone 12 or equivalent · 4 GB RAM", "iPhone 13 en adelante, gama alta Android con Vulkan": "iPhone 13 or newer, high-end Android with Vulkan",
    "Escritorio": "Desktop", "GPU integrada con Vulkan 1.1 o Metal (M1)": "Integrated GPU with Vulkan 1.1 or Metal (M1)", "GPU dedicada · 120 fps en Apple Silicon": "Dedicated GPU · 120 fps on Apple Silicon",
    "Gráficos": "Graphics", "Vulkan 1.1 · MoltenVK en macOS e iOS": "Vulkan 1.1 · MoltenVK on macOS and iOS", "Vulkan 1.3 · WebGPU en el navegador": "Vulkan 1.3 · WebGPU in the browser",
    "Memoria": "Memory", "4 GB": "4 GB", "8 GB": "8 GB", "Calidad": "Quality", "Resolución dinámica automática": "Automatic dynamic resolution", "Resolución nativa · calidad Alta": "Native resolution · High quality",
    "En móvil el juego ajusta la resolución de render al vuelo para sostener los 60 fps, también durante el misil intercontinental.": "On mobile the game adjusts its render resolution on the fly to hold 60 fps, even during the intercontinental missile.",
    "Un código,": "One codebase,", "seis": "six", "pantallas": "screens",
    "El mismo motor y los mismos shaders en todas partes. Elige dónde te toca zarpar.": "The same engine and the same shaders everywhere. Choose where you set sail.",
    "DISPONIBLE": "AVAILABLE", "Logo de Linux": "Linux logo", "Logo de macOS": "macOS logo", "Logo de Windows": "Windows logo", "Logo de Android": "Android logo", "Logo de iOS": "iOS logo", "Logo de WebGPU": "WebGPU logo",
    "Cada píxel, escrito en": "Every pixel, written in", "Shaders con": "Shaders with",
    "Ningún archivo GLSL ni HLSL escrito a mano. Todos los shaders del juego se escriben como clases de C#, se verifican con el compilador y salen como SPIR-V listo para la GPU.": "No hand-written GLSL or HLSL files. Every shader in the game is a C# class, checked by the compiler and emitted as SPIR-V ready for the GPU.",
    "SHADERS EN TOTAL": "SHADERS IN TOTAL", "Ejemplo · Yotsuba Shader": "Example · Yotsuba Shader",
    "Ventanas y entrada": "Windowing and input", "Logo de SDL": "SDL logo", "Ventana, multitáctil y audio en todas las plataformas.": "Window, multitouch and audio on every platform.",
    "Escritorio y móvil": "Desktop and mobile", "Logo de Vulkan": "Vulkan logo", "Con MoltenVK en macOS e iOS.": "With MoltenVK on macOS and iOS.",
    "Navegador": "Browser", "El mismo juego dentro de la pestaña.": "The same game inside the tab.", "Lenguaje": "Language", "Logo de .NET": ".NET logo",
    "AOT completo en iOS; un solo código base.": "Full AOT on iOS; a single codebase.",
    "Zarpa cuando quieras": "Set sail whenever you like", "Conviértete en": "Become an", "almirante": "admiral", "CONOCE LA FLOTA": "MEET THE FLEET",
    "Combate naval en tiempo real para móvil y escritorio.": "Real-time naval combat for mobile and desktop.", "Shaders con Yotsuba Shader": "Shaders with Yotsuba Shader",
    "Visión general": "Overview", "Requisitos": "Requirements", "Hecho con C# · Yotsuba Shader · SDL3 · Vulkan": "Made with C# · Yotsuba Shader · SDL3 · Vulkan",
    "Hecho con": "Made with",
    "// El mar se evalúa por índice: cada hilo, un píxel.": "// The sea is evaluated per index: one thread, one pixel.", "// altura + normal": "// height + normal",
  };
  const META = { title: ["BATTLESHIP — Comanda tu flota", "BATTLESHIP — Command your fleet"],
    desc: ["Combate naval en tiempo real para móvil y escritorio. 77 shaders escritos en C# con Yotsuba Shader, a 60 fps.", "Real-time naval combat for mobile and desktop. 77 shaders written in C# with Yotsuba Shader, at 60 fps."] };
  const saved = (() => { try { return localStorage.getItem('bs-lang'); } catch { return null; } })();
  const q = new URLSearchParams(location.search).get('lang');
  let lang = ((q || saved || navigator.language || 'en').slice(0, 2).toLowerCase() === 'es') ? 'es' : 'en';
  const orig = new Map(), origAttr = new Map();
  const skip = new Set(['SCRIPT', 'STYLE', 'PRE']);
  function apply() {
    const w = document.createTreeWalker(document.body, NodeFilter.SHOW_TEXT);
    for (let n; (n = w.nextNode());) {
      if (skip.has(n.parentNode.nodeName) && !n.parentNode.classList?.contains('c')) continue;
      if (!orig.has(n)) { const t = n.nodeValue.trim(); if (!t || !(t.replace(/\s+/g, ' ') in EN)) continue; orig.set(n, n.nodeValue); }
      const o = orig.get(n); if (o === undefined) continue;
      n.nodeValue = lang === 'en' ? o.replace(o.trim(), EN[o.trim().replace(/\s+/g, ' ')]) : o;
    }
    for (const el of document.querySelectorAll('[alt],[aria-label]'))
      for (const a of ['alt', 'aria-label']) {
        const v = el.getAttribute(a); if (v === null) continue;
        const key = origAttr.get(el)?.[a] ?? v; if (!(key in EN)) continue;
        (origAttr.get(el) ?? origAttr.set(el, {}).get(el))[a] = key;
        el.setAttribute(a, lang === 'en' ? EN[key] : key);
      }
    document.documentElement.lang = lang;
    document.title = META.title[lang === 'es' ? 0 : 1];
    document.querySelector('meta[name=description]')?.setAttribute('content', META.desc[lang === 'es' ? 0 : 1]);
    const b = document.getElementById('lang'); if (b) { b.textContent = lang === 'es' ? 'EN' : 'ES'; b.setAttribute('aria-label', lang === 'es' ? 'Switch to English' : 'Cambiar a español'); b.title = b.getAttribute('aria-label'); }
  }
  document.addEventListener('DOMContentLoaded', () => {
    apply();
    document.getElementById('lang')?.addEventListener('click', () => { lang = lang === 'es' ? 'en' : 'es'; try { localStorage.setItem('bs-lang', lang); } catch {} apply(); });
  });
})();
