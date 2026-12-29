using System.Collections.Concurrent;
using System.Globalization;
using System.Text;
using Latino.Core.Runtime;
using Latino.Core.Types;
using LiteDB;

namespace Latino.LatinoDB;

/// <summary>
/// API pública del plugin latinodb.dll (31 funciones camelCase estrictas, ADR-008).
/// Envuelve LiteDB 5.0.21 sin exponer el cifrado nativo (SPEC §2.1) y serializa las
/// operaciones por conexión con un monitor dedicado (SPEC §2.3).
/// </summary>
public static class LatinoDBPlugin
{
    private const string MensajeCifrado =
        "El cifrado nativo de LiteDB está deshabilitado por motivos de seguridad (AES-ECB no autenticado). " +
        "Usa cripto.dll (AES-256-GCM) para proteger datos sensibles.";

    private const string MensajeSoloLectura = "La base de datos está abierta en modo solo lectura.";

    private const string MensajeClaveDuplicada =
        "Ya existe un documento con el mismo valor en un campo único o '_id'.";

    private const string MensajeDocumentoGrande =
        "El documento supera el límite máximo de 16 MB de LiteDB. Usa latinodb.guardarArchivo() para archivos grandes.";

    private const string FormatoFechaUtc = "yyyy-MM-dd'T'HH:mm:ss.fff'Z'";

    private static readonly string[] ClavesCifradoProhibidas =
    {
        "password", "pass", "pwd", "clave", "contrasena", "encryption", "cifrado"
    };

    private static readonly ConcurrentDictionary<string, DbEntry> _conexiones = new(StringComparer.Ordinal);

    // SPEC §2.3: comparador de rutas dependiente del sistema operativo.
    private static readonly ConcurrentDictionary<string, string> _rutasActivas =
        new(OperatingSystem.IsLinux() ? StringComparer.Ordinal : StringComparer.OrdinalIgnoreCase);

    private static long _secuenciaId;

    #region Modelo interno

    private sealed class DbEntry
    {
        public required string Id { get; init; }
        public required LiteDatabase Db { get; init; }
        public required string RutaNormalizada { get; init; }
        public required bool EsMemoria { get; init; }
        public required bool EsTemp { get; init; }
        public required bool SoloLectura { get; init; }
        public required string Modo { get; init; }
        public MemoryStream? FlujoMemoria { get; init; }
        public object SyncRoot { get; } = new();
        public bool Cerrada { get; set; }
        public int TransaccionActiva { get; set; }
    }

    #endregion

    #region Helpers de validación

    private static bool EsNulo(LatinoObject? valor) => valor is null || ReferenceEquals(valor, LatinoNull.Instance);

    private static void ValidarAridad(string fn, List<LatinoObject> args, int min, int max)
    {
        if (args.Count < min || args.Count > max)
            throw new RuntimeError(null!,
                $"latinodb.{fn}() acepta {(min == max ? $"exactamente {min}" : $"entre {min} y {max}")} " +
                $"argumento{(max == 1 ? "" : "s")} (se recibieron {args.Count}).");
    }

    private static RuntimeError ErrorTipo(string fn, string parametro, string esperado, LatinoObject? recibido) =>
        new(null!, $"latinodb.{fn}(): '{parametro}' debe ser {esperado} (se recibió {(recibido is null ? "nulo" : recibido.TypeName)}).");

    private static string ExigirCadena(string fn, string parametro, LatinoObject? valor, bool permitirNulo = false)
    {
        if (EsNulo(valor))
        {
            if (permitirNulo) return "";
            throw ErrorTipo(fn, parametro, "cadena", valor);
        }
        if (valor is not LatinoString s)
            throw ErrorTipo(fn, parametro, "cadena", valor);
        return s.Value;
    }

    private static bool ExigirLogico(string fn, string parametro, LatinoObject? valor)
    {
        if (valor is not LatinoBoolean b)
            throw ErrorTipo(fn, parametro, "logico", valor);
        return b.Value;
    }

    private static double ExigirNumero(string fn, string parametro, LatinoObject? valor)
    {
        if (valor is not LatinoNumber n)
            throw ErrorTipo(fn, parametro, "decimal", valor);
        return n.Value;
    }

    private static LatinoDictionary ExigirDiccionario(string fn, string parametro, LatinoObject? valor)
    {
        if (valor is not LatinoDictionary d)
            throw ErrorTipo(fn, parametro, "diccionario", valor);
        return d;
    }

    private static LatinoList ExigirLista(string fn, string parametro, LatinoObject? valor)
    {
        if (valor is not LatinoList l)
            throw ErrorTipo(fn, parametro, "lista", valor);
        return l;
    }

    private static string ExigirNombreColeccion(string fn, string parametro, LatinoObject? valor)
    {
        string nombre = ExigirCadena(fn, parametro, valor);
        if (string.IsNullOrWhiteSpace(nombre))
            throw new RuntimeError(null!, $"latinodb.{fn}(): '{parametro}' no puede estar vacío.");
        if (nombre[0] == '$')
            throw new RuntimeError(null!, $"latinodb.{fn}(): el nombre de colección '{nombre}' está reservado para colecciones del sistema.");
        if (nombre.IndexOf('\0') >= 0)
            throw new RuntimeError(null!, $"latinodb.{fn}(): '{parametro}' no puede contener el carácter nulo.");
        return nombre;
    }

    private static string ExigirTextoNoVacio(string fn, string parametro, LatinoObject? valor)
    {
        string texto = ExigirCadena(fn, parametro, valor);
        if (string.IsNullOrWhiteSpace(texto))
            throw new RuntimeError(null!, $"latinodb.{fn}(): '{parametro}' no puede estar vacío.");
        return texto;
    }

    private static int ExigirEnteroNoNegativo(string fn, string parametro, LatinoObject? valor)
    {
        double n = ExigirNumero(fn, parametro, valor);
        if (double.IsNaN(n) || double.IsInfinity(n) || n < 0 || n > int.MaxValue || Math.Truncate(n) != n)
            throw new RuntimeError(null!, $"latinodb.{fn}(): '{parametro}' debe ser un entero no negativo (se recibió {n.ToString("R", CultureInfo.InvariantCulture)}).");
        return (int)n;
    }

    /// <summary>Normaliza un nombre de clave: sin acentos, en minúsculas y solo alfanumérico.</summary>
    private static string NormalizarClave(string clave)
    {
        var sb = new StringBuilder(clave.Length);
        foreach (char c in clave.Normalize(NormalizationForm.FormD))
        {
            if (CharUnicodeInfo.GetUnicodeCategory(c) == UnicodeCategory.NonSpacingMark)
                continue;
            if (char.IsLetterOrDigit(c))
                sb.Append(char.ToLowerInvariant(c));
        }
        return sb.ToString();
    }

    private static bool EsClaveCifrado(string claveNormalizada)
    {
        foreach (string prohibida in ClavesCifradoProhibidas)
        {
            if (claveNormalizada == prohibida)
                return true;
        }
        return claveNormalizada.Contains("password", StringComparison.Ordinal)
            || claveNormalizada.Contains("passwd", StringComparison.Ordinal)
            || claveNormalizada.Contains("contrasena", StringComparison.Ordinal)
            || claveNormalizada.Contains("encrypt", StringComparison.Ordinal)
            || claveNormalizada.Contains("cifrad", StringComparison.Ordinal);
    }

    /// <summary>
    /// Convierte un diccionario de parámetros de Latino.NET en el BsonDocument que espera LiteDB.
    /// Se acepta tanto "min" como "@min" como nombre de parámetro.
    /// </summary>
    private static BsonDocument ParametrosABson(string fn, LatinoObject? valor)
    {
        if (EsNulo(valor)) return new BsonDocument();
        var dic = ExigirDiccionario(fn, "parametros", valor);
        var documento = new BsonDocument();
        foreach (var par in dic.Pairs)
        {
            if (par.Key is not LatinoString claveLatina)
                throw new RuntimeError(null!, $"latinodb.{fn}(): las claves de 'parametros' deben ser cadenas (se recibió '{par.Key.TypeName}').");
            string clave = claveLatina.Value;
            if (clave.Length == 0)
                throw new RuntimeError(null!, $"latinodb.{fn}(): las claves de 'parametros' no pueden estar vacías.");
            if (clave[0] == '@')
                clave = clave[1..];
            if (clave.Length == 0)
                throw new RuntimeError(null!, $"latinodb.{fn}(): nombre de parámetro inválido '@'.");
            documento[clave] = BsonConverter.ToBson(par.Value);
        }
        return documento;
    }

