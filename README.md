<p align="center">
  <!-- PLACEHOLDER_BANNER: reemplazar por assets/banner-latinodb.png (1280x360 recomendado) cuando Frank entregue la imagen definitiva -->
  <img src="assets/banner-latinodb.png" alt="Latino.LatinoDB — Base de datos NoSQL embebida para Latino.NET" width="100%">
</p>

# Latino.LatinoDB (`latinodb.dll`)

<p align="center">
  <a href="https://github.com/FrkL81/Latino.LatinoDB/actions/workflows/ci.yml"><img src="https://github.com/FrkL81/Latino.LatinoDB/actions/workflows/ci.yml/badge.svg" alt="CI"></a>
  <a href="https://github.com/FrkL81/Latino.LatinoDB/releases/latest"><img src="https://img.shields.io/github/v/release/FrkL81/Latino.LatinoDB?label=release" alt="Release"></a>
  <img alt=".NET 10" src="https://img.shields.io/badge/.NET-10-512BD4?logo=dotnet&logoColor=white">
  <img alt="Latino.NET v1.0.81+" src="https://img.shields.io/badge/Latino.NET-v1.0.81%2B-50FA7B">
  <img alt="LiteDB 5.0.21" src="https://img.shields.io/badge/LiteDB-5.0.21-2ea043">
  <img alt="1 NuGet: LiteDB 5.0.21" src="https://img.shields.io/badge/NuGet-LiteDB%205.0.21-informational">
  <img alt="Licencia MIT" src="https://img.shields.io/badge/licencia-MIT-blue">
</p>

## 1. Qué es `latinodb.dll`

`latinodb.dll` es el plugin oficial de **Latino.NET v1.0.81** que expone la base de datos **NoSQL embebida LiteDB 5.0.21** (licencia MIT) bajo el espacio de nombres `latinodb.*` con **31 funciones** `[LatinoExtension]`.

- **Cero servidores:** toda la base de datos vive en un único archivo `.db` (o en memoria con `":memory:"` / `":temp:"`).
- **Un solo NuGet de terceros:** `LiteDB 5.0.21`, que viaja junto a `latinodb.dll` como `LiteDB.dll` y se resuelve de forma aislada desde la carpeta del plugin (`DependencyResolver` + `[ModuleInitializer]`), sin modificar `Latino.Core` ni requerir `Latino.Core.dll` junto al script.
- **Documentos BSON:** diccionarios de Latino convertidos a `BsonDocument` (`cadena`, `decimal`, `logico`, `nulo`, `lista`, `diccionario`, `fecha`/`binario`/`ObjectId`/`Guid` en lectura).
- **Consultas:** expresiones `BsonExpression` parametrizadas (`$.edad >= @min`), LiteSQL (`latinodb.sql`), índices simples/únicos/anidados y transacciones ACID.
- **Archivos:** almacén `FileStorage` (`_files` / `_chunks`) para subir, listar, descargar y eliminar archivos.
- **Licencia:** MIT (ver sección 7).

## 2. ⚠️ Advertencia de seguridad: cifrado

**El cifrado nativo de LiteDB está deshabilitado de forma deliberada en `latinodb.dll`.**

LiteDB 5.0.21 cifra con **AES-ECB sin autenticación** (sin MAC ni nonce), un esquema considerado inseguro frente a manipulación y análisis de patrones. Por eso el plugin **rechaza explícitamente** cualquier opción de cifrado (`password`, `pass`, `pwd`, `clave`, `contrasena`, `encryption`, `cifrado`) y también rutas que contengan `;` (vector de inyección en la cadena de conexión).

**Cómo proteger datos sensibles:**

1. Cifre el contenido con **`cripto.dll` (AES-256-GCM)** antes de guardarlo (campos, blobs o el archivo completo).
2. Si cifra el archivo `.db` completo, hágalo **siempre con la base cerrada** (`latinodb.cerrar(db)`) para no corromper páginas en uso.
3. Restrinja permisos del sistema de archivos y respalde la clave fuera del equipo donde reside la base.
4. `latinodb.creditos()` y `latinodb.info(db)` exponen esta nota de seguridad para que sus aplicaciones puedan mostrarla.

## 3. Instalación

