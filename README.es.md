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

**Beta de acceso anticipado** (versión del mod 0.1.0, *beta v2*). Una sesión de Terraria en un PC, con hasta cuatro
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
- Al entrar a un mundo se abre la pantalla de selección de personajes de Melee: eliges luchador, modo y reglas.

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
| **Terrasmash** | Tu mundo abierto de Terraria | Una batalla sin fin en tu mundo. 150 HP, sin vidas, sin límite de tiempo, sin final: si un luchador cae, vuelve al instante junto al punto de aparición del mundo (nunca la pantalla de muerte de Terraria). Con dos o más jugadores, salir de la vista compartida de la cámara también puede causar KO (activado por defecto). Opcional: KO por porcentaje, saltos aéreos infinitos. |
| **Melee — Stock** | Arena (ancla) | Smash clásico: *N* vidas (4 por defecto), KO al salir por las blast zones. |
| **Melee — Time** | Arena (ancla) | Consigue KO hasta que acabe el reloj (2 minutos por defecto). También valen las vidas de Stock (4 por defecto): quien las pierde todas queda fuera. |
| **Special Melee — Stamina** | Arena (ancla) | 150 HP, una vida: termina cuando queda un solo luchador. |
| **Special Melee — Boss Rush** | Arena (ancla) | Los jefes que elijas, de King Slime al Moon Lord, más jefes de mods (no están el Muro de Carne ni los jefes de evento). Reglas Stock o Stamina, 1–9 vidas (3 por defecto; por defecto se recuperan todas tras cada jefe), rondas con *Ready… GO!*, canciones de Smash a elegir y pantalla de resultados al final. |

- **Escenarios:** la selección de escenario del menú principal de Terrasmash ofrece **Big Battlefield** (el diseño de 8
  jugadores de Smash Ultimate: plataforma más larga y seis plataformas atravesables; el mod sigue siendo de cuatro
  jugadores), **Destino Final (Final Destination)**, construido en cielo vacío, o **el terreno bajo tus pies**. Acerca o
  aleja el mapa con el stick derecho, muévete bloque a bloque con la cruceta y elige la **hora del día** (día / noche) con
  la **X** de Xbox. Mientras hay una pelea con un jefe, un aviso rojo parpadeante sobre el mapa lo indica y no se puede
  colocar escenario hasta que termine. El fast anchor nunca construye escenario (ver abajo).
- **CPUs:** en Stock, Time y Stamina los CPU usan **la IA original de Melee**, con una **barra de nivel (1–9)** en la
  selección de personajes, igual que en Melee. Terrasmash y Boss Rush no tienen jugadores CPU.
- **Equipos:** el modo por equipos está disponible en todos los modos; en Boss Rush siempre son todos contra los jefes.
- **Resultados:** Stock, Time, Stamina y Boss Rush terminan con *GAME!* / *TIME!*, pose de victoria y los paneles de
  resultados de Melee. Terrasmash no termina nunca.
- **Custom Rules:** vidas, límite de tiempo, fuego amigo y más.

## El ancla de arena (G / Select / Insert)

| Botón | Qué hace |
|---|---|
| **Insert** (teclado, reasignable: *Fast anchor*) | Siempre pone o quita el ancla de arena al instante (**fast anchor**). |
| **Mantener Select** medio segundo (mando) | Siempre pone o quita el ancla de arena al instante (fast anchor). |
| **Tocar Select** o pulsar **G** | Hace lo que diga *Main menu button behavior* (abajo). |

- **Fast anchor:** empieza al instante una pelea Stock **justo donde está parado tu personaje**, junto con los demás
  participantes: las blast zones, los límites de cámara y los puntos de reaparición de Destino Final se centran en ese
  lugar y los demás luchadores aparecen en sus puntos de salida. No se construyen bloques.
- **Main menu button behavior** (*Opciones → 1. General – Controls*): **Main menu** (por defecto): G / Select preguntan
  *"Are you sure you want to go back to main menu?"*; **Yes** abre el menú principal de Terrasmash (Terrasmash, Melee,
  Special Melee, Custom Rules), donde eliges el modo y **vuelves a seleccionar el escenario (mapa)**. **Fast anchor**:
  G / Select ponen o quitan el ancla al instante, igual que Insert.