    /// <summary>Convierte un campo ("email", "direccion.ciudad" o "$.direccion.ciudad") en expresión BsonExpression.</summary>
    private static BsonExpression ExpresionDeCampo(string campo)
    {
        string texto = campo.Trim();
        if (texto.Length == 0)
            throw new RuntimeError(null!, "El campo o expresión no puede estar vacío.");
        if (texto[0] != '$' && !texto.Contains('('))
            texto = "$." + texto;
        return BsonExpression.Create(texto);
    }

    private static LatinoDictionary NuevoDiccionario() =>
        new(new Dictionary<LatinoObject, LatinoObject>(LatinoObjectComparer.Instance), false);

    private static LatinoDictionary DiccionarioDe(params (string Clave, LatinoObject Valor)[] pares)
    {
        var dic = NuevoDiccionario();
        foreach (var (clave, valor) in pares)
            dic.Pairs[new LatinoString(clave)] = valor;
        return dic;
    }

    #endregion

    #region Helpers de conexión, errores y bloqueo

    private static string VersionMotor =>
        typeof(LiteDatabase).Assembly.GetName().Version?.ToString(3) ?? "5.0.21";

    private static DbEntry ObtenerEntrada(string id)
    {
        if (!_conexiones.TryGetValue(id, out var entry) || entry.Cerrada)
            throw new RuntimeError(null!, $"Conexión inválida o ya cerrada: '{id}'.");
        return entry;
    }

    private static void ExigirEscritura(DbEntry entry)
    {
        if (entry.SoloLectura)
            throw new RuntimeError(null!, MensajeSoloLectura);
    }

    private static RuntimeError TraducirLite(LiteException ex)
    {
        string mensaje = ex.Message ?? "";
        if (ex.ErrorCode == LiteException.INDEX_DUPLICATE_KEY || ex.ErrorCode == 110)
            return new RuntimeError(null!, MensajeClaveDuplicada);
        if (mensaje.Contains("Document size exceed", StringComparison.OrdinalIgnoreCase)
            || mensaje.Contains("document size", StringComparison.OrdinalIgnoreCase)
            || mensaje.Contains("16 MB", StringComparison.OrdinalIgnoreCase))
            return new RuntimeError(null!, MensajeDocumentoGrande);
        if (ex.ErrorCode == LiteException.INVALID_PASSWORD || ex.ErrorCode == LiteException.NOT_ENCRYPTED)
            return new RuntimeError(null!, MensajeCifrado);
        if (mensaje.Contains("read-only", StringComparison.OrdinalIgnoreCase)
            || mensaje.Contains("readonly", StringComparison.OrdinalIgnoreCase))
            return new RuntimeError(null!, MensajeSoloLectura);
        if (ex.ErrorCode == LiteException.COLLECTION_NOT_FOUND)
            return new RuntimeError(null!, $"La colección no existe: {mensaje}");
        if (ex.ErrorCode == LiteException.INDEX_NOT_FOUND)
            return new RuntimeError(null!, $"El índice no existe: {mensaje}");
        if (ex.ErrorCode == LiteException.INVALID_COLLECTION_NAME
            || ex.ErrorCode == LiteException.ALREADY_EXISTS_COLLECTION_NAME)
            return new RuntimeError(null!, $"Nombre de colección inválido o ya existente: {mensaje}");
        if (ex.ErrorCode == LiteException.INVALID_EXPRESSION_TYPE
            || ex.ErrorCode == LiteException.UNEXPECTED_TOKEN
            || ex.ErrorCode == LiteException.INVALID_FORMAT)
            return new RuntimeError(null!, $"Expresión o consulta inválida: {mensaje}");
        return new RuntimeError(null!, $"Error de LiteDB ({ex.ErrorCode}): {mensaje}");
    }

    /// <summary>
    /// Serializa una operación sobre la conexión (SPEC §2.3), verifica que siga abierta y
    /// traduce cualquier fallo de LiteDB o de E/S a RuntimeError en español.
    /// </summary>
    private static LatinoObject ConBloqueo(DbEntry entry, Func<LatinoObject> accion)
    {
        lock (entry.SyncRoot)
        {
            if (entry.Cerrada)
                throw new RuntimeError(null!, $"Conexión inválida o ya cerrada: '{entry.Id}'.");
            try
            {
                return accion();
            }
            catch (RuntimeError)
            {
                throw;
            }
            catch (LiteException ex)
            {
                throw TraducirLite(ex);
            }
            catch (IOException ex)
            {
                throw entry.SoloLectura
                    ? new RuntimeError(null!, MensajeSoloLectura)
                    : new RuntimeError(null!, $"Error de entrada/salida: {ex.Message}");
            }
            catch (UnauthorizedAccessException ex)
            {
                throw new RuntimeError(null!, $"Sin permisos para acceder al archivo: {ex.Message}");
            }
            catch (ObjectDisposedException ex)
            {
                throw new RuntimeError(null!, $"La conexión ya fue cerrada: {ex.Message}");
            }
            catch (ArgumentException ex)
            {
                throw new RuntimeError(null!, $"Argumento o expresión inválida: {ex.Message}");
            }
            catch (FormatException ex)
            {
                throw new RuntimeError(null!, $"Formato inválido: {ex.Message}");
            }
            catch (InvalidOperationException ex)
            {
                throw new RuntimeError(null!, $"Operación no válida: {ex.Message}");
            }
        }
    }

    private static List<string> NombresColeccionesUsuario(LiteDatabase db)
    {
        var nombres = new List<string>();
        foreach (string nombre in db.GetCollectionNames())
        {
            if (nombre.StartsWith('$')) continue;
            if (nombre == "_files" || nombre == "_chunks") continue;
            nombres.Add(nombre);
        }
        return nombres;
    }

    #endregion

    #region 1. Conexión y Mantenimiento (5)