1. Descargue `latinodb-v1.0.0.zip` desde [Releases](https://github.com/FrkL81/Latino.LatinoDB/releases) (contiene `latinodb.dll`, `LiteDB.dll`, `LICENSE`, `THIRD-PARTY-NOTICES.txt` y `README.md`).
2. Coloque **`latinodb.dll` y `LiteDB.dll` juntos** en la carpeta `lib/` junto al ejecutable `latino` (o en la misma carpeta del script `.lat`).
3. No copie `Latino.Core.dll` junto al script: el runtime lo aporta el propio `latino`.
4. **Nombre en minúsculas obligatorio:** el ensamblado se llama exactamente `latinodb.dll` (y el módulo `latinodb`). En Linux y macOS el sistema de archivos distingue mayúsculas; no lo renombre a `LatinoDB.dll` ni `Latino.LatinoDB.dll`.

Verifique la integridad del ZIP con `SHA256SUMS.txt` (LF, sin BOM):

```bash
sha256sum -c SHA256SUMS.txt
# Windows PowerShell
Get-FileHash .\latinodb-v1.0.0.zip -Algorithm SHA256
```

## 4. Inicio rápido

```latino
incluir("latinodb")

# Abrir o crear la base de datos (archivo .db; también ":memory:" o ":temp:")
db = latinodb.conectar("datos/tienda.db")

# CRUD básico
id = latinodb.insertar(db, "productos", {"nombre": "Café", "precio": 12.5, "stock": 40})
latinodb.actualizar(db, "productos", {"_id": id, "nombre": "Café molido", "precio": 12.5, "stock": 40})
producto = latinodb.obtener(db, "productos", id)

# Consultas con BsonExpression parametrizada y opciones
baratos = latinodb.buscar(db, "productos", "$.precio <= @max", {"parametros": {"max": 20}, "ordenar": "precio", "desc": falso, "limite": 10})
total = latinodb.contar(db, "productos", "$.stock > @n", {"n": 0})

# LiteSQL parametrizado (lectura y escritura)
filas = latinodb.sql(db, "SELECT $ FROM productos WHERE stock >= @min", {"min": 10})

# Transacción ACID: Commit si la función retorna, Rollback si lanza un error
res = latinodb.transaccion(db, funcion(idDb)
    latinodb.insertar(idDb, "productos", {"nombre": "Té", "precio": 8, "stock": 15})
    latinodb.insertar(idDb, "productos", {"nombre": "Azúcar", "precio": 3, "stock": 50})
    ret "ok"
fin)

# Índices (único sobre 'nombre', normal sobre campo anidado)
latinodb.crearIndice(db, "productos", "nombre", cierto)
latinodb.crearIndice(db, "productos", "proveedor.pais")

# FileStorage: subir, listar y descargar archivos
latinodb.guardarArchivo(db, "facturas/2026-01.pdf", "entrada/factura.pdf", {"cliente": "Ana"})
latinodb.listarArchivos(db, "facturas/")
latinodb.leerArchivo(db, "facturas/2026-01.pdf", "salida/factura.pdf")

# Cerrar la conexión y liberar la ruta
latinodb.cerrar(db)
```

Notas de uso:

- `latinodb.conectar(ruta, [opciones])` admite `soloLectura`, `modo` (`"directo"` | `"compartido"`), `limiteMb`, `inicialMb`, `autoReconstruir`, `actualizar` y `colacion`. `limiteMb` **no aplica en modo solo lectura** (LiteDB no permite `PRAGMA LIMIT_SIZE` en solo lectura): el plugin lo rechaza con un error claro.
- En modo `soloLectura` se rechaza toda escritura y `latinodb.sql` solo admite comandos `SELECT` que no contengan `;` ni la palabra clave `INTO` fuera de literales de cadena (bloquea `SELECT ... INTO` y sentencias encadenadas).
- `latinodb.buscar(..., {"limite": 0})` devuelve una lista vacía (0 significa "ningún documento", no "sin límite").
- Los filtros de `eliminarDonde` deben ser explícitos: filtros vacíos o nulos se rechazan para evitar borrados masivos accidentales.
- Las conexiones a archivos son exclusivas por ruta dentro del proceso: cierre la conexión antes de reabrir el mismo archivo.

## 5. Referencia de las 31 funciones

> **Precisión numérica (IEEE-754):** todos los números de Latino son `double` de doble precisión. Los enteros con magnitud mayor que `2^53` (`9 007 199 254 740 992`) **pierden precisión** antes de llegar al plugin; para identificadores grandes use cadenas. En BSON los números se guardan como `Int32` si caben en 32 bits, `Int64` si son enteros representables en 64 bits, y `Double` en el resto de los casos. `NaN` e infinitos se rechazan con error.

### 5.1 Conexión y mantenimiento (5)

| Función | Argumentos | Devuelve | Descripción |
|---|---|---|---|
| `latinodb.conectar` | `ruta, [opciones]` | `cadena` | Abre o crea la base en `ruta` (`.db`, `":memory:"`, `":temp:"`). Opciones (whitelist): `soloLectura`, `modo` (`directo`\|`compartido`), `limiteMb`, `inicialMb`, `autoReconstruir`, `actualizar`, `colacion`. Rechaza cifrado y `;` en la ruta. Devuelve el ID de conexión (`db-1`, `db-2`, ...). |
| `latinodb.cerrar` | `db` | `logico` | Cierra la conexión, libera la base y su ruta. Devuelve `falso` si no existía o ya estaba cerrada. |
| `latinodb.info` | `db` | `diccionario` | Metadatos: `ruta`, `esMemoria`, `soloLectura`, `tamanoBytes`, `colecciones`, `totalColecciones`, `versionMotor`, `modo`. |
| `latinodb.checkpoint` | `db` | `logico` | Vuelca el WAL al archivo principal. Falla en solo lectura, en `":memory:"` o dentro de una transacción. |
| `latinodb.reconstruir` | `db` | `logico` | Compacta la base y reconstruye índices y páginas. Falla en solo lectura, en `":memory:"` o dentro de una transacción. |

### 5.2 Colecciones (4)

| Función | Argumentos | Devuelve | Descripción |
|---|---|---|---|
| `latinodb.colecciones` | `db` | `lista` | Nombres de las colecciones de usuario (excluye `$*`, `_files` y `_chunks`). |
| `latinodb.existeColeccion` | `db, coleccion` | `logico` | `cierto` si la colección existe. |
| `latinodb.eliminarColeccion` | `db, coleccion` | `logico` | Elimina la colección con sus documentos e índices. `cierto` si existía. |
| `latinodb.renombrarColeccion` | `db, origen, destino` | `logico` | Renombra `origen` a `destino`. `cierto` si se realizó. |

### 5.3 Documentos / CRUD (8)

| Función | Argumentos | Devuelve | Descripción |
|---|---|---|---|
| `latinodb.insertar` | `db, coleccion, doc` | `cadena` \| `decimal` | Inserta un diccionario. Si `doc` omite `_id` o lo pone en `nulo`, asigna un ObjectId hexadecimal de 24 caracteres. No modifica el diccionario original. Devuelve el `_id` almacenado. |
| `latinodb.insertarVarios` | `db, coleccion, docs` | `lista` | Inserta en lote una lista de diccionarios y devuelve la lista de `_id` usados o generados. |
| `latinodb.obtener` | `db, coleccion, id` | `diccionario` \| `nulo` | Busca por `_id`. Si `id` es una cadena hexadecimal de 24 caracteres sin coincidencia exacta, reintenta como `ObjectId` (interoperabilidad con bases externas). |
| `latinodb.actualizar` | `db, coleccion, doc` | `logico` | Reemplaza el documento cuyo `_id` coincide con el de `doc` (requiere `_id` no nulo). `falso` si no existía. |
| `latinodb.guardar` | `db, coleccion, doc` | `logico` | Inserta o actualiza (upsert) según exista el `_id`; si falta, lo genera. `cierto` si insertó, `falso` si actualizó. |
| `latinodb.eliminar` | `db, coleccion, id` | `logico` | Elimina el documento con ese `_id` (con reintento como `ObjectId` hexadecimal de 24 caracteres). `cierto` si eliminó. |
| `latinodb.eliminarDonde` | `db, coleccion, filtro, [parametros]` | `decimal` | Elimina los documentos que cumplen la expresión `BsonExpression` (p. ej. `$.edad < @max`). Rechaza filtros vacíos o nulos. Devuelve la cantidad eliminada. |
| `latinodb.contar` | `db, coleccion, [filtro], [parametros]` | `decimal` | Cuenta documentos, opcionalmente filtrando con una expresión parametrizada. |

### 5.4 Consultas (3)

| Función | Argumentos | Devuelve | Descripción |
|---|---|---|---|
| `latinodb.buscar` | `db, coleccion, [filtro], [opciones]` | `lista` | Consulta documentos. `filtro` es una `BsonExpression` o `nulo`/vacío. `opciones`: `{ parametros, ordenar, desc, saltar, limite }`. `limite: 0` devuelve lista vacía. |
| `latinodb.buscarUno` | `db, coleccion, [filtro], [parametros]` | `diccionario` \| `nulo` | Primer documento que cumple el filtro opcional, o `nulo`. |
| `latinodb.sql` | `db, consulta, [parametros]` | `lista` | Ejecuta un comando LiteSQL parametrizado y devuelve las filas resultantes. El lector `IBsonDataReader` se libera inmediatamente. En solo lectura solo se admiten `SELECT` sin `;` ni `INTO` fuera de literales. |

### 5.5 Índices (3)

| Función | Argumentos | Devuelve | Descripción |
|---|---|---|---|
| `latinodb.crearIndice` | `db, coleccion, campo, [unico]` | `logico` | Crea un índice sobre `campo` (`email`, `direccion.ciudad` o `$.direccion.ciudad`). `unico` es `falso` por defecto. |
| `latinodb.eliminarIndice` | `db, coleccion, nombre` | `logico` | Elimina el índice indicado. `cierto` si existía. |
| `latinodb.indices` | `db, coleccion` | `lista` | Lista los índices como `{ nombre, expresion, unico }`. |

### 5.6 Transacciones (1)

| Función | Argumentos | Devuelve | Descripción |
|---|---|---|---|
| `latinodb.transaccion` | `db, funcion` | `cualquiera` | Ejecuta `funcion(db)` en una transacción ACID: `Commit` si termina bien y `Rollback` si lanza un error. Devuelve el valor retornado por la función. No se permiten transacciones anidadas. |

### 5.7 FileStorage (5)

| Función | Argumentos | Devuelve | Descripción |
|---|---|---|---|
| `latinodb.guardarArchivo` | `db, idArchivo, rutaLocal, [metadatos]` | `diccionario` | Sube un archivo físico al FileStorage (`_files`/`_chunks`) con metadatos opcionales. Devuelve `{ id, nombre, tamanoBytes, mime, fecha, metadatos }`. |
| `latinodb.leerArchivo` | `db, idArchivo, rutaDestino` | `diccionario` | Descarga un archivo a `rutaDestino` (crea la carpeta padre si no existe y borra el archivo parcial si falla). Devuelve `{ id, ruta, tamanoBytes }`. |
| `latinodb.listarArchivos` | `db, [prefijo]` | `lista` | Metadatos de los archivos almacenados, opcionalmente filtrados por prefijo de identificador. |
| `latinodb.existeArchivo` | `db, idArchivo` | `logico` | `cierto` si existe el archivo en el FileStorage. |
| `latinodb.eliminarArchivo` | `db, idArchivo` | `logico` | Elimina el archivo del FileStorage. `cierto` si existía. |

### 5.8 Utilidades (2)

| Función | Argumentos | Devuelve | Descripción |
|---|---|---|---|
| `latinodb.nuevoId` | — | `cadena` | Genera un nuevo `ObjectId` como cadena hexadecimal de 24 caracteres en minúsculas. |
| `latinodb.creditos` | — | `diccionario` | Atribución y versiones del plugin y del motor LiteDB (`plugin`, `version`, `motor`, `versionMotor`, `licencia`, `notaSeguridad`, ...). |

## 6. Compilación y pruebas

Requisitos:

- .NET SDK `10.0.100` (fijado en `global.json`, `rollForward: latestMinor`).
- `Latino.Core.dll` de **Latino.NET v1.0.81** en `runtime/lib/` (o `-p:LatinoCorePath=<ruta>`).
- Opcional para E2E: `probar.dll` v1.0.0 en `runtime/lib/` y el ejecutable `runtime/latino(.exe)`.

```bash
# Compilar y probar (xUnit, 79 pruebas)
dotnet build Latino.LatinoDB.slnx -c Release
dotnet test Latino.LatinoDB.slnx -c Release --no-build

# Pruebas E2E reales con probar.dll v1.0.0:
# copiar latinodb.dll y LiteDB.dll (SIN Latino.Core.dll) junto a pruebas/probar_latinodb.lat
cp src/Latino.LatinoDB/bin/Release/net10.0/latinodb.dll pruebas/
cp src/Latino.LatinoDB/bin/Release/net10.0/LiteDB.dll pruebas/
./runtime/latino.exe pruebas/probar_latinodb.lat

# Empaquetado determinista (dist/stage, dist/final/latinodb-v1.0.0.zip, SHA256SUMS.txt)
dotnet run build_latinodb.cs
dotnet run build_latinodb.cs -- --core-path /ruta/a/Latino.Core.dll
```

El workflow [`.github/workflows/ci.yml`](.github/workflows/ci.yml) compila y ejecuta las pruebas en **Windows, Linux y macOS**, y el E2E con `probar.dll` en Windows y Linux.

## 7. Licencia y atribución

- **Latino.LatinoDB (`latinodb.dll`):** licencia **MIT**, `Copyright (c) 2026 Franklin A. Lara P.` — ver [`LICENSE`](LICENSE).
- **LiteDB 5.0.21:** licencia **MIT**, `Copyright (c) 2014-2022 Mauricio David` — <https://github.com/mbdavid/LiteDB> — <https://www.litedb.org/>. El texto íntegro se reproduce en [`THIRD-PARTY-NOTICES.txt`](THIRD-PARTY-NOTICES.txt), que se distribuye junto a `latinodb.dll` y `LiteDB.dll`.
- `latinodb.dll` **no expone** el cifrado nativo de LiteDB (AES-ECB sin autenticación); use `cripto.dll` (AES-256-GCM) para proteger datos en reposo.
