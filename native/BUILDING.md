# Compilar `melee_core.dll` en Windows

`Build-MeleeCore.bat` construye `melee_core.dll` en el PC del jugador. No hace falta
ser administrador, ni tener Git, ni tener MSYS2. Sí hace falta el disco de tu
propio Melee ya extraído: la compilación verifica unas tablas contra su
`main.dol` (`<carpeta de datos>\files\main.dol`, que escribe el paso 1 de
`Setup-Terrasmash.bat`; también vale `MELEE_DOL` apuntando a un `main.dol` fuera
del repo). Sin él, el script se detiene al empezar, antes de descargar nada, y
dice qué hacer. El disco no se copia ni sale de tu PC.

El resultado queda en la carpeta de datos del jugador:

`native\melee_core.dll`

Al lado se escriben `melee_core.sha256` y `melee_core.build.log`.

## Cómo ejecutarlo

Doble clic en `Build-MeleeCore.bat`. Al terminar, la ventana espera una tecla
si el bat se abrió sin argumentos o si terminó con error (código distinto de 0),
para que se pueda leer el mensaje.

Desde una consola, en la raíz del repo:

```
Build-MeleeCore.bat
Build-MeleeCore.bat -Root D:\Terrasmash
Build-MeleeCore.bat -ChangeRoot
Build-MeleeCore.bat -Rebuild
Build-MeleeCore.bat -Clean
```

`-Root` elige la carpeta y no pregunta. Si la ruta tiene espacios, va entre
comillas. `-ChangeRoot` vuelve a preguntar. `-Rebuild` compila todo otra vez
con el compilador y las fuentes que ya están extraídos: borra la compilación de
melee-pc (`build-win`) y la del puente, y la DLL actual se queda hasta que la
nueva está lista. `-Clean` empieza la parte nativa de cero: borra además el
árbol de melee-pc, el compilador extraído (`toolchain\winlibs` y
`toolchain\python`), `toolchain\pins.state` y la DLL con sus ficheros
(`melee_core.dll.bak`, `.tmp`, el log, el sha256 y `melee_core.build-id`). Se
quedan las descargas (`toolchain\downloads`), `HSDRaw.dll` y todo lo que escribe
Setup (`build\stamps`, los conversores y los ficheros convertidos). Ni
`-Rebuild` ni `-Clean` se detienen ahí: siguen con el configure y la
compilación. Estas carpetas se borran donde viven el compilador y la
compilación, que no es la carpeta de datos si su ruta tiene espacios (arriba).
Antes de borrar nada se comprueba que existe `main.dol`: sin él, ni `-Clean` ni
`-Rebuild` tocan la DLL que funciona.

Con argumentos, el bat solo hace pausa si terminó con error. Un script que lo
llame puede poner `TERRASMASH_NO_PAUSE=1` para que nunca espere.

## Carpeta de datos

La primera vez el script pregunta dónde guardar los datos.

- Enter deja la carpeta predeterminada:
  `Documents\My Games\Terraria\tModLoader\Terrasmash` (la carpeta Documentos real
  del usuario, aunque OneDrive la tenga en otro sitio). Si esa ruta tiene acentos,
  es demasiado larga, está en un recurso de red o dentro de OneDrive (se subirían
  varios GB), se ofrece `C:\Terrasmash` en su lugar (`C:\TerrasmashData` si el
  propio repo está en `C:\Terrasmash`). El puntero sigue en la carpeta de tModLoader.
- Una ruta absoluta escrita a mano también vale.
- `*` abre el selector de carpetas.
- Sin consola interactiva y sin `-Root`, se usa la predeterminada.

La elección se guarda en una sola línea UTF-8 en:

`Documents\My Games\Terraria\tModLoader\Terrasmash.root.txt` (la misma carpeta Documentos)

Las veces siguientes se reutiliza. `-ChangeRoot` la cambia.