- Sin mando conectado y con *Enable keyboard controls for Melee fighter* desactivado, un aviso en pantalla te dice cómo
  controlar a tu luchador.
- Volver a poner el ancla la quita. Al quitar una arena, cada bloque se restaura exactamente como estaba y se recupera tu
  punto de aparición. Las arenas también se quitan antes de guardar el mundo con *Save & Exit*.
- El botón *Terrasmash Main Menu* del menú de pausa de Terraria lleva a la misma pregunta.

## Asistencia de puntería

Los personajes que lanzan proyectiles (la bola de fuego de Mario, los láseres de Fox y Falco, las flechas y el bumerán de
Link, los misiles y el disparo cargado de Samus, los rayos de Pikachu, el PK Fire de Ness, las agujas de Sheik, los nabos
de Peach, las copias de Kirby y más) pueden disparar **hacia un objetivo marcado**.

| Mando (cruceta) | Teclado | Acción |
|---|---|---|
| **Abajo** (pulsar) | **O** | Marcar el mejor enemigo en pantalla / soltar la marca |
| **Izquierda / Derecha** | **U / P** | Pasar la marca al siguiente enemigo a la izquierda / derecha |
| **Abajo** (mantener 1 s) | **O** (mantener 1 s, jugador de teclado) | Activar/desactivar el **Auto Aim Assist Mode** de ese jugador |

- **Aim Assist Mode:** tú eliges el objetivo con la cruceta; tus proyectiles salen hacia él al lanzarse.
- **Auto Aim Assist Mode — activado por defecto:** el mod elige por ti el mejor enemigo en pantalla y lo mantiene hasta que
  muere o sale de la pantalla. Mantén Abajo un segundo para apagarlo (por jugador; se guarda con tu personaje). Nunca se
  apaga solo: solo tú lo enciendes o lo apagas.
- *Turn toward target when firing* (activado por defecto) hace que tu luchador mire al objetivo al lanzar un especial,
  solo mientras el Auto Aim Assist Mode de ese jugador está activado. Ocultar la marca no desactiva la puntería.
  Opciones: *1. General – Aim*.

## Controles

**Mando (recomendado, hasta 4):** stick izquierdo para moverse, stick derecho = C-stick, LT/RT escudo (L/R), Start pausa,
Select = menú principal / ancla de arena (ver arriba). La distribución por defecto es estilo Nintendo/Switch: **B** de Xbox
= A (ataque), **A** de Xbox = B (especial), **X/Y** salto, **LB/RB** agarre (Z). Cambia entre las distribuciones Nintendo y
Xbox en *Opciones → 1. General – Controls*; las indicaciones de botones de los menús siguen la que elijas.

**Teclado:** el teclado **no** mueve a tu luchador a menos que actives *Enable keyboard controls for Melee fighter*
(*1. General – Controls*, desactivado por defecto). Las demás teclas (menús, ancla, puntería, selección de luchador)
funcionan siempre. Asignaciones por defecto, todas reasignables en los Controles de Terraria:

| Acción | Tecla | Acción | Tecla |
|---|---|---|---|
| Ataque (A) | X | C-stick arriba / abajo / izq. / der. | I / K / J / L |
| Especial (B) | Z | Abrir selección de luchador | Y |
| Salto | Espacio | Ancla de arena / menú principal | G |
| Escudo | Ctrl izq. | Fast anchor | Insert |
| Agarre | Tab | Puntería: marcar / izq. / der. | O / U / P |
| Tilt (medio stick) | Shift izq. | Cursor de la interfaz de Melee | F8 |
| | | Boss Rush: siguiente ronda | N |

El chat se queda en silencio mientras juegas: solo se escriben errores y problemas.

## Opciones

