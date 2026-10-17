# Conversor de assets

Este mod **no incluye assets de Melee**. Los genera desde tu propia copia del juego.
Es la arquitectura que recomienda el skill `mashup-mods`: convertir desde la instalación
del usuario, no empaquetar los archivos del juego invitado.

## Cadena

    tu ISO/RVZ
      -> DolphinTool extract --single Pl<XX>Nr.dat   (modelo)
      -> DolphinTool extract --single Pl<XX>AJ.dat   (animaciones)
      -> GlbCli  <dat> <salida>        GLB + banderas de render en JSON
      -> AnimCli -baseFile Pl<XX>.dat -ajFile Pl<XX>AJ.dat -outputDir <dir> --json
      -> blender -b --python tools/render_fighter.py -- <glb> <flags.json> <out> <w> <h>
      -> hoja vertical, sin padding, en Assets/Fighters/

## La trampa que cuesta una tarde

El `.dat` marca **`POBJ_FLAG.CULLFRONT` en 58 de 59 mallas**: Melee descarta caras
FRONTALES. Blender descarta las traseras. Si no inviertes el winding y activas
`use_backface_culling`, ves el interior del modelo y la cara sale en esquirlas.
`render_fighter.py` lo hace leyendo el JSON de banderas; no lo adivines.

Lo que NO era el problema, comprobado volcando el .dat: alfa (0 materiales XLU),
profundidad (0 con NO_ZUPDATE) y pixel processing (0 con PEDesc).