Dentro de esa carpeta el script crea `native\`, `toolchain\` y `build\`.
Comprueba que puede escribir y que hay espacio libre. La carpeta no puede ser
el propio código fuente ni una subcarpeta suya.

La ruta de la carpeta de datos tiene que ser ASCII normal y de 150 caracteres
como máximo (el motor no abre otra cosa); si no, el script se detiene al
empezar y propone `C:\Terrasmash`. El enlazador de MinGW parte las rutas por los
espacios: si la ruta de datos los tiene, el compilador y la compilación
(`toolchain\`, `build\melee-pc`) se ponen en `%LOCALAPPDATA%\Terrasmash\work` y
la DLL sigue yendo a `native\` de la carpeta de datos. En todos los casos el
compilador ve ese trabajo a través de una letra de unidad (`subst`) para que la
ruta sea corta. Al terminar, el script suelta esa letra. No crea un enlace ni borra la carpeta real.
El log y `melee_core.build.log` imprimen la DLL dentro de la carpeta de datos
real (`native\melee_core.dll`), no la letra. Si esa letra cambia respecto a la
guardada en `toolchain\pins.state`, se borra `build-win` y el configure se hace
otra vez.

## Qué descarga

Todo queda bajo la carpeta de datos (o, si su ruta tiene espacios, lo del
compilador y la compilación bajo `%LOCALAPPDATA%\Terrasmash\work`). Nada se
instala en Archivos de programa.

- WinLibs GCC 16.2.0 posix UCRT r2, en zip.
  Tamaño `273613326` bytes.
  SHA-256 `d5dbafc4a170e762ca6143151ec918fb9e2c72736fb14cd704abebc6bdd5276a`.
  Si el hash no coincide, el script borra el zip y se detiene. No lo reintenta
  en la misma ejecución.
- El código de melee-pc en el commit
  `e83383539a4fd06e9bd8b28c270b3d1ecc7d3be3`, como zip del archivo de GitHub.
  No hace falta git. Además del pin estructural (la carpeta superior tiene que
  llamarse `melee-pc-` más el commit completo, `CMakeLists.txt` empieza por
  `cmake_minimum_required(VERSION 3.25)` y el toolchain de mingw del propio
  árbol contiene su sysroot de cruce), hace falta el SHA-256 en
  `scripts\native\pins.ps1`. Si ese pin está vacío, el script se detiene y no
  descarga. Se puede fijar con `TERRASMASH_MELEE_ZIP_SHA256`.
- Python solo si no hay un Python 3.8 o más nuevo, de 64 bits, en el PATH.
  Se ignora un Python de 32 bits y el acceso directo de la Microsoft Store.
  El embeddable de reserva es CPython 3.12.7 de 64 bits. Su SHA-256 también
  tiene que estar en `pins.ps1` (o en `TERRASMASH_PYTHON_SHA256`). Vacío: no
  se descarga. Si se baja, además tiene que arrancar y anunciar 3.12.7.
- Durante el configure, Aurora en ese commit (proveedor `auto`, procesador
  `AMD64`) baja tres precompilados. El script les inserta `URL_HASH` y, antes
  de `ninja`, comprueba el fichero que dejó el configure. Un pin vacío o un
  hash distinto paran el script y no se ejecuta `ninja`.
  - Dawn: `https://github.com/encounter/dawn/releases/download/v20260807.225922/dawn-windows-amd64.tar.gz`
    (`TERRASMASH_DAWN_SHA256`)
  - SDL3: `https://github.com/encounter/sdl3-build/releases/download/v3.4.10/SDL3-windows-amd64.tar.gz`
    (`TERRASMASH_SDL3_SHA256`)
  - nod: `https://github.com/encounter/nod/releases/download/v2.0.0-alpha.12/libnod-windows-x86_64.tar.gz`
    (`TERRASMASH_NOD_SHA256`)