    [LatinoExtension("latinodb.conectar",
        Args = "ruta, [opciones]",
        Help = "Abre o crea una base de datos LiteDB en la ruta indicada (archivo .db, ':memory:' o ':temp:'). " +
               "Opciones (whitelist): soloLectura, modo ('directo'|'compartido'), limiteMb, inicialMb, autoReconstruir, actualizar, colacion. " +
               "No permite cifrado nativo ni ';' en la ruta.",
        Returns = "cadena")]
    public static LatinoObject Conectar(List<LatinoObject> args)
    {
        ValidarAridad("conectar", args, 1, 2);

        string ruta = ExigirCadena("conectar", "ruta", args[0]);
        if (string.IsNullOrWhiteSpace(ruta))
            throw new RuntimeError(null!, "latinodb.conectar(): 'ruta' no puede estar vacía.");
        if (ruta.IndexOf(';') >= 0)
            throw new RuntimeError(null!,
                "La ruta no puede contener ';' porque se interpretaría como cadena de conexión con opciones. " + MensajeCifrado);

        bool soloLectura = false;
        string modo = "directo";
        ConnectionType conexion = ConnectionType.Direct;
        double? limiteMb = null;
        double? inicialMb = null;
        bool autoReconstruir = false;
        bool actualizar = false;
        string? colacion = null;

        if (args.Count == 2 && !EsNulo(args[1]))
        {
            var opciones = ExigirDiccionario("conectar", "opciones", args[1]);
            foreach (var par in opciones.Pairs)
            {
                if (par.Key is not LatinoString claveLatina)
                    throw new RuntimeError(null!, "latinodb.conectar(): las claves de 'opciones' deben ser cadenas.");
                string claveOriginal = claveLatina.Value;
                string clave = NormalizarClave(claveOriginal);

                if (EsClaveCifrado(clave))
                    throw new RuntimeError(null!, $"La opción '{claveOriginal}' no está permitida. {MensajeCifrado}");

                switch (clave)
                {
                    case "sololectura":
                        soloLectura = ExigirLogico("conectar", "soloLectura", par.Value);
                        break;
                    case "modo":
                    {
                        string valor = NormalizarClave(ExigirCadena("conectar", "modo", par.Value));
                        if (valor == "directo")
                        {
                            modo = "directo";
                            conexion = ConnectionType.Direct;
                        }
                        else if (valor == "compartido")
                        {
                            modo = "compartido";
                            conexion = ConnectionType.Shared;
                        }
                        else
                        {
                            throw new RuntimeError(null!, $"latinodb.conectar(): 'modo' debe ser 'directo' o 'compartido' (se recibió '{valor}').");
                        }
                        break;
                    }
                    case "limitemb":
                    {
                        double mb = ExigirNumero("conectar", "limiteMb", par.Value);
                        if (double.IsNaN(mb) || double.IsInfinity(mb) || mb <= 0)
                            throw new RuntimeError(null!, "latinodb.conectar(): 'limiteMb' debe ser un número mayor que 0.");
                        limiteMb = mb;
                        break;
                    }
                    case "inicialmb":
                    {
                        double mb = ExigirNumero("conectar", "inicialMb", par.Value);
                        if (double.IsNaN(mb) || double.IsInfinity(mb) || mb < 0)
                            throw new RuntimeError(null!, "latinodb.conectar(): 'inicialMb' debe ser un número mayor o igual que 0.");
                        inicialMb = mb;
                        break;
                    }
                    case "autoreconstruir":
                        autoReconstruir = ExigirLogico("conectar", "autoReconstruir", par.Value);
                        break;
                    case "actualizar":
                        actualizar = ExigirLogico("conectar", "actualizar", par.Value);
                        break;
                    case "colacion":
                        colacion = ExigirTextoNoVacio("conectar", "colacion", par.Value);
                        break;
                    default:
                        throw new RuntimeError(null!,
                            $"latinodb.conectar(): opción desconocida '{claveOriginal}'. " +
                            "Opciones válidas: soloLectura, modo, limiteMb, inicialMb, autoReconstruir, actualizar, colacion.");
                }
            }
        }

        // LiteDB 5.0.21 no permite aplicar PRAGMA LIMIT_SIZE en modo solo lectura: el intento lanza
        // FileNotFoundException sobre el archivo -log.db y deja el motor inconsistente para lecturas
        // posteriores. Por eso se rechaza de forma explícita y temprana (fail-fast).
        if (soloLectura && limiteMb.HasValue)
            throw new RuntimeError(null!, "latinodb.conectar(): 'limiteMb' no aplica en modo solo lectura.");

        bool esMemoria = string.Equals(ruta, ":memory:", StringComparison.Ordinal);
        bool esTemp = string.Equals(ruta, ":temp:", StringComparison.Ordinal);
        string rutaNormalizada;

        if (esMemoria)
        {
            rutaNormalizada = ":memory:";
        }
        else if (esTemp)
        {
            rutaNormalizada = ":temp:";
        }
        else
        {
            try
            {
                rutaNormalizada = Path.GetFullPath(ruta);
            }
            catch (Exception ex) when (ex is ArgumentException or NotSupportedException or PathTooLongException)
            {
                throw new RuntimeError(null!, $"latinodb.conectar(): ruta inválida '{ruta}': {ex.Message}");
            }

            if (soloLectura)
            {
                if (!File.Exists(rutaNormalizada))
                    throw new RuntimeError(null!, $"El archivo '{ruta}' no existe; no se puede abrir en modo solo lectura.");
            }
            else
            {
                string? directorio = Path.GetDirectoryName(rutaNormalizada);
                if (!string.IsNullOrEmpty(directorio) && !Directory.Exists(directorio))
                {
                    try
                    {
                        Directory.CreateDirectory(directorio);
                    }
                    catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
                    {
                        throw new RuntimeError(null!, $"No se pudo crear la carpeta '{directorio}': {ex.Message}");
                    }
                }
            }
        }

        string id = "db-" + Interlocked.Increment(ref _secuenciaId).ToString(CultureInfo.InvariantCulture);
        bool reservada = false;

        if (!esMemoria && !esTemp)
        {
            if (!_rutasActivas.TryAdd(rutaNormalizada, id))
            {
                string idExistente = _rutasActivas.TryGetValue(rutaNormalizada, out var existente) ? existente : "?";
                throw new RuntimeError(null!,
                    $"El archivo '{Path.GetFileName(rutaNormalizada)}' ya tiene una conexión abierta (ID: {idExistente}). " +
                    "Ciérrala antes de volver a abrirlo.");
            }
            reservada = true;
        }

        LiteDatabase? db = null;
        MemoryStream? flujoMemoria = null;
        try
        {
            if (esMemoria)
            {
                flujoMemoria = new MemoryStream();
                db = new LiteDatabase(flujoMemoria, null!, null!);
            }
            else
            {
                var cs = new ConnectionString
                {
                    Filename = esTemp ? ":temp:" : rutaNormalizada,
                    Connection = conexion,
                    ReadOnly = soloLectura,
                    Upgrade = actualizar,
                    AutoRebuild = autoReconstruir,
                    InitialSize = inicialMb.HasValue ? (long)Math.Round(inicialMb.Value * 1024d * 1024d) : 0L
                };
                if (colacion is not null)
                    cs.Collation = new Collation(colacion);
                db = new LiteDatabase(cs);
            }

            if (limiteMb.HasValue && !soloLectura)
                db.Pragma("LIMIT_SIZE", (long)Math.Round(limiteMb.Value * 1024d * 1024d));
        }
        catch (Exception ex)
        {
            try { db?.Dispose(); } catch { /* mejor esfuerzo */ }
            try { flujoMemoria?.Dispose(); } catch { /* mejor esfuerzo */ }
            if (reservada) _rutasActivas.TryRemove(rutaNormalizada, out _);

            if (ex is RuntimeError) throw;
            if (ex is LiteException le) throw TraducirLite(le);
            if (ex is ArgumentException ae) throw new RuntimeError(null!, $"latinodb.conectar(): opción inválida: {ae.Message}");
            if (ex is IOException io) throw new RuntimeError(null!, $"Error de entrada/salida al abrir '{ruta}': {io.Message}");
            if (ex is UnauthorizedAccessException ua) throw new RuntimeError(null!, $"Sin permisos para abrir '{ruta}': {ua.Message}");
            throw new RuntimeError(null!, $"No se pudo abrir la base de datos '{ruta}': {ex.Message}");
        }

        var entry = new DbEntry
        {
            Id = id,
            Db = db,
            RutaNormalizada = rutaNormalizada,
            EsMemoria = esMemoria,
            EsTemp = esTemp,
            SoloLectura = soloLectura,
            Modo = modo,
            FlujoMemoria = flujoMemoria
        };
        _conexiones[id] = entry;
        return new LatinoString(id);
    }

    [LatinoExtension("latinodb.cerrar",
        Args = "db",
        Help = "Cierra la conexión indicada, libera la base de datos y su ruta. Devuelve falso si la conexión no existía o ya estaba cerrada.",
        Returns = "logico")]
    public static LatinoObject Cerrar(List<LatinoObject> args)
    {
        ValidarAridad("cerrar", args, 1, 1);
        string id = ExigirCadena("cerrar", "db", args[0]);

        if (!_conexiones.TryRemove(id, out var entry))
            return new LatinoBoolean(false);

        try
        {
            lock (entry.SyncRoot)
            {
                if (entry.Cerrada) return new LatinoBoolean(false);
                entry.Cerrada = true;
                try
                {
                    entry.Db.Dispose();
                }
                finally
                {
                    entry.FlujoMemoria?.Dispose();
                }
            }
            return new LatinoBoolean(true);
        }
        catch (LiteException ex)
        {
            throw TraducirLite(ex);
        }
        catch (IOException ex)
        {
            throw new RuntimeError(null!, $"Error de entrada/salida al cerrar la base de datos: {ex.Message}");
        }
        finally
        {
            if (!entry.EsMemoria && !entry.EsTemp)
                _rutasActivas.TryRemove(entry.RutaNormalizada, out _);
        }
    }