*1. General:* Aim · Camera · Character Select Screen · **Cheats** (saltos aéreos infinitos) · **Controls** (distribución del
mando, comportamiento del botón de menú principal, controles de teclado del luchador) · Hit Bridge · **Volume** (un volumen
global para todas las canciones de Smash, 0.7 por defecto; las canciones de escenario se igualan al volumen de la del menú).
*2. Advanced:* Assets (rutas a tus archivos) · Damage Modes · Engine Config · Hit Bridge · Match End · Melee HUD (se puede
ocultar) · Melee Sound · Terrasmash.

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
- **El SDK de .NET 8 (o más nuevo). Obligatorio:** sin él no se crea el mod.
- **Python 3.8 o más nuevo. Obligatorio:** sin él no se puede leer tu disco.
- Se recomienda un mando (también funciona con teclado).
- Opcional: [Boss Checklist](https://steamcommunity.com/sharedfiles/filedetails/?id=2669644269), para que en Boss Rush los
  jefes de mods sigan su orden de progreso. Otros mods de contenido (por ejemplo Calamity) funcionan en Boss Rush, pero
  algunos pueden comportarse raro.

## Instalación

1. Instala Terraria y tModLoader. Crea un **mundo nuevo** para Terrasmash.
2. Haz el volcado de **tu propio** disco de Melee (NTSC-U 1.02) con tu propio hardware, como ISO sin comprimir.
3. Instala el **SDK de .NET 8** (o más nuevo) y **Python 3.8** (o más nuevo).
4. Ejecuta **`Setup-Terrasmash.bat`** (abajo).
5. Activa **Melee Terraria** en el menú de Mods de tModLoader y entra a tu mundo de Terrasmash: se abre la selección de personajes de Melee.

`melee_core.dll` **nunca** se distribuye en este proyecto, de ninguna forma: cada jugador compila la suya.

## Compílalo tú mismo

`Setup-Terrasmash.bat` prepara una copia privada en tu PC: el motor nativo, tu propio disco, las imágenes convertidas y el mod de tModLoader. No se descarga nada del juego, y este repositorio no trae una imagen de disco, audio del juego ni `melee_core.dll`.

Ejecútalo desde la carpeta que clonaste, en un símbolo del sistema normal:

```
Setup-Terrasmash.bat
```

Pregunta una vez dónde guardar lo generado y después llama a los otros dos scripts. También puedes lanzarlos por separado: `Build-MeleeCore.bat` solo compila la DLL nativa, y `Build-Terrasmash.bat` solo empaqueta el mod.

### Requisitos

- Windows de 64 bits. No hace falta una cuenta de administrador.
- Terraria y tModLoader desde Steam, en la línea 2026.08 (el mod se compila con `TML_2026_08`). El script encuentra la biblioteca de Steam por el registro y `libraryfolders.vdf`, también si está en otra unidad. No descarga tModLoader.
- El SDK de .NET 8 (versión 8 o más nueva). **Es obligatorio: sin él no se crea el mod.** Instala el SDK, no solo el "Runtime". La carpeta `dotnet` de tModLoader no basta. Las versiones 6 y 7 no sirven. Si solo tienes la 9 o la 10, la primera vez necesitas internet.
- Python 3.8 o más nuevo, como `py -3` o `python`. Sirve para leer la imagen de tu disco. El script no descarga Python.
- Tu propio disco legítimo de *Super Smash Bros. Melee*, NTSC-U 1.02. La imagen tiene que ser una ISO o un GCM sin comprimir, con cabecera `GALE01`, byte de versión `0x02`, y un tamaño de 1.459.978.240 bytes. Las imágenes comprimidas (`.rvz`, `.ciso`, `.gcz`, `.wia`, `.wbfs`, `.nkit`) se rechazan. No hay enlace de descarga.
- `HSDRaw.dll` de [HSDLib](https://github.com/Ploaj/HSDLib) (Ploaj, MIT), para la pantalla de selección, el HUD, la selección de escenario, los resultados y los modelos. Si esa DLL no está ya disponible, Setup descarga el release `HSDRAW.zip` de upstream, comprueba su SHA256 y se queda solo con `HSDRaw.dll` y con `HSDRawViewer\Scripts\command_fighter.yml` y `command_controls.yml` (los descriptores de las poses). Pasa `-NoDownload` para omitir esa descarga. `-HsdRaw <ruta>` o `TERRASMASH_HSDRAW`, si apuntan a una DLL, se usan en su lugar y no se descarga nada. Si la descarga falla, pasa `-HsdRaw` o copia `HSDRaw.dll` a `<datos>\toolchain\HSDRaw.dll`. Sin los dos descriptores se convierten los letreros y se omiten las poses; Setup lo avisa (código de salida 3) y convierte las poses en la primera ejecución que encuentre los dos archivos.

### Carpeta de datos

La primera vez pregunta dónde poner la DLL, el disco extraído y los archivos convertidos. Enter deja la predeterminada: una carpeta `Terrasmash` dentro del directorio de guardado de tModLoader (`Documents\My Games\Terraria\tModLoader\Terrasmash`; "Documents" es tu carpeta Documentos real, aunque OneDrive la tenga en otro sitio). Escribe una ruta, o escribe `browse` (o `*`) para abrir la ventana de carpetas. Cancelar esa ventana pide la ruta por escrito; Enter en esa pregunta deja la predeterminada.

La elección queda en `Terrasmash.root.txt`, en ese mismo directorio de tModLoader (una línea, la ruta absoluta). Las veces siguientes se reutiliza. `-ChangeRoot` vuelve a preguntar. `-Root <ruta>` no pregunta (por ejemplo, desde otro script).

Se crean estas subcarpetas: `native` (la DLL), `files` (el disco extraído), `css`, `hud`, `models` (con `models\effects` dentro), `results`, `audio_us`, `sss`, `toolchain` y `build`. El mod las encuentra solo, así que deja vacías sus opciones de assets. Una ruta guardada en una de esas opciones gana sobre estas carpetas, así que si no ves las imágenes o los modelos, vacía esas opciones (o apunta cada una a su subcarpeta de arriba: la de los modelos a `models`, no a una carpeta dentro).

La ruta de la carpeta tiene que ser ASCII normal (sin acentos ni letras fuera de A-Z) y de 150 caracteres como máximo, porque el motor la lee como texto plano y no puede abrir otra cosa; con un nombre de usuario de Windows que lleve acento, o cuando tu carpeta Documentos está dentro de OneDrive (se subirían varios GB de datos del juego) o en un recurso de red, la carpeta que se ofrece con Enter pasa a ser `C:\Terrasmash` y la confirmas (el pequeño puntero `Terrasmash.root.txt` se queda en la carpeta de tModLoader en cualquier caso, así que el mod sigue encontrando los datos); si este repositorio está clonado en `C:\Terrasmash`, la sugerencia es `C:\TerrasmashData`. El script rechaza además la carpeta `Mods` de tModLoader, cualquier ruta dentro de `ModSources` y cualquier carpeta dentro de este repositorio, comprueba que puede escribir, y se detiene antes de escribir nada si la unidad no tiene espacio libre suficiente (véase «Tiempo y disco»).

### Qué hacen los scripts

1. El paso del disco mira la cabecera (`GALE01`, byte de versión `0x02`). No compara una lista de hashes. Extrae un árbol plano en `<datos>\files` con `source\tools\extract_iso.py`, incluido `main.dol`. El audio en inglés va a `<datos>\audio_us\audio\us`.
2. `Build-MeleeCore.bat -Root <datos>` construye `native\melee_core.dll`. Necesita `<datos>\files\main.dol` del paso 1 (unas tablas matemáticas se verifican contra tu propio ejecutable). Funciona en Windows normal: sin WSL, sin Git y sin compilador instalado; descarga su propio compilador fijado por versión y verificado por hash dentro de la carpeta de datos (o en `%LOCALAPPDATA%\Terrasmash\work` si la ruta de datos tiene espacios). Una DLL que ya existe solo se deja como está si se compiló con las mismas fuentes nativas y versiones fijadas que esta copia del repositorio (junto a ella queda un registro, `native\melee_core.build-id`); si no, se compila otra vez, reutilizando el compilador ya descargado.
3. Los conversores escriben CSS, HUD, selección de escenario, resultados y modelos dentro de la carpeta de datos. Si `HSDRaw.dll` no está ya disponible (`-HsdRaw`, `TERRASMASH_HSDRAW` o `<datos>\toolchain\HSDRaw.dll`), este paso descarga el release de HSDLib por HTTPS y se queda solo con esa DLL y los dos scripts de poses. `-NoDownload` omite la descarga; si falla, el resto de setup sigue. Cada conversor se compila en `<datos>\build\converters`. Cada uno se omite si su salida ya está, corresponde a este mismo disco y la hizo este mismo código del conversor (un conversor que cambia en una actualización se ejecuta otra vez). Sin la marca del disco (por ejemplo con `-SkipDisc` sobre una carpeta que extrajiste tú) nada demuestra que la salida corresponda a esos archivos, así que los conversores se ejecutan siempre. `source\tools\GENERATE.md`, si existe, es la lista de generadores de tablas. Este script no inventa líneas de comando para herramientas que no están en el repositorio.
4. `Build-Terrasmash.bat` copia `source\` a `<datos>\build\MeleeTerraria` (ese nombre de carpeta es el nombre interno del mod) y empaqueta `MeleeTerraria.tmod` en la carpeta `Mods` de tModLoader, con el target `BuildMod` del propio tModLoader. Este paso necesita el SDK de .NET 8. Setup lo comprueba antes de empezar y se detiene con el código de salida 1 si falta. Cierra tModLoader antes, también si hay un servidor. El script no modifica `enabled.json`. Al terminar, abre tModLoader, entra en Mods y activa **Melee Terraria**.

Una segunda ejecución omite los pasos ya hechos. `-Rebuild` repite los cuatro.

### Actualizar

Para pasar a una versión más nueva, descarga de nuevo el repositorio (o haz `git pull`) y vuelve a ejecutar `Setup-Terrasmash.bat`. Cierra tModLoader antes. Encuentra solo tu carpeta de datos (`Terrasmash.root.txt`) y no vuelve a preguntarla. Solo necesita la imagen del disco para volver a extraer el disco o el audio en inglés, y usa la ruta que recuerda si la imagen sigue ahí; si la moviste o la borraste, los archivos ya extraídos y el audio en inglés ya hecho con ese disco se conservan, y `-Iso <imagen>` solo hace falta para rehacerlos. Qué conserva y qué rehace:

- El disco extraído (`<datos>\files`) y los archivos descargados del compilador se conservan: los zips de `toolchain\downloads`, bajo `<datos>` o, si la ruta de datos tiene espacios, bajo `%LOCALAPPDATA%\Terrasmash\work`. La primera vez tras esta actualización el compilador se extrae otra vez desde la descarga guardada (no se descarga nada de nuevo).
- `melee_core.dll` se compila otra vez cuando las fuentes nativas, los scripts de compilación o sus versiones fijadas no son los de su compilación. Una `melee_core.dll` hecha por una versión anterior de estos scripts no tiene ese registro y se compila otra vez una vez. Esa compilación reutiliza el compilador, así que es más corta que la primera. Si no cambió nada nativo, la DLL se deja como está.
- El mod se empaqueta otra vez cuando su código (o tu versión de tModLoader) no es el de la que se empaquetó el `MeleeTerraria.tmod` instalado; el registro está en `<datos>\build\mod-fingerprint.txt`. No se usan las fechas de los archivos: un ZIP da a cada archivo la fecha de su commit.
- Cada conversor se ejecuta otra vez cuando cambió su propio código o cambió la imagen del disco; si no, se omite.
- `-Rebuild` repite los cuatro pasos desde el principio, DLL incluida. Reutiliza la ruta de la imagen del disco que recuerda mientras la imagen siga ahí.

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
- **Falta Python.** Instala Python 3.8 o más nuevo y vuelve a ejecutar setup. Sin él no se puede leer tu disco: setup lo avisa antes de extraer o compilar nada y se detiene (código de salida 1). Si tu disco ya estaba extraído, setup sigue, pero se omiten el audio en inglés y algunos archivos generados.
- **La extracción queda corta.** Si `extract_iso.py` imprime `short`, un fichero salió más corto de lo que dice la cabecera. Setup no escribe la marca de extracción y se detiene. Revisa la imagen y vuelve a ejecutar.
- **Falta el SDK de .NET 8.** Setup se detiene antes de empezar (código de salida 1) y dice qué instalar. Instala el SDK y vuelve a ejecutar setup. No se detiene con `-SkipMod` ni cuando el mod ya creado está al día.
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