Si el paquete de Dawn no deja `absl::flat_hash_map` y `absl::btree`, el CMake
de ese commit baja abseil-cpp `20240722.0` sin `URL_HASH`. El bat no deja esa
descarga: sin digest, el configure para con
`STOP: abseil-cpp would be downloaded without URL_HASH`. Con un SHA-256 de 64 hex en
`scripts\native\pins.ps1` o en `TERRASMASH_ABSEIL_SHA256`, el script inserta
`URL_HASH` en `FetchContent_Declare(abseil-cpp)`. Ese tar lo genera GitHub y
el digest puede dejar de coincidir. Si el pin queda vacío y el árbol ya
extraído conserva un `URL_HASH SHA256=` en ese `FetchContent_Declare`, el
script borra esa línea y deja el mismo `STOP`. Un pin borrado no reutiliza
el hash viejo.

El compilador tiene que ser GCC, hilo `posix`, versión 12 o más nueva.
CMake tiene que ser 3.25 o más nuevo. El script usa el `cmake` y el `ninja`
que vienen dentro de WinLibs.

## Reanudar y actualizar

Un zip que ya está y pasa el hash no se vuelve a bajar. El log dice `reused`.

Una descarga cortada se queda en el `.partial` del zip. La siguiente ejecución
pide `Range: bytes=<tamaño ya bajado>-` y añade bytes a ese parcial. El zip
definitivo solo aparece cuando el tamaño pineado (si el pin trae uno) y el
SHA-256 cuadran. Si el fichero completo no cuadra, se borra el parcial y se
para. Un corte de red no borra el parcial.

Un compilador (o el Python de reserva) ya extraído solo se reutiliza si la
extracción terminó: lo último que se escribe es `.terrasmash-extracted`, con el
SHA-256 del zip fijado. Sin ese fichero, o con otro hash, se extrae otra vez
(gcc.exe está entre los primeros archivos del zip y las cabeceras entre los
últimos, así que "hay un gcc.exe" no dice nada). Con el configure de CMake
pasa lo mismo: `build-win\.terrasmash-configured` se escribe cuando `cmake`
terminó con 0; sin él, `cmake` se ejecuta otra vez aunque exista `build.ninja`.