    [LatinoExtension("latinodb.info",
        Args = "db",
        Help = "Devuelve los metadatos de la conexión: ruta, esMemoria, soloLectura, tamanoBytes, colecciones, totalColecciones, versionMotor y modo.",
        Returns = "diccionario")]
    public static LatinoObject Info(List<LatinoObject> args)
    {
        ValidarAridad("info", args, 1, 1);
        var entry = ObtenerEntrada(ExigirCadena("info", "db", args[0]));

        return ConBloqueo(entry, () =>
        {
            long tamano = 0;
            if (entry.EsMemoria)
            {
                tamano = entry.FlujoMemoria?.Length ?? 0;
            }
            else if (!entry.EsTemp)
            {
                try
                {
                    var fi = new FileInfo(entry.RutaNormalizada);
                    tamano = fi.Exists ? fi.Length : 0;
                }
                catch (IOException)
                {
                    tamano = 0;
                }
            }

            var nombres = NombresColeccionesUsuario(entry.Db);
            var lista = new List<LatinoObject>(nombres.Count);
            foreach (string nombre in nombres)
                lista.Add(new LatinoString(nombre));

            return DiccionarioDe(
                ("ruta", new LatinoString(entry.RutaNormalizada)),
                ("esMemoria", new LatinoBoolean(entry.EsMemoria)),
                ("soloLectura", new LatinoBoolean(entry.SoloLectura)),
                ("tamanoBytes", new LatinoNumber(tamano)),
                ("colecciones", new LatinoList(lista)),
                ("totalColecciones", new LatinoNumber(nombres.Count)),
                ("versionMotor", new LatinoString(VersionMotor)),
                ("modo", new LatinoString(entry.Modo)));
        });
    }

    [LatinoExtension("latinodb.checkpoint",
        Args = "db",
        Help = "Vuelca el WAL al archivo principal de la base de datos. Falla en modo solo lectura, en ':memory:' o dentro de una transacción.",
        Returns = "logico")]
    public static LatinoObject Checkpoint(List<LatinoObject> args)
    {
        ValidarAridad("checkpoint", args, 1, 1);
        var entry = ObtenerEntrada(ExigirCadena("checkpoint", "db", args[0]));

        return ConBloqueo(entry, () =>
        {
            ExigirEscritura(entry);
            if (entry.TransaccionActiva > 0)
                throw new RuntimeError(null!, "No se puede ejecutar 'checkpoint' dentro de una transacción activa.");
            if (entry.EsMemoria)
                throw new RuntimeError(null!, "No se puede ejecutar 'checkpoint' sobre una base de datos en memoria (':memory:').");
            entry.Db.Checkpoint();
            return new LatinoBoolean(true);
        });
    }

    [LatinoExtension("latinodb.reconstruir",
        Args = "db",
        Help = "Compacta la base de datos y reconstruye índices y páginas. Falla en modo solo lectura, en ':memory:' o dentro de una transacción.",
        Returns = "logico")]
    public static LatinoObject Reconstruir(List<LatinoObject> args)
    {
        ValidarAridad("reconstruir", args, 1, 1);
        var entry = ObtenerEntrada(ExigirCadena("reconstruir", "db", args[0]));

        return ConBloqueo(entry, () =>
        {
            ExigirEscritura(entry);
            if (entry.TransaccionActiva > 0)
                throw new RuntimeError(null!, "No se puede ejecutar 'reconstruir' dentro de una transacción activa.");
            if (entry.EsMemoria)
                throw new RuntimeError(null!, "No se puede ejecutar 'reconstruir' sobre una base de datos en memoria (':memory:').");
            entry.Db.Rebuild();
            return new LatinoBoolean(true);
        });
    }

    #endregion

    #region 2. Colecciones (4)

    [LatinoExtension("latinodb.colecciones",
        Args = "db",
        Help = "Lista los nombres de las colecciones de usuario de la base de datos (excluye colecciones internas del sistema).",
        Returns = "lista")]
    public static LatinoObject Colecciones(List<LatinoObject> args)
    {
        ValidarAridad("colecciones", args, 1, 1);
        var entry = ObtenerEntrada(ExigirCadena("colecciones", "db", args[0]));

        return ConBloqueo(entry, () =>
        {
            var nombres = NombresColeccionesUsuario(entry.Db);
            var lista = new List<LatinoObject>(nombres.Count);
            foreach (string nombre in nombres)
                lista.Add(new LatinoString(nombre));
            return new LatinoList(lista);
        });
    }

    [LatinoExtension("latinodb.existeColeccion",
        Args = "db, coleccion",
        Help = "Devuelve cierto si la colección indicada existe en la base de datos.",
        Returns = "logico")]
    public static LatinoObject ExisteColeccion(List<LatinoObject> args)
    {
        ValidarAridad("existeColeccion", args, 2, 2);
        var entry = ObtenerEntrada(ExigirCadena("existeColeccion", "db", args[0]));
        string coleccion = ExigirNombreColeccion("existeColeccion", "coleccion", args[1]);

        return ConBloqueo(entry, () => new LatinoBoolean(entry.Db.CollectionExists(coleccion)));
    }

    [LatinoExtension("latinodb.eliminarColeccion",
        Args = "db, coleccion",
        Help = "Elimina la colección indicada y todos sus documentos e índices. Devuelve cierto si la colección existía.",
        Returns = "logico")]
    public static LatinoObject EliminarColeccion(List<LatinoObject> args)
    {
        ValidarAridad("eliminarColeccion", args, 2, 2);
        var entry = ObtenerEntrada(ExigirCadena("eliminarColeccion", "db", args[0]));
        string coleccion = ExigirNombreColeccion("eliminarColeccion", "coleccion", args[1]);

        return ConBloqueo(entry, () =>
        {
            ExigirEscritura(entry);
            return new LatinoBoolean(entry.Db.DropCollection(coleccion));
        });
    }

    [LatinoExtension("latinodb.renombrarColeccion",
        Args = "db, origen, destino",
        Help = "Renombra la colección 'origen' a 'destino'. Devuelve cierto si la operación se realizó.",
        Returns = "logico")]
    public static LatinoObject RenombrarColeccion(List<LatinoObject> args)
    {
        ValidarAridad("renombrarColeccion", args, 3, 3);
        var entry = ObtenerEntrada(ExigirCadena("renombrarColeccion", "db", args[0]));
        string origen = ExigirNombreColeccion("renombrarColeccion", "origen", args[1]);
        string destino = ExigirNombreColeccion("renombrarColeccion", "destino", args[2]);

        return ConBloqueo(entry, () =>
        {
            ExigirEscritura(entry);
            return new LatinoBoolean(entry.Db.RenameCollection(origen, destino));
        });
    }

    #endregion

    #region 3. CRUD de Documentos (8)

    [LatinoExtension("latinodb.insertar",
        Args = "db, coleccion, doc",
        Help = "Inserta un diccionario en la colección. Si 'doc' omite '_id' o lo pone en nulo, asigna un ObjectId hexadecimal de 24 caracteres. " +
               "No modifica el diccionario original. Devuelve el '_id' almacenado.",
        Returns = "cadena | decimal")]
    public static LatinoObject Insertar(List<LatinoObject> args)
    {
        ValidarAridad("insertar", args, 3, 3);
        var entry = ObtenerEntrada(ExigirCadena("insertar", "db", args[0]));
        string coleccion = ExigirNombreColeccion("insertar", "coleccion", args[1]);
        var documento = ExigirDiccionario("insertar", "doc", args[2]);

        return ConBloqueo(entry, () =>
        {
            ExigirEscritura(entry);
            var bson = BsonConverter.ToBsonDocument(documento);
            if (!bson.TryGetValue("_id", out var idActual) || idActual.IsNull)
                bson["_id"] = new BsonValue(ObjectId.NewObjectId().ToString());

            entry.Db.GetCollection(coleccion).Insert(bson);
            return BsonConverter.FromBson(bson["_id"]);
        });
    }

