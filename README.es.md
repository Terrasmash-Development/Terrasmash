# Terrasmash — el motor de Super Smash Bros. Melee dentro de Terraria

**Terrasmash** (nombre del mod en tModLoader: *Melee Terraria*) es un mod no oficial y gratuito para tModLoader que
ejecuta el motor decompilado de *Super Smash Bros. Melee* dentro de Terraria. Juegas con un luchador real de Melee —
su física, ataques, hitboxes, knockback y porcentaje originales — y peleas contra los enemigos y jefes de Terraria, o
contra tus amigos, en tu mundo de Terraria.

> 🇬🇧 [Read in English](README.md)

---

> [!IMPORTANT]
> ## Necesitas tu propia copia legítima del juego
> Para jugar necesitas **tu propia copia legítima de *Super Smash Bros. Melee*** para Nintendo GameCube
> (**NTSC-U, versión 1.02**) y **hacer tú mismo el volcado del disco** con hardware de tu propiedad.
>
> - Este proyecto **no incluye, no comparte ni enlaza** imágenes de disco, ROMs, ISOs ni archivos del juego, y nunca lo hará.
> - **No los pidas** en issues, discusiones ni chats, y no publiques enlaces a ellos. Esas publicaciones se borrarán.
> - No se da soporte a quien use una copia que no posee legítimamente. No apoyamos la piratería.
>
> También necesitas *Terraria* y *tModLoader* (Steam).