`-Clean` no borra `toolchain\downloads` ni `files\`.

La DLL guarda `native\melee_core.build-id`: un SHA-256 de `native\`,
`scripts\native\` y los pines (con las variables de entorno que los cambian).
Setup lo compara con el de su copia del repo y vuelve a ejecutar este bat si
no coincide.

Actualizar es volver a ejecutar el bat. Si el commit, el hash de WinLibs, el
minor 50 y los tres SHA de Aurora (Dawn, SDL3 y nod) no cambiaron, `ninja`
sigue donde lo dejó. Si cambiaron, se borra `build-win` y se configura otra
vez. Un SHA de abseil que cambie hace lo mismo. La letra de unidad, si cambia,
también (arriba). La DLL anterior no se sustituye hasta que la nueva pasa
todas las comprobaciones.

## Comprobaciones

La DLL tiene que ser un PE x64, con base de imagen `0x10000000`, sin
`DYNAMIC_BASE` ni `HIGH_ENTROPY_VA`, y exportar exactamente los 130 nombres de
`native\EXPORTS_v250.txt`. El tamaño tiene que estar entre 1 MB y 800 MB.
El minor leído de `native\src\mtb.h` tiene que ser
`50u`. Si un parche dice `STOP:`, `upstream changed?` o `statement expected`,
el script se detiene y no copia una DLL a medias.

Sustituir la DLL anterior mueve esa copia a `native\melee_core.dll.bak` y
luego pone la nueva. Si ese reemplazo falla, el script intenta devolver la
anterior a `melee_core.dll`. Si no puede, el `STOP` incluye la ruta de
`melee_core.dll.bak`.

## Si algo falla

Los mensajes de parada empiezan por `STOP:`.

- No hay red: vuelve a ejecutar el bat. Un zip que ya pasó el hash se reutiliza.
- Poco espacio: la comprobación se hace una sola vez, al empezar y antes de
  descargar nada, y es la misma que hace Setup: unos 8 GiB libres en el disco de
  la carpeta de datos, restando lo que esa carpeta ya contiene. Esa cifra no está
  medida en una build limpia; es un margen (el compilador con sus descargas y la
  compilación ocupan unos 1,7 GB medidos; el disco extraído, 1,46 GB). Si el
  compilador y la compilación están en otro disco (ruta con espacios), se piden
  además 3 GiB libres en ese disco. Se puede cambiar con la variable de entorno
  `TERRASMASH_MIN_FREE_BYTES` (bytes).
- El antivirus pone `gcc.exe` en cuarentena o lo deja abierto: restaura el
  fichero, excluye la carpeta de datos y vuelve a ejecutar, o ejecuta
  `Build-MeleeCore.bat -Clean` para extraer el compilador otra vez desde el zip
  descargado. El script no reintenta un hash distinto ni un fichero en
  cuarentena.
- Windows no es x64, o PowerShell es de 32 bits: no se produce la DLL.
- La ruta es demasiado larga: el script intenta una letra de unidad. Si no
  puede, el mensaje pide una carpeta corta, por ejemplo `D:\Terrasmash`.

## Desinstalar

Borra, dentro de la carpeta de datos, `toolchain\`, `build\` y
`native\melee_core.dll`, más `melee_core.dll.bak`, `melee_core.sha256`,
`melee_core.build-id` y `melee_core.build.log`. Si la ruta de datos tenía
espacios, borra también `%LOCALAPPDATA%\Terrasmash\work`. `toolchain\` guarda tu
`HSDRaw.dll` si lo pusiste ahí, y `build\` lo que escribe Setup (marcas,
conversores, copia del mod): si solo quieres rehacer la parte nativa, usa
`-Clean`.

No borres `files\` si ahí está el disco que tú extraíste: lo escribe el paso 1
de Setup, no este bat. No desinstales WSL. No hay una entrada en Agregar o
quitar programas.

La licencia de WinLibs (`COPYING` y textos junto a ella) se queda dentro del
toolchain extraído. No forma parte del repo.

## Reserva con WSL

Si el camino nativo falla, se puede compilar desde Ubuntu 24.04. Instalar WSL
pide administrador y un reinicio; este bat no lo instala.

En Ubuntu 24.04:

```
sudo apt update
sudo apt install build-essential cmake ninja-build python3 mingw-w64
sudo update-alternatives --set x86_64-w64-mingw32-gcc /usr/bin/x86_64-w64-mingw32-gcc-posix
sudo update-alternatives --set x86_64-w64-mingw32-g++ /usr/bin/x86_64-w64-mingw32-g++-posix
```

El hilo tiene que ser posix. `build.sh` lee `build-win/libmelee_game.a`,
`build-win/extern/aurora/libaurora_mtx.a` y
`build-win/compile_commands.json`. El preset `windows-mingw` de ese commit
escribe en `build/windows`, así que la reserva configura `build-win` a mano.
Dentro del checkout de melee-pc del mismo commit:

```
cmake -S . -B build-win -G Ninja -DCMAKE_BUILD_TYPE=Release -DCMAKE_TOOLCHAIN_FILE=cmake/x86_64-w64-mingw32.cmake -DCMAKE_EXPORT_COMPILE_COMMANDS=ON
ninja -C build-win melee_game aurora_mtx
export MELEE_PC_ROOT="$PWD"
bash /ruta/al/repo/native/build.sh
```

Si `MELEE_PC_ROOT` no está definida, `build.sh` usa `~/melee-pc`.
No ejecutes bajo WSL el binario de Linux del juego: la salida de este script
es la DLL de Windows. El camino WSL no es el botón por defecto.