    [LatinoExtension("latinodb.insertarVarios",
        Args = "db, coleccion, docs",
        Help = "Inserta en lote una lista de diccionarios. Asigna '_id' hexadecimal a los documentos que no lo traigan. " +
               "Devuelve la lista de '_id' generados o usados. No modifica los diccionarios originales.",
        Returns = "lista")]
    public static LatinoObject InsertarVarios(List<LatinoObject> args)
    {
        ValidarAridad("insertarVarios", args, 3, 3);
        var entry = ObtenerEntrada(ExigirCadena("insertarVarios", "db", args[0]));
        string coleccion = ExigirNombreColeccion("insertarVarios", "coleccion", args[1]);
        var documentos = ExigirLista("insertarVarios", "docs", args[2]);

        return ConBloqueo(entry, () =>
        {
            ExigirEscritura(entry);
            var bsonDocs = new List<BsonDocument>(documentos.Elements.Count);
            var ids = new List<LatinoObject>(documentos.Elements.Count);

            foreach (var elemento in documentos.Elements)
            {
                if (elemento is not LatinoDictionary dic)
                    throw new RuntimeError(null!,
                        $"latinodb.insertarVarios(): cada elemento de 'docs' debe ser diccionario (se recibió {elemento.TypeName}).");

                var bson = BsonConverter.ToBsonDocument(dic);
                if (!bson.TryGetValue("_id", out var idActual) || idActual.IsNull)
                    bson["_id"] = new BsonValue(ObjectId.NewObjectId().ToString());

                bsonDocs.Add(bson);
                ids.Add(BsonConverter.FromBson(bson["_id"]));
            }

            if (bsonDocs.Count > 0)
                entry.Db.GetCollection(coleccion).InsertBulk(bsonDocs);

            return new LatinoList(ids);
        });
    }

    [LatinoExtension("latinodb.obtener",
        Args = "db, coleccion, id",
        Help = "Busca un documento por '_id'. Si 'id' es una cadena hexadecimal de 24 caracteres y no hay coincidencia exacta, " +
               "reintenta como ObjectId (interoperabilidad con bases externas). Devuelve el diccionario o nulo si no existe.",
        Returns = "diccionario | nulo")]
    public static LatinoObject Obtener(List<LatinoObject> args)
    {
        ValidarAridad("obtener", args, 3, 3);
        var entry = ObtenerEntrada(ExigirCadena("obtener", "db", args[0]));
        string coleccion = ExigirNombreColeccion("obtener", "coleccion", args[1]);
        if (EsNulo(args[2]))
            return LatinoNull.Instance;

        return ConBloqueo(entry, () =>
        {
            var col = entry.Db.GetCollection(coleccion);
            var bsonId = BsonConverter.ToBson(args[2]);
            var encontrado = col.FindById(bsonId);
            if (encontrado is null && args[2] is LatinoString texto && BsonConverter.TryParseObjectId(texto.Value, out var objectId))
                encontrado = col.FindById(new BsonValue(objectId));

            return encontrado is null ? LatinoNull.Instance : BsonConverter.FromBsonDocument(encontrado);
        });
    }

    [LatinoExtension("latinodb.actualizar",
        Args = "db, coleccion, doc",
        Help = "Reemplaza el documento existente cuyo '_id' coincide con el de 'doc'. Requiere '_id' no nulo. Devuelve falso si no existía.",
        Returns = "logico")]
    public static LatinoObject Actualizar(List<LatinoObject> args)
    {
        ValidarAridad("actualizar", args, 3, 3);
        var entry = ObtenerEntrada(ExigirCadena("actualizar", "db", args[0]));
        string coleccion = ExigirNombreColeccion("actualizar", "coleccion", args[1]);
        var documento = ExigirDiccionario("actualizar", "doc", args[2]);

        return ConBloqueo(entry, () =>
        {
            ExigirEscritura(entry);
            var bson = BsonConverter.ToBsonDocument(documento);
            if (!bson.TryGetValue("_id", out var idActual) || idActual.IsNull)
                throw new RuntimeError(null!, "latinodb.actualizar(): el documento debe incluir '_id' no nulo.");

            return new LatinoBoolean(entry.Db.GetCollection(coleccion).Update(bson));
        });
    }

    [LatinoExtension("latinodb.guardar",
        Args = "db, coleccion, doc",
        Help = "Inserta o actualiza (upsert) el documento según exista o no su '_id'. Si falta '_id' se genera uno hexadecimal. " +
               "Devuelve cierto si insertó y falso si actualizó.",
        Returns = "logico")]
    public static LatinoObject Guardar(List<LatinoObject> args)
    {
        ValidarAridad("guardar", args, 3, 3);
        var entry = ObtenerEntrada(ExigirCadena("guardar", "db", args[0]));
        string coleccion = ExigirNombreColeccion("guardar", "coleccion", args[1]);
        var documento = ExigirDiccionario("guardar", "doc", args[2]);

        return ConBloqueo(entry, () =>
        {
            ExigirEscritura(entry);
            var bson = BsonConverter.ToBsonDocument(documento);
            if (!bson.TryGetValue("_id", out var idActual) || idActual.IsNull)
                bson["_id"] = new BsonValue(ObjectId.NewObjectId().ToString());

            return new LatinoBoolean(entry.Db.GetCollection(coleccion).Upsert(bson));
        });
    }

    [LatinoExtension("latinodb.eliminar",
        Args = "db, coleccion, id",
        Help = "Elimina el documento con el '_id' indicado (con reintento como ObjectId hexadecimal de 24 caracteres). Devuelve cierto si eliminó.",
        Returns = "logico")]
    public static LatinoObject Eliminar(List<LatinoObject> args)
    {
        ValidarAridad("eliminar", args, 3, 3);
        var entry = ObtenerEntrada(ExigirCadena("eliminar", "db", args[0]));
        string coleccion = ExigirNombreColeccion("eliminar", "coleccion", args[1]);
        if (EsNulo(args[2]))
            return new LatinoBoolean(false);

        return ConBloqueo(entry, () =>
        {
            ExigirEscritura(entry);
            var col = entry.Db.GetCollection(coleccion);
            var bsonId = BsonConverter.ToBson(args[2]);
            bool eliminado = col.Delete(bsonId);
            if (!eliminado && args[2] is LatinoString texto && BsonConverter.TryParseObjectId(texto.Value, out var objectId))
                eliminado = col.Delete(new BsonValue(objectId));
            return new LatinoBoolean(eliminado);
        });
    }

    [LatinoExtension("latinodb.eliminarDonde",
        Args = "db, coleccion, filtro, [parametros]",
        Help = "Elimina los documentos que cumplen la expresión BsonExpression 'filtro' (p. ej. '$.edad < @max'). " +
               "Rechaza filtros vacíos o nulos para evitar borrados masivos accidentales. Devuelve la cantidad eliminada.",
        Returns = "decimal")]
    public static LatinoObject EliminarDonde(List<LatinoObject> args)
    {
        ValidarAridad("eliminarDonde", args, 3, 4);
        var entry = ObtenerEntrada(ExigirCadena("eliminarDonde", "db", args[0]));
        string coleccion = ExigirNombreColeccion("eliminarDonde", "coleccion", args[1]);
        string filtro = ExigirCadena("eliminarDonde", "filtro", args[2]);
        if (string.IsNullOrWhiteSpace(filtro))
            throw new RuntimeError(null!,
                "latinodb.eliminarDonde(): 'filtro' no puede estar vacío ni nulo (usa latinodb.eliminarColeccion() para borrar toda la colección).");

        var parametros = args.Count == 4 ? ParametrosABson("eliminarDonde", args[3]) : new BsonDocument();

        return ConBloqueo(entry, () =>
        {
            ExigirEscritura(entry);
            var expresion = BsonExpression.Create(filtro, parametros);
            int eliminados = entry.Db.GetCollection(coleccion).DeleteMany(expresion);
            return new LatinoNumber(eliminados);
        });
    }