> [!WARNING]
> ## Juega en un mundo aparte, no en tu mundo principal
> **Te recomendamos encarecidamente jugar Terrasmash en un mundo nuevo o copiado, o en un mapa personalizado hecho para
> ello — nunca en el mundo donde tienes tu progreso real.** El modo Terrasmash no toca el reloj del mundo. Stock, Time,
> Stamina y Boss Rush, una vez colocada el ancla de arena, pueden construir y quitar arenas, mover tu punto de aparición,
> pausar el reloj, eliminar enemigos hostiles dentro de la arena y, en Boss Rush, invocar jefes. Los bloques de la arena
> se restauran al terminar la pelea, con *Save & Exit* o en la siguiente carga tras un cierre inesperado — pero un corte de
> luz durante el guardado, o banderas propias de otro mod, pueden dejar cambios.
> Mira [¿Por qué un mundo aparte?](#por-qué-un-mundo-aparte). **Haz copias de seguridad de tus mundos.**

---

## Estado

**Beta de acceso anticipado** (versión del mod 0.1.0, *beta v2.2*). Una sesión de Terraria en un PC, con hasta cuatro
jugadores locales, cada uno con su mando. Habrá errores. El juego en línea todavía no funciona.

## Errores conocidos

- **La animación de Bowser al correr** está bugeada.
- **La ropa y el pelo con físicas** a veces se mueven de forma errática.
- **Nana** (la compañera de los Ice Climbers) desaparece en el modo Terrasmash si sale de la pantalla.

## Cómo funciona

- El código de Melee (de la decompilación de la comunidad, compilado con [melee-pc](https://github.com/999sian/melee-pc))
  corre como una biblioteca nativa, `melee_core.dll`, que el mod carga. Cada tick de Terraria ejecuta un frame de Melee
  (los dos juegos van a 60 fps).
- Tu personaje de Terraria se convierte en un luchador de Melee (los **26** luchadores de Melee), dibujado con su modelo 3D
  y con las reglas de Melee: porcentaje, knockback, hitstun, escudos, agarres, recuperación, vidas o stamina.
- Tus ataques golpean a los enemigos y jefes de Terraria mediante un **puente de golpes**; sus ataques dañan a tu luchador.
- El motor y todos los datos del juego salen de **tu propio disco**, en tu propio PC: el mod nunca contiene código,
  modelos, sonidos ni música de Nintendo. Tú compilas `melee_core.dll` (ver [Instalación](#instalación)).
- Al entrar a un mundo (un jugador) se abre el menú de modos de Melee: eliges modo y reglas, y después tu luchador.

> [!IMPORTANT]
> **ATENCIÓN — el cursor del ratón:** mientras juegas como luchador de Melee, el motor de Melee se queda con el cursor.
> Pulsa **F8** (*Melee UI cursor*, reasignable en los Controles de Terraria) para recuperar el cursor en menús, inventario
> o mapa, y vuelve a pulsarla para devolverle el control a tu luchador.

> [!TIP]
> **Recomendado para el modo Terrasmash:** usa un mod de trucos como *Cheat Sheet* o *HERO's Mod* para hacer aparecer
> enemigos y jefes donde quieras pelear.

## Modos de juego

| Modo | Dónde | Reglas |
|---|---|---|
| **Terrasmash** | Tu mundo abierto de Terraria | Una batalla sin fin en tu mundo. 150 HP, sin vidas, sin límite de tiempo, sin final: si un luchador cae, vuelve 3 segundos después junto al jugador en pie más cercano, o cerca del punto de aparición del mundo si no queda ninguno (nunca la pantalla de muerte de Terraria). Con dos o más jugadores, salir de la vista compartida de la cámara también puede causar KO (activado por defecto). Opcional: KO por porcentaje y *Cheats* (saltos aéreos infinitos, inmunidad frente a Terraria). |
| **Melee — Stock** | Arena (ancla) | Smash clásico: *N* vidas (4 por defecto), KO al salir por las blast zones. |
| **Melee — Time** | Arena (ancla) | Consigue KO hasta que acabe el reloj (2 minutos por defecto). También valen las vidas de Stock (4 por defecto): quien las pierde todas queda fuera. |
| **Special Melee — Stamina** | Arena (ancla) | 150 HP, una vida: termina cuando queda un solo luchador. |
| **Special Melee — Boss Rush** | Arena (ancla) | Los jefes que elijas, de King Slime al Moon Lord, más jefes de mods (no están el Muro de Carne ni los jefes de evento). Reglas Stock o Stamina, 1–9 vidas (3 por defecto; por defecto se recuperan todas tras cada jefe), rondas con *Ready… GO!*, canciones de Smash a elegir y pantalla de resultados al final. |

- **Escenarios:** la selección de escenario (en todos los modos menos Terrasmash) ofrece **Big Battlefield** (el diseño de 8
  jugadores de Smash Ultimate: plataforma más larga y seis plataformas atravesables; el mod sigue siendo de cuatro
  jugadores), **Destino Final (Final Destination)**, construido en cielo vacío, o **el terreno bajo tus pies**. Acerca o
  aleja el mapa con el stick derecho, muévete bloque a bloque con la cruceta y elige la **hora del día** (día / noche) con
  la **X** de Xbox. Con teclado y ratón: flechas o WASD para moverte, la rueda o Re Pág / Av Pág para el zoom, **V** para la
  hora del día, **F** para cambiar entre los dos escenarios y el terreno (con mando, el botón que indica la pantalla), X / Espacio / Enter o un clic para confirmar y Z / Retroceso para volver. Mientras hay una pelea con un jefe, un aviso rojo parpadeante sobre el mapa lo indica y no se puede
  colocar escenario hasta que termine. El fast anchor nunca construye escenario (ver abajo).
- **CPUs:** en Stock, Time y Stamina los CPU usan **la IA original de Melee**, con una **barra de nivel (1–9)** en la
  selección de personajes, igual que en Melee. Terrasmash y Boss Rush no tienen jugadores CPU de
  fábrica (mira el punto siguiente y *3. Experimental* en las opciones).
- **Juega con tu propio Terrariano (experimental):** P1 puede elegir al Terrariano en la selección de personajes y
  conservar su personaje real, con sus armas y su armadura. Para pelear con él contra los luchadores de Melee, pulsa **X**
  (o haz clic) en el aviso *PvP OFF* (en Terrasmash, **X** otra vez lo apaga), o activa *3. Experimental → PvP with the Terrarian*. Entonces tus armas golpean a
  los luchadores, y sus ataques, agarres y lanzamientos te golpean a ti, en **Terrasmash** y **Stock**, contra personas en
  la misma PC o CPU (nivel 1–9). Los reflectores (Fox, Falco, Zelda) te devuelven tus disparos, y Ness y Mr. Game & Watch los absorben (no todos: los explosivos y las invocaciones no se reflejan ni se absorben, los teledirigidos no se reflejan y los de mods solo se absorben si son mágicos). Estas CPU usan una IA más simple hecha para el mod, no la de Melee. Tras un golpe tuyo el
  luchador parpadea y los ataques de Terraria no le hacen nada durante 2 segundos, la misma regla que con los enemigos;
  personas y CPU también pueden cubrirse con su escudo. Mientras un luchador te agarra solo puedes forcejear pulsando
  saltar varias veces. Viene apagado y solo
  funciona en mundos de un jugador. Al acabar una partida de Stock recuperas la vida, el maná y el lugar que tenías; la
  munición y los consumibles que uses se gastan.
- **Equipos:** el modo por equipos está disponible en todos los modos. Boss Rush se abre con todos en el mismo equipo, contra los jefes.
- **Resultados:** Stock, Time, Stamina y Boss Rush terminan con *GAME!* / *TIME!*, pose de victoria y los paneles de
  resultados de Melee. Terrasmash no termina nunca.
- **Custom Rules:** vidas, límite de tiempo, fuego amigo y más.

## El ancla de arena (G / Select / Insert)

| Botón | Qué hace |
|---|---|
| **Insert** (teclado, reasignable: *Fast anchor*) | En el modo Terrasmash, pone o quita el ancla de arena al instante (**fast anchor**). |
| **Mantener Select** medio segundo (mando) | En el modo Terrasmash, pone o quita el ancla de arena al instante (fast anchor). |
| **Tocar Select** o pulsar **G** | Hace lo que diga *Main menu button behavior* (abajo); por defecto, abre el menú de pausa de Terrasmash. |

- **Fast anchor** (solo en el modo Terrasmash): empieza al instante una pelea Stock **justo donde está parado tu personaje**, junto con los demás
  participantes: las blast zones, los límites de cámara y los puntos de reaparición de Destino Final se centran en ese
  lugar y los demás luchadores aparecen en sus puntos de salida. No se construyen bloques.
- **Main menu button behavior** (*Opciones → 1. General – Controls*): **Pause menu** (por defecto): G / Select pausan el
  juego y abren el menú de pausa de Terrasmash (*Main screen*, *Back to character selection*, *Fast anchor*, *Start boss
  fight here*, *Melee settings*, *Cheats*, *Save and exit*; *Fast anchor* y *Cheats* solo en el modo Terrasmash). **Main
  menu**: G / Select preguntan *"Are you sure you want to go back to main menu?"*; **Yes** abre el menú principal de
  Terrasmash (Terrasmash, Melee, Special Melee, Custom Rules, Controllers), donde eliges otra vez el modo. **Fast anchor**:
  G / Select ponen o quitan el ancla al instante, igual que Insert (solo en el modo Terrasmash).
- Sin mando conectado y con *Enable keyboard controls for Melee fighter* desactivado, un aviso en pantalla te dice cómo
  controlar a tu luchador.
- Volver a poner el ancla la quita. Al quitar una arena, cada bloque se restaura exactamente como estaba y se recupera tu
  punto de aparición. Las arenas también se quitan antes de guardar el mundo con *Save & Exit*.
- *Go back to Terrasmash Main Menu*, en la ventana de ajustes de Terraria dentro de la partida, abre ese menú sin preguntar.

## Asistencia de puntería

Los personajes que lanzan proyectiles (la bola de fuego de Mario, los láseres de Fox y Falco, las flechas y el bumerán de
Link, los misiles y el disparo cargado de Samus, los rayos de Pikachu, el PK Fire de Ness, las agujas de Sheik, los nabos
de Peach, las copias de Kirby y más) pueden disparar **hacia un objetivo marcado**.

| Mando (cruceta) | Teclado | Acción |
|---|---|---|
| **Abajo** (pulsar) | **O** | Encender Auto Aim (marca el mejor enemigo en pantalla) / apagarlo |
| **Izquierda / Derecha** | **U / P** | Pasar la marca al siguiente enemigo a la izquierda / derecha |
| **Abajo** (mantener 1 s) | **O** (mantener 1 s, jugador de teclado) | Activar/desactivar el **Auto Aim Assist Mode** de ese jugador |

- **Auto Aim empieza apagado en cada mundo nuevo:** pulsa Abajo en la cruceta (u O) para encenderlo. Tus proyectiles salen
  hacia el enemigo marcado al lanzarse, y puedes mover la marca con Izquierda / Derecha de la cruceta (U / P en el teclado).
- **Auto Aim Assist Mode — activado por defecto:** mientras Auto Aim está encendido, mantiene un enemigo marcado por sí
  solo y pasa a otro cuando el marcado muere o sale de la pantalla. Mantén Abajo un segundo para apagar o encender este
  modo (por jugador; se guarda con tu personaje). El modo nunca cambia solo.
- *Turn toward target when firing* (activado por defecto) hace que tu luchador mire al objetivo al lanzar un especial,
  solo mientras el Auto Aim Assist Mode de ese jugador está activado. Ocultar la marca no desactiva la puntería.
  Opciones: *1. General – Aim*.

## Controles

**Mando (recomendado, hasta 4):** stick izquierdo para moverse, stick derecho = C-stick, LT/RT escudo (L/R), Start pausa,
Select = menú de pausa / ancla de arena (ver arriba). La distribución por defecto es estilo Nintendo/Switch: **B** de Xbox
= A (ataque), **A** de Xbox = B (especial), **X/Y** salto, **LB/RB** agarre (Z). Cambia entre las distribuciones Nintendo y
Xbox en *Opciones → 1. General – Controls*; las indicaciones de botones de los menús siguen la que elijas.

Abre **Controllers** en el menú de modos de Melee y pulsa **A** (o **LB + RB**) en cada mando para ocupar un jugador. Si un
mando no hace nada, haz clic con el ratón en **Configure controllers**, elígelo y sigue los pasos.

| Mando | Cómo conectarlo | Qué esperar |
|---|---|---|
| Xbox 360 / One / Series y mandos de PC con modo "X" (XInput) | USB, receptor inalámbrico o Bluetooth | Funciona sin configurar |
| PlayStation 4 / 5 | USB o Bluetooth; también con Steam Input | Funciona sin configurar |
| Switch Pro Controller | USB o Bluetooth; también con Steam Input | Funciona sin configurar; conserva las letras de Nintendo |
| GameCube con el adaptador oficial de Nintendo | Necesita el controlador WinUSB (se instala con Zadig, igual que para Dolphin). Cierra Dolphin antes; mientras Terraria esté abierto con el mod, Dolphin no puede usar el adaptador | Cuatro puertos. El juego no instala el controlador; avisa si falta |
| GameCube con adaptador Mayflash | Pon el interruptor del adaptador en **PC** | Pulsa un botón del mando para que aparezca su puerto |
| Otros mandos USB (8BitDo, GameSir, genéricos, retro) | USB o el inalámbrico del fabricante | Muchos funcionan al momento. Si no, usa **Configure controllers** (hace falta ratón). Queda guardado |

Se comprobaron con mandos simulados y, dentro del juego, solo con uno virtual de Xbox 360. Si el tuyo no funciona, avisa con el
modelo exacto.

**Teclado:** el teclado **no** mueve a tu luchador a menos que actives *Enable keyboard controls for Melee fighter*
(*1. General – Controls*, desactivado por defecto; ver [Opciones](#opciones)). Al activarlo te mueves con las teclas de
movimiento de Terraria (W A S D por defecto). Las demás teclas (menús, ancla, puntería, selección de luchador) funcionan
siempre: en los menús, flechas o WASD mueven, X / Espacio / Enter confirman y Z / Retroceso vuelve. Asignaciones por defecto, todas reasignables en los Controles de Terraria:

| Acción | Tecla | Acción | Tecla |
|---|---|---|---|
| Ataque (A) | X | C-stick arriba / abajo / izq. / der. | I / K / J / L |
| Especial (B) | Z | Abrir selección de luchador | Y |
| Salto | Espacio | Menú de pausa / ancla de arena | G |
| Escudo | Ctrl izq. | Fast anchor | Insert |
| Agarre | Tab | Puntería: marcar / izq. / der. | O / U / P |
| Tilt (medio stick) | Shift izq. | Cursor de la interfaz de Melee | F8 |
| | | Boss Rush: siguiente ronda | N |

El chat se queda en silencio mientras juegas: solo se escriben errores y problemas.

## Opciones

Se abren en **Settings → Mod Configuration → Melee Terraria** de Terraria, o en **Melee settings** del menú de pausa de
Terrasmash.

*1. General:* Aim · Camera · Character Select Screen · **Cheats** (solo en el modo Terrasmash: saltos aéreos infinitos, inmunidad, furia de jefes, sin botín de enemigos) · **Controls** (distribución del
mando, comportamiento del botón de menú principal, controles de teclado del luchador) · Hit Bridge · **Volume** (un volumen
global para todas las canciones de Smash, 0.7 por defecto; las canciones de escenario se igualan al volumen de la del menú).
*2. Advanced:* Assets (rutas a tus archivos) · Damage Modes · Engine Config · Hit Bridge · Match End · Melee HUD (se puede
ocultar) · Melee Sound · Terrasmash.
*3. Experimental:* CPU y enemigos atacándose entre sí, que los enemigos apunten a los demás luchadores, PvP con el Terrariano.

## ¿Por qué un mundo aparte?

Mientras sus modos están activos, el mod cambia el mundo de verdad:

- **Las arenas son bloques reales.** Destino Final / Big Battlefield se construyen en cielo vacío; Boss Rush añade un suelo
  largo para los jefes terrestres. Se quitan y cada bloque se restaura al terminar la pelea, con *Save & Exit*, o en la
  siguiente carga después de un cierre inesperado.
- **Tu punto de aparición** se guarda y se restaura; al quitar una arena puedes ser teletransportado a él.
- **Los modos de arena pausan el mundo:** el reloj se detiene, se frenan las apariciones de enemigos y las invasiones, se
  bloquean los objetos de jefes/eventos y se eliminan los enemigos hostiles dentro de la arena.
- **Boss Rush** invoca jefes, fuerza la medianoche y, en cada paso de su IA, muestra a los jefes vanilla su bioma de origen
  (algunos jefes de mods leen un bioma que el mod no puede simular, así que pueden enfurecerse o irse). El botín, los
  estandartes, el bestiario y las banderas de progreso (Hardmode, jefes derrotados…) se bloquean y se restauran — pero no
  todas las banderas propias de otros mods (por ejemplo, las de Calamity).
- La cámara puede cambiar tu resolución a 16:9 mientras juegas (tu ajuste se restaura al salir).

Un mundo nuevo, una copia de un mundo o un mapa personalizado es la forma segura de jugar.

## Requisitos

- Windows de 64 bits. *Terraria* + *tModLoader* (compilado para tModLoader 2026.08).
- **Tu propio disco legítimo de *Super Smash Bros. Melee* (NTSC-U 1.02, ID de juego GALE01)**, volcado por ti.
- El SDK de .NET 8 y Python: **Setup los descarga si tu PC no los tiene.** No hace falta que instales nada.
- Se recomienda un mando (también funciona con teclado).
- Opcional: [Boss Checklist](https://steamcommunity.com/sharedfiles/filedetails/?id=2669644269), para que en Boss Rush los
  jefes de mods sigan su orden de progreso. Otros mods de contenido (por ejemplo Calamity) funcionan en Boss Rush, pero
  algunos pueden comportarse raro.

## Instalación

1. Instala Terraria y tModLoader, y abre tModLoader una vez. Crea un **mundo nuevo** para Terrasmash.
2. Haz el volcado de **tu propio** disco de Melee (NTSC-U 1.02) con tu propio hardware, como ISO o GCM sin comprimir (`.rvz`, `.ciso` y otras imágenes comprimidas no sirven).
3. Descarga el ZIP de la última versión desde **Releases** en esta página (o clona el repositorio) y descomprímelo en una carpeta tuya de ruta corta. Cierra tModLoader y ejecuta **`Setup-Terrasmash.bat`** desde esa carpeta (abajo).
4. Vuelve a abrir tModLoader, activa **Melee Terraria** en su menú de Mods y entra a tu mundo de Terrasmash: se abre el menú de modos de Melee.

`melee_core.dll` **nunca** se distribuye en este proyecto, de ninguna forma: cada jugador compila la suya.

## Compílalo tú mismo

`Setup-Terrasmash.bat` prepara una copia privada en tu PC: el motor nativo, tu propio disco, las imágenes convertidas y el mod de tModLoader. No se descarga nada del juego, y este repositorio no trae una imagen de disco, audio del juego ni `melee_core.dll`.

Ejecútalo desde la carpeta que descomprimiste o clonaste, en un símbolo del sistema normal:

```
Setup-Terrasmash.bat
```

Pregunta dónde guardar lo generado y, si no pasas `-Iso`, dónde está la imagen de tu disco. Después lo hace todo: extrae el disco, compila la DLL nativa, convierte las imágenes, los modelos y el sonido, y crea el mod. Si la imagen que escribes en esa pregunta no sirve (no existe, está comprimida, no es NTSC-U 1.02 o no tiene el tamaño correcto), Setup dice por qué y la vuelve a pedir, hasta 5 veces más. Una ruta pasada con `-Iso`, o la que recuerda de una ejecución anterior, no se vuelve a pedir: Setup se detiene con el motivo y pasas la correcta con `-Iso`. Cuando ya haya funcionado una vez, también puedes repetir piezas sueltas: `Build-MeleeCore.bat` solo compila la DLL nativa, y `Build-Terrasmash.bat` solo empaqueta el mod.

### Requisitos

- Windows de 64 bits. No hacen falta permisos de administrador.
- Conexión a internet para la primera vez: se descargan el compilador, el código fuente del motor, `HSDRaw.dll` y, si no los tienes, Python y el SDK de .NET. Del juego no se descarga nada.
- Terraria y tModLoader desde Steam, en la línea 2026.08 (el mod se compila con `TML_2026_08`). El script encuentra la biblioteca de Steam por el registro y `libraryfolders.vdf`, también si está en otra unidad. No descarga tModLoader.
- El SDK de .NET 8 (versión 8 o más nueva). Compila el mod y los conversores. Si no lo tienes, Setup descarga la versión 8.0.428 de Microsoft (272 MB), comprueba su SHA-512 y extrae la parte que usa en `<datos>\toolchain\dotnet` (o en `%LOCALAPPDATA%\Terrasmash\work\dotnet` si la ruta de la carpeta de datos es muy larga). No se instala nada en Windows y no se toca el .NET que ya tengas. La carpeta `dotnet` de tModLoader y el "Runtime" de .NET no bastan: ejecutan programas, pero no pueden compilarlos. Las versiones 6 y 7 no sirven. Si solo tienes la 9 o la 10, .NET también descarga un paquete la primera vez.
- Python 3.8 o más nuevo, como `py -3` o `python`. Sirve para leer la imagen de tu disco. Si no lo tienes, Setup descarga la versión 3.12.7 de python.org (11 MB), comprueba su SHA-256 y la extrae en `<datos>\toolchain\python-setup`.
- Tu propio disco legítimo de *Super Smash Bros. Melee*, NTSC-U 1.02. La imagen tiene que ser una ISO o un GCM sin comprimir, con cabecera `GALE01`, byte de versión `0x02`, y un tamaño de 1.459.978.240 bytes. Las imágenes comprimidas (`.rvz`, `.ciso`, `.gcz`, `.wia`, `.wbfs`, `.nkit`) se rechazan. No hay enlace de descarga.
- `HSDRaw.dll` de [HSDLib](https://github.com/Ploaj/HSDLib) (Ploaj, MIT), para la pantalla de selección, el HUD, la selección de escenario, los resultados y los modelos. Si esa DLL no está ya disponible, Setup descarga el release `HSDRAW.zip` de upstream, comprueba su SHA256 y se queda solo con `HSDRaw.dll` y con `HSDRawViewer\Scripts\command_fighter.yml` y `command_controls.yml` (los descriptores de las poses). Pasa `-NoDownload` para omitir esa descarga. `-HsdRaw <ruta>` o `TERRASMASH_HSDRAW`, si apuntan a una DLL, se usan en su lugar y no se descarga nada. Si la descarga falla, pasa `-HsdRaw` o copia `HSDRaw.dll` a `<datos>\toolchain\HSDRaw.dll`. Sin los dos descriptores se convierten los letreros de resultados y se omiten las poses; Setup lo avisa (código de salida 3) y convierte las poses en la primera ejecución que encuentre los dos archivos.

### Carpeta de datos

La primera vez pregunta dónde poner la DLL, el disco extraído y los archivos convertidos. Enter deja la predeterminada: una carpeta `Terrasmash` dentro del directorio de guardado de tModLoader (`Documents\My Games\Terraria\tModLoader\Terrasmash`; "Documents" es tu carpeta Documentos real; si está dentro de OneDrive, Setup ofrece `C:\Terrasmash`, ver abajo). Escribe una ruta, o escribe `browse` (o `*`) para abrir la ventana de carpetas. Cancelar esa ventana pide la ruta por escrito; Enter en esa pregunta deja la predeterminada.

La elección queda en `Terrasmash.root.txt`, en ese mismo directorio de tModLoader (una línea, la ruta absoluta). Las veces siguientes se reutiliza. `-ChangeRoot` vuelve a preguntar. `-Root <ruta>` no pregunta (por ejemplo, desde otro script).

Se crean estas subcarpetas: `native` (la DLL), `files` (el disco extraído), `css`, `hud`, `models` (con `models\effects` dentro), `results`, `audio_us`, `sss`, `toolchain` y `build`. El mod las encuentra solo, así que deja vacías sus opciones de assets. Una ruta guardada en una de esas opciones gana sobre estas carpetas, así que si no ves las imágenes o los modelos, vacía esas opciones (o apunta cada una a su subcarpeta de arriba: la de los modelos a `models`, no a una carpeta dentro). Lo mismo vale para el motor: si escribiste la ruta de otra `melee_core.dll` en *Engine DLL path* (*2. Advanced - Assets*), el mod carga esa, no la que instala Setup.

La ruta de la carpeta tiene que ser ASCII normal (sin acentos ni letras fuera de A-Z) y de 150 caracteres como máximo, porque el motor la lee como texto plano y no puede abrir otra cosa; con un nombre de usuario de Windows que lleve acento, o cuando tu carpeta Documentos está dentro de OneDrive (se subirían varios GB de datos del juego) o en un recurso de red, la carpeta que se ofrece con Enter pasa a ser `C:\Terrasmash` y la confirmas (el pequeño puntero `Terrasmash.root.txt` se queda en la carpeta de tModLoader en cualquier caso, así que el mod sigue encontrando los datos); si este repositorio está clonado en `C:\Terrasmash`, la sugerencia es `C:\TerrasmashData`. El script rechaza además la carpeta `Mods` de tModLoader, cualquier ruta dentro de `ModSources` y cualquier carpeta dentro de este repositorio, comprueba que puede escribir, y se detiene antes de escribir nada si la unidad no tiene espacio libre suficiente (véase «Tiempo y disco»).

### Qué hacen los scripts

1. El paso del disco mira la cabecera (`GALE01`, byte de versión `0x02`). No compara una lista de hashes. Extrae un árbol plano en `<datos>\files` con `source\tools\extract_iso.py`, incluido `main.dol`.
2. `Build-MeleeCore.bat -Root <datos>` construye `native\melee_core.dll`. Necesita `<datos>\files\main.dol` del paso 1 (unas tablas matemáticas se verifican contra tu propio ejecutable). Funciona en Windows normal: sin WSL, sin Git y sin compilador instalado; descarga su propio compilador fijado por versión y verificado por hash dentro de la carpeta de datos (o en `%LOCALAPPDATA%\Terrasmash\work` si la ruta de datos tiene espacios). Una DLL que ya existe solo se deja como está si se compiló con las mismas fuentes nativas y versiones fijadas que esta copia del repositorio (junto a ella queda un registro, `native\melee_core.build-id`); si no, se compila otra vez, reutilizando el compilador ya descargado.
3. Los conversores escriben CSS, HUD, selección de escenario, resultados, modelos y el sonido en inglés (`<datos>\audio_us\audio\us`) dentro de la carpeta de datos. Si `HSDRaw.dll` no está ya disponible (`-HsdRaw`, `TERRASMASH_HSDRAW` o `<datos>\toolchain\HSDRaw.dll`), este paso descarga el release de HSDLib por HTTPS y se queda solo con esa DLL y los dos scripts de poses. `-NoDownload` omite la descarga; si falla, el resto de setup sigue. Cada conversor se compila en `<datos>\build\converters`. Cada uno se omite si su salida ya está, corresponde a este mismo disco y la hizo este mismo código del conversor (un conversor que cambia en una actualización se ejecuta otra vez). Sin la marca del disco (por ejemplo con `-SkipDisc` sobre una carpeta que extrajiste tú) nada demuestra que la salida corresponda a esos archivos, así que los conversores se ejecutan siempre. `source\tools\GENERATE.md`, si existe, es la lista de generadores de tablas. Este script no inventa líneas de comando para herramientas que no están en el repositorio.
4. `Build-Terrasmash.bat` copia `source\` a `<datos>\build\MeleeTerraria` (ese nombre de carpeta es el nombre interno del mod) y empaqueta `MeleeTerraria.tmod` en la carpeta `Mods` de tModLoader, con el target `BuildMod` del propio tModLoader. Este paso necesita el SDK de .NET 8. Setup lo comprueba antes de empezar y lo descarga si falta. Cierra tModLoader antes, también si hay un servidor. El script no modifica `enabled.json`. Al terminar, abre tModLoader, entra en Mods y activa **Melee Terraria**.

Una segunda ejecución omite los pasos ya hechos. `-Rebuild` repite los cuatro.

### Actualizar

**Si ya tenías instalada una versión anterior:** después de descargar esta, cierra tModLoader y ejecuta una vez `Setup-Terrasmash.bat -Rebuild` (ejecuta `scripts\Setup-Terrasmash.ps1 -Rebuild`). Repite los cuatro pasos: vuelve a extraer tu disco, compila otra vez la DLL del motor (con el compilador ya descargado), convierte todo de nuevo y empaqueta el mod, así que tarda un rato. Necesita tu imagen del disco: si la moviste, añade `-Iso <imagen>`. Las versiones anteriores escribían los modelos en `models\mtbm`; si guardaste esa carpeta en las opciones de archivos del mod, vacía la opción.

Para pasar a una versión más nueva, descarga de nuevo el repositorio (o haz `git pull`) y vuelve a ejecutar `Setup-Terrasmash.bat`. Cierra tModLoader antes. Encuentra solo tu carpeta de datos (`Terrasmash.root.txt`) y no vuelve a preguntarla. Solo necesita la imagen del disco para volver a extraer el disco o el audio en inglés, y usa la ruta que recuerda si la imagen sigue ahí; si la moviste o la borraste, los archivos ya extraídos y el audio en inglés ya hecho con ese disco se conservan, y `-Iso <imagen>` solo hace falta para rehacerlos. Qué conserva y qué rehace:

- El disco extraído (`<datos>\files`) y los archivos descargados del compilador se conservan: los zips de `toolchain\downloads`, bajo `<datos>` o, si la ruta de datos tiene espacios, bajo `%LOCALAPPDATA%\Terrasmash\work`. La primera vez tras esta actualización el compilador se extrae otra vez desde la descarga guardada (no se descarga nada de nuevo).
- `melee_core.dll` se compila otra vez cuando las fuentes nativas, los scripts de compilación o sus versiones fijadas no son los de su compilación. Una `melee_core.dll` hecha por una versión anterior de estos scripts no tiene ese registro y se compila otra vez una vez. Esa compilación reutiliza el compilador, así que es más corta que la primera. Si no cambió nada nativo, la DLL se deja como está.
- El mod se empaqueta otra vez cuando su código (o tu versión de tModLoader) no es el de la que se empaquetó el `MeleeTerraria.tmod` instalado; el registro está en `<datos>\build\mod-fingerprint.txt`. No se usan las fechas de los archivos: un ZIP da a cada archivo la fecha de su commit.
- Cada conversor se ejecuta otra vez cuando cambió su propio código o cambió la imagen del disco; si no, se omite.
- `-Rebuild` repite los cuatro pasos desde el principio, DLL incluida. Reutiliza la ruta de la imagen del disco que recuerda mientras la imagen siga ahí.

**Las rutas guardadas por una versión anterior ganan sobre la carpeta de datos, también la de la DLL del motor.** Después de actualizar, abre Ajustes → Mod Configuration → Melee Terraria → *Assets*, vacía las rutas que no hayas puesto a propósito y reinicia tModLoader. Se conservan tu luchador, reglas, personajes y mundos.

### Desinstalar

1. Si el juego se cerró o falló durante un combate, abre antes ese mundo una vez **con el mod activado** y sal con *Save & Exit*. Así se quita la arena que haya quedado. Sin el mod, sus bloques se quedan como bloques sin cargar.
2. En tModLoader, entra en Mods, desactiva **Melee Terraria** y recarga. Después puedes borrar `Mods\MeleeTerraria.tmod`.
3. Tus personajes conservan su vida y sus objetos normales: el mod no añade objetos. tModLoader guarda las elecciones del mod (luchador, reglas) en los archivos de personaje y mundo, y vuelven si lo activas otra vez.
4. Limpieza opcional, Terraria no necesita nada de esto: la carpeta de datos (la ruta que dice `Terrasmash.root.txt`, varios GB, incluye archivos extraídos de tu disco), `Terrasmash.root.txt` y la carpeta `Terrasmash` de tu carpeta de guardado de tModLoader, `%LOCALAPPDATA%\Terrasmash` si existe, y `ModConfigs\MeleeTerraria_*.json` (tus ajustes).

### Tiempo y disco

No hay una duración medida en una máquina limpia. La primera compilación nativa es el paso largo. Leer el disco mueve unos 1,46 GB, y las imágenes y modelos convertidos suman más. Las veces siguientes omiten lo que ya está y tardan mucho menos.

Deja unos 8 GiB libres en la unidad de datos. Setup lo comprueba una sola vez, al empezar, antes de escribir nada, y `Build-MeleeCore.bat` usa el mismo número (8.589.934.592 bytes; la variable de entorno `TERRASMASH_MIN_FREE_BYTES` lo cambia). Lo que la carpeta de datos ya contiene cuenta, así que una actualización necesita mucho menos. Es un margen, no una medida en una máquina limpia: el disco extraído ocupa 1,46 GB, el compilador con sus descargas y su compilación unos 1,7 GB (medido), y las imágenes y modelos convertidos no están medidos. Si la ruta de datos tiene espacios, el compilador y la compilación viven en `%LOCALAPPDATA%\Terrasmash\work`; si eso está en otra unidad, necesita unos 3 GiB libres.

### Si algo falla

- **"Steam was not found", o no aparece tModLoader.** Instala tModLoader desde Steam y ábrelo una vez. El script busca `tModLoader.dll`, `dotnet\dotnet.exe` y `tMLMod.targets`.
- **tModLoader está en ejecución.** Cierra el juego y cualquier proceso `-server`, y vuelve a lanzar el script. No empaqueta el mod con el juego abierto.
- **La ventana espera una tecla al final.** Los tres `.bat` esperan después de un error y después de una ejecución sin argumentos (un doble clic), para que puedas leer el mensaje antes de que se cierre la ventana. Un script que los llame puede poner `TERRASMASH_NO_PAUSE=1` para que nunca esperen.
- **«The data folder path has characters outside plain ASCII».** El motor no puede abrir una carpeta con acentos en la ruta. Elige otra carpeta (el mensaje sugiere `C:\Terrasmash`) con `-Root <carpeta>` o `-ChangeRoot`.
- **El .tmod es de solo lectura.** El script no quita esa marca y no sobrescribe el archivo. Quítale la marca tú si de verdad quieres reemplazar el mod instalado.
- **La cabecera no es GALE01, o el byte de versión no es 0x02.** Esa imagen no es NTSC-U 1.02. El script no convierte una imagen comprimida; hace falta una ISO o un GCM sin comprimir de tu propio disco.
- **El tamaño no es 1.459.978.240 bytes.** Por defecto se detiene. Si estás seguro de que es tu volcado sin comprimir, repite con `-AllowOddSize`.
- **No se pudo descargar Python.** Revisa tu conexión a internet y vuelve a ejecutar setup, o instala tú Python 3.8 o más nuevo. Sin él no se puede leer tu disco, así que setup se detiene antes de extraer o compilar nada (código de salida 1). Si tu disco ya estaba extraído, setup sigue, pero se omiten el audio en inglés y algunos archivos generados.
- **La extracción queda corta.** Si `extract_iso.py` imprime `short`, un fichero salió más corto de lo que dice la cabecera. Setup no escribe la marca de extracción y se detiene. Revisa la imagen y vuelve a ejecutar.
- **No se pudo descargar el SDK de .NET 8.** Setup se detiene antes de empezar (código de salida 1). Revisa tu conexión a internet y vuelve a ejecutar setup, o instala tú el SDK. Con `-NoDownload` setup no lo descarga y dice qué instalar. No se detiene con `-SkipMod` ni cuando el mod ya creado está al día.
- **"Another installation is already running in this folder."** Solo una ventana de setup puede trabajar en una carpeta de datos. Espera a que la otra termine o ciérrala, y vuelve a ejecutar setup.
- **La carpeta de datos está en una carpeta de red (`\\servidor\recurso`).** No se acepta. Elige una carpeta en un disco local.
- **Falta HSDRaw.dll.** Setup la descarga solo (`-NoDownload` lo desactiva). Si la descarga falla o usaste `-NoDownload`, no se convierten las imágenes ni los modelos. El mod sí se puede crear si tienes el SDK (código de salida 3). Pasa `-HsdRaw <HSDRaw.dll>` o copia `HSDRaw.dll` a `<datos>\toolchain\HSDRaw.dll` y vuelve a ejecutar setup.
- **Falta Build-MeleeCore.bat.** Setup no puede construir la DLL. Eso no es un éxito.
- **El mod no queda activado.** `enabled.json` se deja a propósito como estaba. Activa **Melee Terraria** en el menú Mods. El nombre interno es `MeleeTerraria`.
- **Antivirus o una ruta con espacios.** Los scripts usan la ruta completa. Si un antivirus bloquea `melee_core.dll` o el `.tmod`, permite la carpeta de datos y vuelve a ejecutar.

Códigos de salida de setup: 0 terminó. 3 el mod se creó, pero falta algo extra (imágenes, modelos, poses, audio en inglés o un archivo generado). 1 falló algo obligatorio y setup se detuvo: no hay tModLoader, no hay Python para leer el disco, el disco no sirve, no se compiló el motor, no se creó el mod (por ejemplo, sin el SDK de .NET), no existe el archivo de `-HsdRaw` o ya hay otro setup trabajando en la misma carpeta. Con `-SkipMod` no se crea el mod, aunque el código sea 0 o 3.

### Interruptores

`Setup-Terrasmash.bat` acepta `-Root <ruta>`, `-ChangeRoot`, `-Iso <imagen>`, `-HsdRaw <HSDRaw.dll>`, `-NoDownload`, `-Rebuild`, `-AllowOddSize`, `-SkipDll`, `-SkipDisc`, `-SkipConvert` y `-SkipMod`.

`Build-Terrasmash.bat` acepta `-Rebuild`, `-SkipIfCurrent` (setup lo pasa salvo que uses `-Rebuild`), `-DataRoot <carpeta>` (setup pasa la carpeta de datos elegida; la copia que se compila queda en `<datos>\build\MeleeTerraria`) y `-Source <carpeta>` cuando el código del mod no está en la carpeta `source` junto al script.

## Créditos

- **Terrasmash / Melee Terraria** — por **Darkame**.
- **[doldecomp/melee](https://github.com/doldecomp/melee)** — la decompilación de Super Smash Bros. Melee hecha por la comunidad.
- **[melee-pc](https://github.com/999sian/melee-pc)** — el port nativo a PC sobre el que se construye el mod (código del port GPL-3.0-or-later).
- **[aurora](https://github.com/encounter/aurora)** (Luke Street, MIT) — capa de la API de GameCube que usa melee-pc.
- **[musl](https://musl.libc.org/)** (MIT) — funciones matemáticas de melee-pc.
- **[Project Slippi](https://github.com/project-slippi)** — códigos ASM de Slippi (GPL-3.0) transcritos para el motor; Slippi
  Dolphin como referencia.
- **[HSDLib / HSDRaw](https://github.com/Ploaj/HSDLib)** (Ploaj, MIT) — lectura de los `.dat` de Melee en los convertidores. Setup lo descarga del release de upstream; no se incluye en este repositorio.
- **[hps_decode](https://github.com/DarylPinto/hps_decode)** (Daryl Pinto, MIT) — documentación del formato de música `.hps`.
- **[libmelee](https://github.com/altf4/libmelee)** (LGPL-3.0) — herramientas de trazas de desarrollo.
- **[tModLoader](https://github.com/tModLoader/tModLoader)** (MIT) y **[FNA](https://github.com/FNA-XNA/FNA)** (Ms-PL) — la plataforma de mods.
- **[Boss Checklist](https://github.com/JavidPack/BossChecklist)** de JavidPack — orden opcional de jefes.
- **SmashWiki** — referencia de datos y nombres de sonidos de Melee.
- Herramientas de compilación: GCC / MinGW-w64 (WinLibs), CMake, Ninja, Python, Git.
- Desarrollado con ayuda de asistentes de programación con IA (Claude, Grok, ChatGPT/Codex, Kimi) y el kit *Universal Modder*.
- Dibujos de botones de Kenney (www.kenney.nl), CC0: [Input Prompts Pixel](https://kenney.nl/assets/input-prompts-pixel) 1.0.
- Dibujos de mandos: pixel art hecho para Terrasmash por el autor del proyecto: los mandos de Xbox, PlayStation, Switch y GameCube, más uno genérico y el teclado (`source/Assets/UI/Controllers/*.png`, las tarjetas de la pantalla Controllers).

Lista completa, licencias y avisos obligatorios: **[THIRD_PARTY_NOTICES.md](THIRD_PARTY_NOTICES.md)**.

## Licencia

El código escrito para este proyecto se publica bajo la **GNU General Public License v3.0 o posterior** ([COPYING](COPYING)).
Esa licencia cubre **solo** nuestro código. No se aplica a *Super Smash Bros. Melee* ni a su código decompilado, que no
se incluyen aquí y no se relicencian. Ver [LICENSING.md](LICENSING.md).

Este proyecto se ofrece gratis. La GPL permite cobrar por las copias y no le añadimos ninguna restricción, pero te
pedimos **no vender el mod ni ponerlo tras un pago** — la comunidad de tModLoader también prohíbe monetizar mods.

## Aviso legal

Terrasmash es un proyecto de fans no oficial. No está hecho, respaldado ni apoyado por Nintendo, HAL Laboratory,
Re-Logic, el equipo de tModLoader, Project Slippi ni los autores de melee-pc.

*Super Smash Bros.*, *Melee*, *Kirby* y los nombres de personajes y escenarios son marcas de Nintendo y/o HAL Laboratory.
*Terraria* es una marca de Re-Logic. Los nombres se usan solo para describir con qué es compatible el mod.

Este repositorio no contiene ninguna parte de *Super Smash Bros. Melee*: ni imagen de disco, ni archivos extraídos, ni
música, ni modelos, ni una copia compilada del motor de Melee.