    [LatinoExtension("latinodb.contar",
        Args = "db, coleccion, [filtro], [parametros]",
        Help = "Cuenta los documentos de la colección, opcionalmente filtrando con una expresión BsonExpression parametrizada.",
        Returns = "decimal")]
    public static LatinoObject Contar(List<LatinoObject> args)
    {
        ValidarAridad("contar", args, 2, 4);
        var entry = ObtenerEntrada(ExigirCadena("contar", "db", args[0]));
        string coleccion = ExigirNombreColeccion("contar", "coleccion", args[1]);

        string? filtro = null;
        if (args.Count >= 3 && !EsNulo(args[2]))
        {
            filtro = ExigirCadena("contar", "filtro", args[2]);
            if (string.IsNullOrWhiteSpace(filtro)) filtro = null;
        }
        var parametros = args.Count == 4 ? ParametrosABson("contar", args[3]) : new BsonDocument();

        return ConBloqueo(entry, () =>
        {
            var col = entry.Db.GetCollection(coleccion);
            int total = filtro is null ? col.Count() : col.Count(BsonExpression.Create(filtro, parametros));
            return new LatinoNumber(total);
        });
    }

    #endregion

    #region 4. Consultas, Índices y LiteSQL (6)

    [LatinoExtension("latinodb.buscar",
        Args = "db, coleccion, [filtro], [opciones]",
        Help = "Consulta documentos. 'filtro' es una expresión BsonExpression (ej. '$.edad >= @min') o nulo/vacío. " +
               "'opciones': { parametros, ordenar, desc, saltar, limite }.",
        Returns = "lista")]
    public static LatinoObject Buscar(List<LatinoObject> args)
    {
        ValidarAridad("buscar", args, 2, 4);
        var entry = ObtenerEntrada(ExigirCadena("buscar", "db", args[0]));
        string coleccion = ExigirNombreColeccion("buscar", "coleccion", args[1]);

        string? filtro = null;
        if (args.Count >= 3 && !EsNulo(args[2]))
        {
            filtro = ExigirCadena("buscar", "filtro", args[2]);
            if (string.IsNullOrWhiteSpace(filtro)) filtro = null;
        }

        BsonDocument parametros = new();
        string? ordenar = null;
        bool desc = false;
        int saltar = 0;
        int? limite = null;

        if (args.Count == 4 && !EsNulo(args[3]))
        {
            var opciones = ExigirDiccionario("buscar", "opciones", args[3]);
            foreach (var par in opciones.Pairs)
            {
                if (par.Key is not LatinoString claveLatina)
                    throw new RuntimeError(null!, "latinodb.buscar(): las claves de 'opciones' deben ser cadenas.");
                string claveOriginal = claveLatina.Value;
                switch (NormalizarClave(claveOriginal))
                {
                    case "parametros":
                        parametros = ParametrosABson("buscar", par.Value);
                        break;
                    case "ordenar":
                        if (!EsNulo(par.Value))
                            ordenar = ExigirTextoNoVacio("buscar", "ordenar", par.Value);
                        break;
                    case "desc":
                        desc = ExigirLogico("buscar", "desc", par.Value);
                        break;
                    case "saltar":
                        saltar = ExigirEnteroNoNegativo("buscar", "saltar", par.Value);
                        break;
                    case "limite":
                        limite = ExigirEnteroNoNegativo("buscar", "limite", par.Value);
                        break;
                    default:
                        throw new RuntimeError(null!,
                            $"latinodb.buscar(): opción desconocida '{claveOriginal}'. Opciones válidas: parametros, ordenar, desc, saltar, limite.");
                }
            }
        }

        return ConBloqueo(entry, () =>
        {
            // limite: 0 significa "ningún documento" (no "sin límite"); se responde sin consultar LiteDB.
            if (limite == 0)
                return new LatinoList(new List<LatinoObject>());

            var col = entry.Db.GetCollection(coleccion);
            List<BsonDocument> documentos;

            bool usarConsulta = ordenar is not null || saltar > 0 || limite is not null;
            if (usarConsulta)
            {
                var consulta = col.Query();
                if (filtro is not null)
                    consulta = consulta.Where(BsonExpression.Create(filtro, parametros));
                if (ordenar is not null)
                    consulta = consulta.OrderBy(ExpresionDeCampo(ordenar), desc ? -1 : 1);

                ILiteQueryableResult<BsonDocument> resultadoConsulta = consulta;
                if (saltar > 0)
                    resultadoConsulta = resultadoConsulta.Skip(saltar);
                if (limite.HasValue && limite.Value > 0)
                    resultadoConsulta = resultadoConsulta.Limit(limite.Value);
                documentos = resultadoConsulta.ToList();
            }
            else
            {
                documentos = filtro is null
                    ? col.FindAll().ToList()
                    : col.Find(BsonExpression.Create(filtro, parametros)).ToList();
            }

            var resultado = new List<LatinoObject>(documentos.Count);
            foreach (var doc in documentos)
                resultado.Add(BsonConverter.FromBsonDocument(doc));
            return new LatinoList(resultado);
        });
    }

    [LatinoExtension("latinodb.buscarUno",
        Args = "db, coleccion, [filtro], [parametros]",
        Help = "Devuelve el primer documento que cumple el filtro opcional, o nulo si ninguno coincide.",
        Returns = "diccionario | nulo")]
    public static LatinoObject BuscarUno(List<LatinoObject> args)
    {
        ValidarAridad("buscarUno", args, 2, 4);
        var entry = ObtenerEntrada(ExigirCadena("buscarUno", "db", args[0]));
        string coleccion = ExigirNombreColeccion("buscarUno", "coleccion", args[1]);

        string? filtro = null;
        if (args.Count >= 3 && !EsNulo(args[2]))
        {
            filtro = ExigirCadena("buscarUno", "filtro", args[2]);
            if (string.IsNullOrWhiteSpace(filtro)) filtro = null;
        }
        var parametros = args.Count == 4 ? ParametrosABson("buscarUno", args[3]) : new BsonDocument();

        return ConBloqueo(entry, () =>
        {
            var col = entry.Db.GetCollection(coleccion);
            BsonDocument? encontrado = filtro is null
                ? col.FindAll().FirstOrDefault()
                : col.FindOne(BsonExpression.Create(filtro, parametros));
            return encontrado is null ? LatinoNull.Instance : BsonConverter.FromBsonDocument(encontrado);
        });
    }

    [LatinoExtension("latinodb.sql",
        Args = "db, consulta, [parametros]",
        Help = "Ejecuta un comando LiteSQL parametrizado y devuelve una lista con las filas resultantes. " +
               "El lector IBsonDataReader se libera inmediatamente después de materializar las filas.",
        Returns = "lista")]
    public static LatinoObject Sql(List<LatinoObject> args)
    {
        ValidarAridad("sql", args, 2, 3);
        var entry = ObtenerEntrada(ExigirCadena("sql", "db", args[0]));
        string consulta = ExigirTextoNoVacio("sql", "consulta", args[1]);
        var parametros = args.Count == 3 ? ParametrosABson("sql", args[2]) : new BsonDocument();

        return ConBloqueo(entry, () =>
        {
            // LiteDB 5.0.21 en modo ReadOnly deja el motor en estado inconsistente tras un intento de
            // escritura fallido (FileNotFoundException del archivo -log.db), por lo que las escrituras
            // se rechazan antes de tocar el motor.
            if (entry.SoloLectura && !EsComandoSoloLectura(consulta))
                throw new RuntimeError(null!, MensajeSoloLectura);

            var filas = new List<LatinoObject>();
            using (var reader = entry.Db.Execute(consulta, parametros))
            {
                while (reader.Read())
                    filas.Add(BsonConverter.FromBson(reader.Current));
            }
            return new LatinoList(filas);
        });
    }

    [LatinoExtension("latinodb.crearIndice",
        Args = "db, coleccion, campo, [unico]",
        Help = "Crea un índice sobre 'campo' (acepta 'email', 'direccion.ciudad' o '$.direccion.ciudad'). 'unico' es falso por defecto.",
        Returns = "logico")]
    public static LatinoObject CrearIndice(List<LatinoObject> args)
    {
        ValidarAridad("crearIndice", args, 3, 4);
        var entry = ObtenerEntrada(ExigirCadena("crearIndice", "db", args[0]));
        string coleccion = ExigirNombreColeccion("crearIndice", "coleccion", args[1]);
        string campo = ExigirTextoNoVacio("crearIndice", "campo", args[2]);
        bool unico = args.Count == 4 && !EsNulo(args[3]) && ExigirLogico("crearIndice", "unico", args[3]);

        return ConBloqueo(entry, () =>
        {
            ExigirEscritura(entry);
            bool creado = entry.Db.GetCollection(coleccion).EnsureIndex(ExpresionDeCampo(campo), unico);
            return new LatinoBoolean(creado);
        });
    }

    [LatinoExtension("latinodb.eliminarIndice",
        Args = "db, coleccion, nombre",
        Help = "Elimina el índice indicado de la colección. Devuelve cierto si el índice existía.",
        Returns = "logico")]
    public static LatinoObject EliminarIndice(List<LatinoObject> args)
    {
        ValidarAridad("eliminarIndice", args, 3, 3);
        var entry = ObtenerEntrada(ExigirCadena("eliminarIndice", "db", args[0]));
        string coleccion = ExigirNombreColeccion("eliminarIndice", "coleccion", args[1]);
        string nombre = ExigirTextoNoVacio("eliminarIndice", "nombre", args[2]);

        return ConBloqueo(entry, () =>
        {
            ExigirEscritura(entry);
            return new LatinoBoolean(entry.Db.GetCollection(coleccion).DropIndex(nombre));
        });
    }

    [LatinoExtension("latinodb.indices",
        Args = "db, coleccion",
        Help = "Lista los índices de la colección como diccionarios { nombre, expresion, unico }.",
        Returns = "lista")]
    public static LatinoObject Indices(List<LatinoObject> args)
    {
        ValidarAridad("indices", args, 2, 2);
        var entry = ObtenerEntrada(ExigirCadena("indices", "db", args[0]));
        string coleccion = ExigirNombreColeccion("indices", "coleccion", args[1]);

        return ConBloqueo(entry, () =>
        {
            var lista = new List<LatinoObject>();
            var parametros = new BsonDocument { ["coleccion"] = coleccion };
            using (var reader = entry.Db.Execute("SELECT $ FROM $indexes WHERE collection = @coleccion", parametros))
            {
                while (reader.Read())
                {
                    var doc = reader.Current.AsDocument;
                    string nombre = doc.TryGetValue("name", out var n) && n.IsString ? n.AsString : "";
                    string expresion = doc.TryGetValue("expression", out var e) && e.IsString ? e.AsString : "";
                    bool unico = doc.TryGetValue("unique", out var u) && u.IsBoolean && u.AsBoolean;
                    lista.Add(DiccionarioDe(
                        ("nombre", new LatinoString(nombre)),
                        ("expresion", new LatinoString(expresion)),
                        ("unico", new LatinoBoolean(unico))));
                }
            }
            return new LatinoList(lista);
        });
    }

    #endregion

    #region 5. Transacciones ACID (1)

    [LatinoExtension("latinodb.transaccion",
        Args = "db, funcion",
        Help = "Ejecuta 'funcion(db)' dentro de una transacción ACID: hace Commit si termina bien y Rollback si lanza un error. " +
               "Devuelve el valor retornado por la función. No se permiten transacciones anidadas.",
        Returns = "cualquiera")]
    public static LatinoObject Transaccion(Interpreter interp, List<LatinoObject> args)
    {
        ValidarAridad("transaccion", args, 2, 2);
        string id = ExigirCadena("transaccion", "db", args[0]);
        if (args[1] is not ICallable callback)
            throw ErrorTipo("transaccion", "funcion", "funcion", args[1]);

        var entry = ObtenerEntrada(id);
        lock (entry.SyncRoot)
        {
            if (entry.Cerrada)
                throw new RuntimeError(null!, $"Conexión inválida o ya cerrada: '{id}'.");
            ExigirEscritura(entry);
            if (entry.TransaccionActiva > 0)
                throw new RuntimeError(null!, "No se permiten transacciones anidadas en LiteDB.");

            entry.TransaccionActiva++;
            bool transaccionAbierta = false;
            try
            {
                entry.Db.BeginTrans();
                transaccionAbierta = true;

                LatinoObject resultado;
                try
                {
                    resultado = callback.Call(interp, new List<LatinoObject> { new LatinoString(id) });
                }
                catch
                {
                    if (transaccionAbierta)
                    {
                        try { entry.Db.Rollback(); } catch { /* mejor esfuerzo */ }
                        transaccionAbierta = false;
                    }
                    throw;
                }

                entry.Db.Commit();
                transaccionAbierta = false;
                return resultado;
            }
            catch (RuntimeError)
            {
                throw;
            }
            catch (LiteException ex)
            {
                throw TraducirLite(ex);
            }
            catch (IOException ex)
            {
                throw entry.SoloLectura
                    ? new RuntimeError(null!, MensajeSoloLectura)
                    : new RuntimeError(null!, $"Error de entrada/salida en la transacción: {ex.Message}");
            }
            finally
            {
                if (transaccionAbierta)
                {
                    try { entry.Db.Rollback(); } catch { /* mejor esfuerzo */ }
                }
                entry.TransaccionActiva--;
            }
        }
    }

    #endregion

    #region 6. FileStorage (5)

    private static LatinoDictionary InfoArchivo(LiteFileInfo<string> info) =>
        DiccionarioDe(
            ("id", new LatinoString(info.Id)),
            ("nombre", new LatinoString(info.Filename ?? "")),
            ("tamanoBytes", new LatinoNumber(info.Length)),
            ("mime", new LatinoString(info.MimeType ?? "")),
            ("fecha", new LatinoString(info.UploadDate.ToUniversalTime().ToString(FormatoFechaUtc, CultureInfo.InvariantCulture))),
            ("metadatos", info.Metadata is null || info.Metadata.Count == 0
                ? LatinoNull.Instance
                : BsonConverter.FromBsonDocument(info.Metadata)));

    /// <summary>
    /// En modo solo lectura solo se admiten comandos que comienzan por SELECT y que no contienen
    /// ';' ni la palabra clave INTO fuera de literales de cadena (evita SELECT ... INTO y sentencias
    /// encadenadas como "SELECT ...; DELETE ..."). Dentro de comillas simples o dobles se permite
    /// cualquier carácter; se reconocen las comillas duplicadas ('') y el escape con barra invertida.
    /// </summary>
    private static bool EsComandoSoloLectura(string consulta)
    {
        string texto = consulta.TrimStart();
        int fin = 0;
        while (fin < texto.Length && (char.IsLetter(texto[fin]) || texto[fin] == '_'))
            fin++;
        if (!string.Equals(texto[..fin], "SELECT", StringComparison.OrdinalIgnoreCase))
            return false;

        char comilla = '\0';
        for (int i = 0; i < texto.Length; i++)
        {
            char c = texto[i];
            if (comilla != '\0')
            {
                if (c == '\\' && i + 1 < texto.Length)
                {
                    i++; // salto de escape dentro del literal
                    continue;
                }
                if (c == comilla)
                {
                    if (i + 1 < texto.Length && texto[i + 1] == comilla)
                    {
                        i++; // comilla duplicada (escape SQL estándar)
                        continue;
                    }
                    comilla = '\0';
                }
                continue;
            }

            if (c == '\'' || c == '"')
            {
                comilla = c;
                continue;
            }
            if (c == ';')
                return false;
            if ((c == 'I' || c == 'i') && EsPalabraClaveInto(texto, i))
                return false;
        }
        return true;
    }

    private static bool EsPalabraClaveInto(string texto, int inicio)
    {
        const string palabra = "INTO";
        if (inicio + palabra.Length > texto.Length)
            return false;
        for (int j = 0; j < palabra.Length; j++)
        {
            if (char.ToUpperInvariant(texto[inicio + j]) != palabra[j])
                return false;
        }
        bool antesEsParte = inicio > 0 && (char.IsLetterOrDigit(texto[inicio - 1]) || texto[inicio - 1] == '_');
        int despues = inicio + palabra.Length;
        bool despuesEsParte = despues < texto.Length && (char.IsLetterOrDigit(texto[despues]) || texto[despues] == '_');
        return !antesEsParte && !despuesEsParte;
    }

    [LatinoExtension("latinodb.guardarArchivo",
        Args = "db, idArchivo, rutaLocal, [metadatos]",
        Help = "Sube un archivo físico al FileStorage de LiteDB ('_files'/'_chunks') con el identificador indicado y metadatos opcionales. " +
               "Devuelve { id, nombre, tamanoBytes, mime, fecha, metadatos }.",
        Returns = "diccionario")]
    public static LatinoObject GuardarArchivo(List<LatinoObject> args)
    {
        ValidarAridad("guardarArchivo", args, 3, 4);
        var entry = ObtenerEntrada(ExigirCadena("guardarArchivo", "db", args[0]));
        string idArchivo = ExigirTextoNoVacio("guardarArchivo", "idArchivo", args[1]);
        string rutaLocal = ExigirTextoNoVacio("guardarArchivo", "rutaLocal", args[2]);
        LatinoDictionary? metadatos = args.Count == 4 && !EsNulo(args[3])
            ? ExigirDiccionario("guardarArchivo", "metadatos", args[3])
            : null;

        if (!File.Exists(rutaLocal))
            throw new RuntimeError(null!, $"latinodb.guardarArchivo(): el archivo local no existe: '{rutaLocal}'.");

        return ConBloqueo(entry, () =>
        {
            ExigirEscritura(entry);
            var almacen = entry.Db.FileStorage;
            var info = almacen.Upload(idArchivo, rutaLocal);
            if (metadatos is not null)
            {
                var bsonMetadatos = BsonConverter.ToBsonDocument(metadatos);
                almacen.SetMetadata(idArchivo, bsonMetadatos);
                info = almacen.FindById(idArchivo) ?? info;
            }
            return InfoArchivo(info);
        });
    }

    [LatinoExtension("latinodb.leerArchivo",
        Args = "db, idArchivo, rutaDestino",
        Help = "Descarga un archivo del FileStorage a la ruta destino (crea la carpeta padre si no existe y borra el archivo parcial si falla). " +
               "Devuelve { id, ruta, tamanoBytes }.",
        Returns = "diccionario")]
    public static LatinoObject LeerArchivo(List<LatinoObject> args)
    {
        ValidarAridad("leerArchivo", args, 3, 3);
        var entry = ObtenerEntrada(ExigirCadena("leerArchivo", "db", args[0]));
        string idArchivo = ExigirTextoNoVacio("leerArchivo", "idArchivo", args[1]);
        string rutaDestino = ExigirTextoNoVacio("leerArchivo", "rutaDestino", args[2]);

        return ConBloqueo(entry, () =>
        {
            var almacen = entry.Db.FileStorage;
            if (!almacen.Exists(idArchivo))
                throw new RuntimeError(null!, $"latinodb.leerArchivo(): el archivo '{idArchivo}' no existe en la base de datos.");

            string destino = Path.GetFullPath(rutaDestino);
            string? directorio = Path.GetDirectoryName(destino);
            if (!string.IsNullOrEmpty(directorio) && !Directory.Exists(directorio))
                Directory.CreateDirectory(directorio);

            try
            {
                var info = almacen.Download(idArchivo, destino, true);
                return DiccionarioDe(
                    ("id", new LatinoString(idArchivo)),
                    ("ruta", new LatinoString(destino)),
                    ("tamanoBytes", new LatinoNumber(info.Length)));
            }
            catch (Exception ex) when (ex is not RuntimeError)
            {
                try
                {
                    if (File.Exists(destino)) File.Delete(destino);
                }
                catch
                {
                    // Limpieza de mejor esfuerzo: se prioriza reportar el error original.
                }

                if (ex is LiteException le) throw TraducirLite(le);
                if (ex is IOException io) throw new RuntimeError(null!, $"Error al escribir '{destino}': {io.Message}");
                if (ex is UnauthorizedAccessException ua) throw new RuntimeError(null!, $"Sin permisos para escribir '{destino}': {ua.Message}");
                throw new RuntimeError(null!, $"No se pudo leer el archivo '{idArchivo}': {ex.Message}");
            }
        });
    }

    [LatinoExtension("latinodb.listarArchivos",
        Args = "db, [prefijo]",
        Help = "Lista los metadatos de los archivos almacenados en el FileStorage, opcionalmente filtrados por prefijo de identificador.",
        Returns = "lista")]
    public static LatinoObject ListarArchivos(List<LatinoObject> args)
    {
        ValidarAridad("listarArchivos", args, 1, 2);
        var entry = ObtenerEntrada(ExigirCadena("listarArchivos", "db", args[0]));
        string prefijo = args.Count == 2 && !EsNulo(args[1]) ? ExigirCadena("listarArchivos", "prefijo", args[1]) : "";

        return ConBloqueo(entry, () =>
        {
            var lista = new List<LatinoObject>();
            foreach (var info in entry.Db.FileStorage.FindAll())
            {
                if (prefijo.Length > 0 && !info.Id.StartsWith(prefijo, StringComparison.Ordinal))
                    continue;
                lista.Add(InfoArchivo(info));
            }
            return new LatinoList(lista);
        });
    }

    [LatinoExtension("latinodb.existeArchivo",
        Args = "db, idArchivo",
        Help = "Devuelve cierto si existe un archivo con el identificador indicado en el FileStorage.",
        Returns = "logico")]
    public static LatinoObject ExisteArchivo(List<LatinoObject> args)
    {
        ValidarAridad("existeArchivo", args, 2, 2);
        var entry = ObtenerEntrada(ExigirCadena("existeArchivo", "db", args[0]));
        string idArchivo = ExigirTextoNoVacio("existeArchivo", "idArchivo", args[1]);

        return ConBloqueo(entry, () => new LatinoBoolean(entry.Db.FileStorage.Exists(idArchivo)));
    }

    [LatinoExtension("latinodb.eliminarArchivo",
        Args = "db, idArchivo",
        Help = "Elimina el archivo indicado del FileStorage. Devuelve cierto si existía y fue eliminado.",
        Returns = "logico")]
    public static LatinoObject EliminarArchivo(List<LatinoObject> args)
    {
        ValidarAridad("eliminarArchivo", args, 2, 2);
        var entry = ObtenerEntrada(ExigirCadena("eliminarArchivo", "db", args[0]));
        string idArchivo = ExigirTextoNoVacio("eliminarArchivo", "idArchivo", args[1]);

        return ConBloqueo(entry, () =>
        {
            ExigirEscritura(entry);
            return new LatinoBoolean(entry.Db.FileStorage.Delete(idArchivo));
        });
    }

    #endregion

    #region 7. Utilidades y Atribución (2)

    [LatinoExtension("latinodb.nuevoId",
        Args = "",
        Help = "Genera un nuevo ObjectId como cadena hexadecimal de 24 caracteres en minúsculas.",
        Returns = "cadena")]
    public static LatinoObject NuevoId(List<LatinoObject> args)
    {
        ValidarAridad("nuevoId", args, 0, 0);
        return new LatinoString(ObjectId.NewObjectId().ToString().ToLowerInvariant());
    }

    [LatinoExtension("latinodb.creditos",
        Args = "",
        Help = "Devuelve la atribución y datos de versión del plugin y del motor LiteDB.",
        Returns = "diccionario")]
    public static LatinoObject Creditos(List<LatinoObject> args)
    {
        ValidarAridad("creditos", args, 0, 0);
        return DiccionarioDe(
            ("plugin", new LatinoString("latinodb")),
            ("version", new LatinoString("1.0.0")),
            ("motor", new LatinoString("LiteDB")),
            ("versionMotor", new LatinoString(VersionMotor)),
            ("licencia", new LatinoString("MIT")),
            ("autorMotor", new LatinoString("Maurício David (mbdavid)")),
            ("notaSeguridad", new LatinoString(MensajeCifrado)));
    }

    #endregion
}
