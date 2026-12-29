using System.Reflection;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using Latino.Core.Runtime;
using Latino.Core.Types;
using LiteDB;
using Xunit;

namespace Latino.LatinoDB.Tests;

public sealed class LatinoDBTests : IDisposable
{
    private readonly string _raiz;
    private readonly List<string> _idsAbiertos = new();

    public LatinoDBTests()
    {
        _raiz = Path.Combine(Path.GetTempPath(), "latinodb_tests_" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(_raiz);
    }

    public void Dispose()
    {
        foreach (string id in _idsAbiertos)
        {
            try { Cerrar(id); } catch { /* mejor esfuerzo */ }
        }
        for (int i = 0; i < 5; i++)
        {
            try
            {
                if (Directory.Exists(_raiz)) Directory.Delete(_raiz, true);
                break;
            }
            catch (IOException) { Thread.Sleep(50); }
            catch (UnauthorizedAccessException) { Thread.Sleep(50); }
        }
    }

    #region Helpers

    private string RutaDb(string nombre = "datos.db") => Path.Combine(_raiz, nombre);

    private static LatinoString S(string v) => new(v);
    private static LatinoNumber N(double v) => new(v);
    private static LatinoBoolean B(bool v) => new(v);
    private static LatinoList L(params LatinoObject[] items) => new(items.ToList());

    private static LatinoDictionary D(params (string Clave, LatinoObject Valor)[] pares)
    {
        var dic = new Dictionary<LatinoObject, LatinoObject>(LatinoObjectComparer.Instance);
        foreach (var (clave, valor) in pares)
            dic[new LatinoString(clave)] = valor;
        return new LatinoDictionary(dic, false);
    }

    private string Conectar(string ruta, LatinoDictionary? opciones = null)
    {
        var args = new List<LatinoObject> { S(ruta) };
        if (opciones is not null) args.Add(opciones);
        string id = Texto(LatinoDBPlugin.Conectar(args));
        _idsAbiertos.Add(id);
        return id;
    }

    private static LatinoObject Cerrar(string id) => LatinoDBPlugin.Cerrar(new List<LatinoObject> { S(id) });

    private static LatinoObject Obtener(LatinoDictionary dic, string clave) => dic.Pairs[new LatinoString(clave)];
    private static double Numero(LatinoObject o) => ((LatinoNumber)o).Value;
    private static string Texto(LatinoObject o) => ((LatinoString)o).Value;
    private static bool Logico(LatinoObject o) => ((LatinoBoolean)o).Value;
    private static List<LatinoObject> Lista(LatinoObject o) => ((LatinoList)o).Elements;
    private static LatinoDictionary Dicc(LatinoObject o) => (LatinoDictionary)o;

    private static LatinoObject Insertar(string db, string col, LatinoDictionary doc) =>
        LatinoDBPlugin.Insertar(new List<LatinoObject> { S(db), S(col), doc });

    private static LatinoObject InsertarVarios(string db, string col, LatinoList docs) =>
        LatinoDBPlugin.InsertarVarios(new List<LatinoObject> { S(db), S(col), docs });

    private static LatinoObject ObtenerDoc(string db, string col, LatinoObject id) =>
        LatinoDBPlugin.Obtener(new List<LatinoObject> { S(db), S(col), id });

    private static LatinoObject Actualizar(string db, string col, LatinoDictionary doc) =>
        LatinoDBPlugin.Actualizar(new List<LatinoObject> { S(db), S(col), doc });

    private static LatinoObject Guardar(string db, string col, LatinoDictionary doc) =>
        LatinoDBPlugin.Guardar(new List<LatinoObject> { S(db), S(col), doc });

    private static LatinoObject Eliminar(string db, string col, LatinoObject id) =>
        LatinoDBPlugin.Eliminar(new List<LatinoObject> { S(db), S(col), id });

    private static LatinoObject EliminarDonde(string db, string col, LatinoObject? filtro, LatinoDictionary? parametros = null)
    {
        var args = new List<LatinoObject> { S(db), S(col) };
        if (filtro is not null) args.Add(filtro);
        if (parametros is not null) args.Add(parametros);
        return LatinoDBPlugin.EliminarDonde(args);
    }

    private static LatinoObject Contar(string db, string col, LatinoObject? filtro = null, LatinoDictionary? parametros = null)
    {
        var args = new List<LatinoObject> { S(db), S(col) };
        if (filtro is not null) args.Add(filtro);
        if (parametros is not null) args.Add(parametros);
        return LatinoDBPlugin.Contar(args);
    }

    private static LatinoObject Buscar(string db, string col, LatinoObject? filtro = null, LatinoDictionary? opciones = null)
    {
        var args = new List<LatinoObject> { S(db), S(col) };
        if (opciones is not null)
        {
            args.Add(filtro ?? LatinoNull.Instance);
            args.Add(opciones);
        }
        else if (filtro is not null)
        {
            args.Add(filtro);
        }
        return LatinoDBPlugin.Buscar(args);
    }

    private static LatinoObject BuscarUno(string db, string col, LatinoObject? filtro = null, LatinoDictionary? parametros = null)
    {
        var args = new List<LatinoObject> { S(db), S(col) };
        if (filtro is not null) args.Add(filtro);
        if (parametros is not null) args.Add(parametros);
        return LatinoDBPlugin.BuscarUno(args);
    }

    private static LatinoObject Sql(string db, string consulta, LatinoDictionary? parametros = null)
    {
        var args = new List<LatinoObject> { S(db), S(consulta) };
        if (parametros is not null) args.Add(parametros);
        return LatinoDBPlugin.Sql(args);
    }

    private static LatinoObject CrearIndice(string db, string col, string campo, LatinoObject? unico = null)
    {
        var args = new List<LatinoObject> { S(db), S(col), S(campo) };
        if (unico is not null) args.Add(unico);
        return LatinoDBPlugin.CrearIndice(args);
    }

    private static LatinoObject EliminarIndice(string db, string col, string nombre) =>
        LatinoDBPlugin.EliminarIndice(new List<LatinoObject> { S(db), S(col), S(nombre) });

    private static LatinoObject Indices(string db, string col) =>
        LatinoDBPlugin.Indices(new List<LatinoObject> { S(db), S(col) });

    private static LatinoObject Info(string db) =>
        LatinoDBPlugin.Info(new List<LatinoObject> { S(db) });

    private static LatinoObject Colecciones(string db) =>
        LatinoDBPlugin.Colecciones(new List<LatinoObject> { S(db) });

    private static LatinoObject Checkpoint(string db) =>
        LatinoDBPlugin.Checkpoint(new List<LatinoObject> { S(db) });

    private static LatinoObject Reconstruir(string db) =>
        LatinoDBPlugin.Reconstruir(new List<LatinoObject> { S(db) });

    private static LatinoObject Transaccion(string db, LatinoObject callback, Interpreter? interp = null) =>
        LatinoDBPlugin.Transaccion(interp ?? new Interpreter(), new List<LatinoObject> { S(db), callback });

    private static LatinoObject GuardarArchivo(string db, string idArchivo, string rutaLocal, LatinoDictionary? metadatos = null)
    {
        var args = new List<LatinoObject> { S(db), S(idArchivo), S(rutaLocal) };
        if (metadatos is not null) args.Add(metadatos);
        return LatinoDBPlugin.GuardarArchivo(args);
    }

    private static LatinoObject LeerArchivo(string db, string idArchivo, string destino) =>
        LatinoDBPlugin.LeerArchivo(new List<LatinoObject> { S(db), S(idArchivo), S(destino) });

    private static LatinoObject ListarArchivos(string db, string? prefijo = null)
    {
        var args = new List<LatinoObject> { S(db) };
        if (prefijo is not null) args.Add(S(prefijo));
        return LatinoDBPlugin.ListarArchivos(args);
    }

    private static LatinoObject ExisteArchivo(string db, string idArchivo) =>
        LatinoDBPlugin.ExisteArchivo(new List<LatinoObject> { S(db), S(idArchivo) });

    private static LatinoObject EliminarArchivo(string db, string idArchivo) =>
        LatinoDBPlugin.EliminarArchivo(new List<LatinoObject> { S(db), S(idArchivo) });

    private static LatinoObject NuevoId() => LatinoDBPlugin.NuevoId(new List<LatinoObject>());
    private static LatinoObject Creditos() => LatinoDBPlugin.Creditos(new List<LatinoObject>());

    private string EscribirArchivoLocal(string nombre, byte[] contenido)
    {
        string ruta = Path.Combine(_raiz, nombre);
        Directory.CreateDirectory(Path.GetDirectoryName(ruta)!);
        File.WriteAllBytes(ruta, contenido);
        return ruta;
    }

    private static bool EsHex24Minusculas(string texto) =>
        texto.Length == 24 && texto.All(c => (c >= '0' && c <= '9') || (c >= 'a' && c <= 'f'));

    private static void SembrarPersonas(string db, string col = "personas")
    {
        var docs = new[]
        {
            D(("_id", S("p1")), ("nombre", S("Ana")), ("edad", N(30)), ("direccion", D(("ciudad", S("Lima")))), ("email", S("ana@ej.com"))),
            D(("_id", S("p2")), ("nombre", S("Luis")), ("edad", N(20)), ("direccion", D(("ciudad", S("Bogota")))), ("email", S("luis@ej.com"))),
            D(("_id", S("p3")), ("nombre", S("Carla")), ("edad", N(40)), ("direccion", D(("ciudad", S("Lima")))), ("email", S("carla@ej.com"))),
            D(("_id", S("p4")), ("nombre", S("Diego")), ("edad", N(25)), ("direccion", D(("ciudad", S("Quito")))), ("email", S("diego@ej.com"))),
            D(("_id", S("p5")), ("nombre", S("Elena")), ("edad", N(35)), ("direccion", D(("ciudad", S("Lima")))), ("email", S("elena@ej.com")))
        };
        foreach (var doc in docs)
            Insertar(db, col, doc);
    }

    #endregion

    #region Conexión y mantenimiento

    [Fact]
    public void Conectar_Memoria_Info_YCerrar_Idempotente()
    {
        string db = Conectar(":memory:");
        Assert.StartsWith("db-", db);

        var info = Dicc(Info(db));
        Assert.Equal(":memory:", Texto(Obtener(info, "ruta")));
        Assert.True(Logico(Obtener(info, "esMemoria")));
        Assert.False(Logico(Obtener(info, "soloLectura")));
        Assert.Equal("5.0.21", Texto(Obtener(info, "versionMotor")));
        Assert.Equal("directo", Texto(Obtener(info, "modo")));
        Assert.Equal(0, Numero(Obtener(info, "totalColecciones")));
        Assert.Empty(Lista(Obtener(info, "colecciones")));

        Assert.True(Logico(Cerrar(db)));
        Assert.False(Logico(Cerrar(db)));
        var ex = Assert.Throws<RuntimeError>(() => Info(db));
        Assert.Contains("Conexión inválida o ya cerrada", ex.Message);
    }

    [Fact]
    public void Conectar_Archivo_CreaCarpetaPadre_Y_PersisteTrasCerrar()
    {
        string ruta = Path.Combine(_raiz, "sub", "anidada", "datos.db");
        Assert.False(Directory.Exists(Path.GetDirectoryName(ruta)));

        string db = Conectar(ruta);
        Assert.True(Directory.Exists(Path.GetDirectoryName(ruta)));
        string id = Texto(Insertar(db, "personas", D(("nombre", S("Ana")), ("edad", N(30)))));
        Assert.True(EsHex24Minusculas(id));
        Assert.True(Logico(Cerrar(db)));

        string db2 = Conectar(ruta);
        Assert.Equal(1, Numero(Contar(db2, "personas")));
        var doc = Dicc(ObtenerDoc(db2, "personas", S(id)));
        Assert.Equal("Ana", Texto(Obtener(doc, "nombre")));
        var info = Dicc(Info(db2));
        Assert.Equal(Path.GetFullPath(ruta), Texto(Obtener(info, "ruta")));
        Assert.False(Logico(Obtener(info, "esMemoria")));
    }

    [Fact]
    public void Conectar_Temp_FuncionaYSeIdentifica()
    {
        string db = Conectar(":temp:");
        Insertar(db, "c", D(("x", N(1))));
        Assert.Equal(1, Numero(Contar(db, "c")));
        var info = Dicc(Info(db));
        Assert.Equal(":temp:", Texto(Obtener(info, "ruta")));
        Assert.False(Logico(Obtener(info, "esMemoria")));
        Assert.True(Logico(Cerrar(db)));
    }

    [Fact]
    public void Conectar_DobleApertura_Rechazada_HastaCerrar()
    {
        string ruta = RutaDb();
        string db = Conectar(ruta);
        var ex = Assert.Throws<RuntimeError>(() => Conectar(ruta));
        Assert.Contains("ya tiene una conexión abierta", ex.Message);
        Assert.Contains(db, ex.Message);

        Assert.True(Logico(Cerrar(db)));
        string db2 = Conectar(ruta);
        Assert.True(Logico(Cerrar(db2)));
    }

    [Fact]
    public void Conectar_ValidaRutaYOpcionesDesconocidas()
    {
        Assert.Contains("vacía", Assert.Throws<RuntimeError>(() => LatinoDBPlugin.Conectar(new List<LatinoObject> { S("   ") })).Message);
        Assert.Contains("opción desconocida", Assert.Throws<RuntimeError>(() => Conectar(RutaDb(), D(("inventada", B(true))))).Message);
        Assert.Contains("'modo'", Assert.Throws<RuntimeError>(() => Conectar(RutaDb(), D(("modo", S("raro"))))).Message);
        Assert.Contains("soloLectura", Assert.Throws<RuntimeError>(() => Conectar(RutaDb(), D(("soloLectura", S("si"))))).Message);
        Assert.Contains("limiteMb", Assert.Throws<RuntimeError>(() => Conectar(RutaDb(), D(("limiteMb", N(0))))).Message);
        Assert.Contains("inicialMb", Assert.Throws<RuntimeError>(() => Conectar(RutaDb(), D(("inicialMb", N(-1))))).Message);
    }

    [Fact]
    public void Conectar_OpcionesValidas_CompartidoLimiteInicialColacion()
    {
        string ruta = RutaDb("opciones.db");
        string db = Conectar(ruta, D(
            ("soloLectura", B(false)),
            ("modo", S("compartido")),
            ("limiteMb", N(20)),
            ("inicialMb", N(1)),
            ("autoReconstruir", B(false)),
            ("actualizar", B(false)),
            ("colacion", S("es-ES/IgnoreCase"))));
        var info = Dicc(Info(db));
        Assert.Equal("compartido", Texto(Obtener(info, "modo")));
        Insertar(db, "c", D(("x", N(1))));
        Assert.Equal(1, Numero(Contar(db, "c")));
        Assert.True(Logico(Cerrar(db)));

        // Reabrir con autoReconstruir en una base válida también debe funcionar.
        string db2 = Conectar(ruta, D(("autoReconstruir", B(true))));
        Assert.Equal(1, Numero(Contar(db2, "c")));
    }

    [Fact]
    public void Conectar_SoloLectura_LeePeroRechazaTodaEscritura()
    {
        string ruta = RutaDb();
        string db = Conectar(ruta);
        Insertar(db, "personas", D(("_id", S("a")), ("nombre", S("Ana"))));
        Cerrar(db);

        string ro = Conectar(ruta, D(("soloLectura", B(true))));
        Assert.True(Logico(Obtener(Dicc(Info(ro)), "soloLectura")));
        Assert.Equal(1, Numero(Contar(ro, "personas")));
        Assert.Equal("Ana", Texto(Obtener(Dicc(ObtenerDoc(ro, "personas", S("a"))), "nombre")));

        foreach (var accion in new Action[]
        {
            () => Insertar(ro, "personas", D(("nombre", S("X")))),
            () => InsertarVarios(ro, "personas", L(D(("nombre", S("X"))))),
            () => Actualizar(ro, "personas", D(("_id", S("a")), ("nombre", S("Y")))),
            () => Guardar(ro, "personas", D(("_id", S("a")), ("nombre", S("Y")))),
            () => Eliminar(ro, "personas", S("a")),
            () => EliminarDonde(ro, "personas", S("$.nombre = 'Ana'")),
            () => CrearIndice(ro, "personas", "nombre"),
            () => EliminarIndice(ro, "personas", "nombre"),
            () => Checkpoint(ro),
            () => Reconstruir(ro),
            () => LatinoDBPlugin.EliminarColeccion(new List<LatinoObject> { S(ro), S("personas") }),
            () => LatinoDBPlugin.RenombrarColeccion(new List<LatinoObject> { S(ro), S("personas"), S("otra") }),
            () => Transaccion(ro, new NativeFunction((_, _) => LatinoNull.Instance, 1)),
            () => Sql(ro, "INSERT INTO personas VALUES { _id: 'z', nombre: 'Z' }")
        })
        {
            var ex = Assert.Throws<RuntimeError>(accion);
            Assert.Contains("solo lectura", ex.Message);
        }

        Assert.Equal(1, Numero(Contar(ro, "personas")));
        Cerrar(ro);
    }

    [Fact]
    public void Conectar_SoloLectura_ArchivoInexistente_LanzaError()
    {
        var ex = Assert.Throws<RuntimeError>(() => Conectar(RutaDb("noexiste.db"), D(("soloLectura", B(true)))));
        Assert.Contains("no existe", ex.Message);
    }

    [Fact]
    public void Conectar_SoloLecturaConLimiteMb_LanzaError()
    {
        string ruta = RutaDb();
        string db = Conectar(ruta);
        Insertar(db, "personas", D(("_id", S("a")), ("nombre", S("Ana"))));
        Cerrar(db);

        var ex = Assert.Throws<RuntimeError>(() =>
            Conectar(ruta, D(("soloLectura", B(true)), ("limiteMb", N(10)))));
        Assert.Contains("limiteMb", ex.Message);
        Assert.Contains("solo lectura", ex.Message);

        // El rechazo temprano no debe dejar la ruta bloqueada ni el archivo inconsistente.
        string ro = Conectar(ruta, D(("soloLectura", B(true))));
        Assert.Equal(1, Numero(Contar(ro, "personas")));
        Cerrar(ro);
    }

    [Fact]
    public void Info_ReflejaColeccionesY_TamanoBytes()
    {
        string db = Conectar(RutaDb("info.db"));
        Insertar(db, "personas", D(("nombre", S("Ana"))));
        Insertar(db, "productos", D(("nombre", S("Pan"))));
        Assert.True(Logico(Checkpoint(db)));

        var info = Dicc(Info(db));
        var colecciones = Lista(Obtener(info, "colecciones")).Select(Texto).OrderBy(x => x, StringComparer.Ordinal).ToList();
        Assert.Equal(new[] { "personas", "productos" }, colecciones);
        Assert.Equal(2, Numero(Obtener(info, "totalColecciones")));
        Assert.True(Numero(Obtener(info, "tamanoBytes")) > 0);
        Assert.Equal("5.0.21", Texto(Obtener(info, "versionMotor")));
    }

    [Fact]
    public void Checkpoint_Y_Reconstruir_EnArchivo_ConservanDatos()
    {
        string db = Conectar(RutaDb("mant.db"));
        for (int i = 0; i < 20; i++)
            Insertar(db, "c", D(("n", N(i))));

        Assert.True(Logico(Checkpoint(db)));
        Assert.True(Logico(Reconstruir(db)));
        Assert.Equal(20, Numero(Contar(db, "c")));
    }

    [Fact]
    public void Checkpoint_Y_Reconstruir_Rechazados_EnMemoria()
    {
        string db = Conectar(":memory:");
        Assert.Contains("memoria", Assert.Throws<RuntimeError>(() => Checkpoint(db)).Message);
        Assert.Contains("memoria", Assert.Throws<RuntimeError>(() => Reconstruir(db)).Message);
    }

    [Fact]
    public void Checkpoint_Y_Reconstruir_Rechazados_EnTransaccion()
    {
        string db = Conectar(RutaDb("txmant.db"));
        var cbCheckpoint = new NativeFunction((_, a) => Checkpoint(Texto(a[0])), 1);
        var ex1 = Assert.Throws<RuntimeError>(() => Transaccion(db, cbCheckpoint));
        Assert.Contains("transacción activa", ex1.Message);

        var cbReconstruir = new NativeFunction((_, a) => Reconstruir(Texto(a[0])), 1);
        var ex2 = Assert.Throws<RuntimeError>(() => Transaccion(db, cbReconstruir));
        Assert.Contains("transacción activa", ex2.Message);
    }

    [Fact]
    public void Cerrar_Desconocido_DevuelveFalso()
    {
        Assert.False(Logico(LatinoDBPlugin.Cerrar(new List<LatinoObject> { S("db-inexistente") })));
    }

    #endregion

    #region Seguridad

    [Fact]
    public void Conectar_RechazaPuntoYComaEnRuta_IndicandoCripto()
    {
        var ex = Assert.Throws<RuntimeError>(() => Conectar(Path.Combine(_raiz, "x.db;Password=secreto")));
        Assert.Contains("cripto.dll", ex.Message);
        Assert.Contains(";", ex.Message);
        Assert.Contains("cifrado", ex.Message);
    }

    [Theory]
    [InlineData("password")]
    [InlineData("Password")]
    [InlineData("pass")]
    [InlineData("pwd")]
    [InlineData("clave")]
    [InlineData("contrasena")]
    [InlineData("contraseña")]
    [InlineData("encryption")]
    [InlineData("cifrado")]
    [InlineData("PASS_WORD")]
    public void Conectar_RechazaCualquierOpcionDeCifrado(string clave)
    {
        var ex = Assert.Throws<RuntimeError>(() => Conectar(RutaDb(), D((clave, S("secreto")))));
        Assert.Contains("cripto.dll", ex.Message);
        Assert.Contains("cifrado nativo", ex.Message);
    }

    [Fact]
    public void Conectar_RechazaClavesNoCadenaEnOpciones()
    {
        var opciones = new Dictionary<LatinoObject, LatinoObject>(LatinoObjectComparer.Instance)
        {
            [N(1)] = B(true)
        };
        var ex = Assert.Throws<RuntimeError>(() => Conectar(RutaDb(), new LatinoDictionary(opciones, false)));
        Assert.Contains("cadenas", ex.Message);
    }

    [Fact]
    public void Api_NoExponeParametrosDeCifrado_Y_CreditosLoAdvierten()
    {
        var atributos = typeof(LatinoDBPlugin).GetMethods(BindingFlags.Public | BindingFlags.Static)
            .Select(m => m.GetCustomAttribute<LatinoExtensionAttribute>())
            .Where(a => a is not null && a.FunctionName.StartsWith("latinodb.", StringComparison.Ordinal))
            .ToList();

        foreach (var attr in atributos)
        {
            string nombre = attr!.FunctionName.ToLowerInvariant();
            Assert.DoesNotContain("cifrar", nombre);
            Assert.DoesNotContain("encrypt", nombre);
            Assert.DoesNotContain("password", nombre);
            Assert.DoesNotContain("password", (attr.Args ?? "").ToLowerInvariant());
            Assert.DoesNotContain("clave", (attr.Args ?? "").ToLowerInvariant());
        }

        var creditos = Dicc(Creditos());
        Assert.Contains("cripto.dll", Texto(Obtener(creditos, "notaSeguridad")));
        Assert.Contains("deshabilitado", Texto(Obtener(creditos, "notaSeguridad")));
    }

    #endregion

    #region Colecciones

    [Fact]
    public void Colecciones_Existe_Renombrar_Eliminar()
    {
        string db = Conectar(":memory:");
        Insertar(db, "personas", D(("nombre", S("Ana"))));
        Insertar(db, "personas", D(("nombre", S("Luis"))));
        Insertar(db, "productos", D(("nombre", S("Pan"))));

        Assert.True(Logico(LatinoDBPlugin.ExisteColeccion(new List<LatinoObject> { S(db), S("personas") })));
        Assert.False(Logico(LatinoDBPlugin.ExisteColeccion(new List<LatinoObject> { S(db), S("fantasma") })));

        var nombres = Lista(Colecciones(db)).Select(Texto).OrderBy(x => x, StringComparer.Ordinal).ToList();
        Assert.Equal(new[] { "personas", "productos" }, nombres);

        Assert.True(Logico(LatinoDBPlugin.RenombrarColeccion(new List<LatinoObject> { S(db), S("personas"), S("gente") })));
        Assert.False(Logico(LatinoDBPlugin.ExisteColeccion(new List<LatinoObject> { S(db), S("personas") })));
        Assert.True(Logico(LatinoDBPlugin.ExisteColeccion(new List<LatinoObject> { S(db), S("gente") })));
        Assert.Equal(2, Numero(Contar(db, "gente")));

        Assert.True(Logico(LatinoDBPlugin.EliminarColeccion(new List<LatinoObject> { S(db), S("gente") })));
        Assert.False(Logico(LatinoDBPlugin.EliminarColeccion(new List<LatinoObject> { S(db), S("gente") })));
        Assert.False(Logico(LatinoDBPlugin.RenombrarColeccion(new List<LatinoObject> { S(db), S("noexiste"), S("otra") })));
    }

    [Fact]
    public void NombresDeColeccion_Invalidos_Rechazados()
    {
        string db = Conectar(":memory:");
        Assert.Contains("vacío", Assert.Throws<RuntimeError>(() => Contar(db, " ")).Message);
        Assert.Contains("reservado", Assert.Throws<RuntimeError>(() => Contar(db, "$sistema")).Message);
        Assert.Contains("nulo", Assert.Throws<RuntimeError>(() => Contar(db, "a\0b")).Message);
    }

    [Fact]
    public void Colecciones_ExcluyeColeccionesInternasDeFileStorage()
    {
        string db = Conectar(":memory:");
        string origen = EscribirArchivoLocal("c.bin", new byte[] { 1, 2, 3 });
        GuardarArchivo(db, "doc/a", origen);
        Insertar(db, "personas", D(("nombre", S("Ana"))));

        var nombres = Lista(Colecciones(db)).Select(Texto).ToList();
        Assert.Contains("personas", nombres);
        Assert.DoesNotContain("_files", nombres);
        Assert.DoesNotContain("_chunks", nombres);
        Assert.DoesNotContain("$indexes", nombres);
        Assert.Equal(1, Numero(Obtener(Dicc(Info(db)), "totalColecciones")));
    }

    #endregion

    #region CRUD de documentos

    [Fact]
    public void Insertar_SinId_GeneraHex24_NoMutaDiccionarioOriginal()
    {
        string db = Conectar(":memory:");
        var original = D(("nombre", S("Ana")), ("edad", N(30)));
        string id = Texto(Insertar(db, "personas", original));

        Assert.True(EsHex24Minusculas(id));
        Assert.False(original.Pairs.ContainsKey(new LatinoString("_id")));

        var guardado = Dicc(ObtenerDoc(db, "personas", S(id)));
        Assert.Equal(id, Texto(Obtener(guardado, "_id")));
        Assert.Equal("Ana", Texto(Obtener(guardado, "nombre")));
        Assert.Equal(30, Numero(Obtener(guardado, "edad")));
    }

    [Fact]
    public void Insertar_ConIdStringYNumerico_RespetaElTipo()
    {
        string db = Conectar(":memory:");
        var doc1 = D(("_id", S("clave-1")), ("v", N(1)));
        var doc2 = D(("_id", N(42)), ("v", N(2)));

        Assert.Equal("clave-1", Texto(Insertar(db, "c", doc1)));
        Assert.Equal(42, Numero(Insertar(db, "c", doc2)));
        Assert.Equal(1, Numero(Obtener(Dicc(ObtenerDoc(db, "c", S("clave-1"))), "v")));
        Assert.Equal(2, Numero(Obtener(Dicc(ObtenerDoc(db, "c", N(42))), "v")));
        Assert.IsType<LatinoNull>(ObtenerDoc(db, "c", S("no-existe")));
    }

    [Fact]
    public void Insertar_Duplicado_LanzaRuntimeErrorEnEspanol()
    {
        string db = Conectar(":memory:");
        Insertar(db, "c", D(("_id", S("x")), ("v", N(1))));
        var ex = Assert.Throws<RuntimeError>(() => Insertar(db, "c", D(("_id", S("x")), ("v", N(2)))));
        Assert.Equal("Ya existe un documento con el mismo valor en un campo único o '_id'.", ex.Message);
    }

    [Fact]
    public void InsertarVarios_DevuelveIds_NoMuta_YCuenta()
    {
        string db = Conectar(":memory:");
        var d1 = D(("nombre", S("A")));
        var d2 = D(("_id", S("fijo")), ("nombre", S("B")));
        var d3 = D(("_id", LatinoNull.Instance), ("nombre", S("C")));

        var ids = Lista(InsertarVarios(db, "c", L(d1, d2, d3)));
        Assert.Equal(3, ids.Count);
        Assert.True(EsHex24Minusculas(Texto(ids[0])));
        Assert.Equal("fijo", Texto(ids[1]));
        Assert.True(EsHex24Minusculas(Texto(ids[2])));
        Assert.NotEqual(Texto(ids[0]), Texto(ids[2]));

        Assert.False(d1.Pairs.ContainsKey(new LatinoString("_id")));
        Assert.Same(LatinoNull.Instance, Obtener(d3, "_id"));
        Assert.Equal(3, Numero(Contar(db, "c")));
    }

    [Fact]
    public void InsertarVarios_ElementoNoDiccionario_LanzaError()
    {
        string db = Conectar(":memory:");
        var ex = Assert.Throws<RuntimeError>(() => InsertarVarios(db, "c", L(N(1), S("x"))));
        Assert.Contains("debe ser diccionario", ex.Message);
        Assert.Equal(0, Numero(Contar(db, "c")));
    }

    [Fact]
    public void Actualizar_Existente_Inexistente_Y_SinId()
    {
        string db = Conectar(":memory:");
        Insertar(db, "c", D(("_id", S("a")), ("nombre", S("Ana")), ("edad", N(30))));

        Assert.True(Logico(Actualizar(db, "c", D(("_id", S("a")), ("nombre", S("Ana María")), ("edad", N(31))))));
        var doc = Dicc(ObtenerDoc(db, "c", S("a")));
        Assert.Equal("Ana María", Texto(Obtener(doc, "nombre")));
        Assert.Equal(31, Numero(Obtener(doc, "edad")));

        Assert.False(Logico(Actualizar(db, "c", D(("_id", S("noexiste")), ("nombre", S("X"))))));
        var ex = Assert.Throws<RuntimeError>(() => Actualizar(db, "c", D(("nombre", S("Sin id")))));
        Assert.Contains("_id", ex.Message);
    }

    [Fact]
    public void Guardar_Upsert_DevuelveCiertoAlInsertar_YFalsoAlActualizar()
    {
        string db = Conectar(":memory:");
        Assert.True(Logico(Guardar(db, "c", D(("_id", S("a")), ("nombre", S("Ana")), ("n", N(1))))));
        Assert.False(Logico(Guardar(db, "c", D(("_id", S("a")), ("nombre", S("Ana")), ("n", N(2))))));
        Assert.Equal(1, Numero(Contar(db, "c")));
        Assert.Equal(2, Numero(Obtener(Dicc(ObtenerDoc(db, "c", S("a"))), "n")));

        // Sin _id: inserta con id generado.
        Assert.True(Logico(Guardar(db, "c", D(("nombre", S("Sin id"))))));
        Assert.Equal(2, Numero(Contar(db, "c")));
    }

    [Fact]
    public void Eliminar_Existente_Inexistente_Y_Nulo()
    {
        string db = Conectar(":memory:");
        Insertar(db, "c", D(("_id", S("a")), ("v", N(1))));
        Assert.True(Logico(Eliminar(db, "c", S("a"))));
        Assert.False(Logico(Eliminar(db, "c", S("a"))));
        Assert.False(Logico(Eliminar(db, "c", LatinoNull.Instance)));
        Assert.Equal(0, Numero(Contar(db, "c")));
    }

    [Fact]
    public void EliminarDonde_Parametrizado_DevuelveCantidad_YRechazaFiltroVacio()
    {
        string db = Conectar(":memory:");
        SembrarPersonas(db);

        var exVacio = Assert.Throws<RuntimeError>(() => EliminarDonde(db, "personas", S("")));
        Assert.Contains("filtro", exVacio.Message);
        Assert.Throws<RuntimeError>(() => EliminarDonde(db, "personas", S("   ")));
        Assert.Throws<RuntimeError>(() => EliminarDonde(db, "personas", LatinoNull.Instance));
        Assert.Equal(5, Numero(Contar(db, "personas")));

        var eliminados = Numero(EliminarDonde(db, "personas", S("$.edad < @max"), D(("max", N(30)))));
        Assert.Equal(2, eliminados); // Luis (20) y Diego (25)
        Assert.Equal(3, Numero(Contar(db, "personas")));
    }

    [Fact]
    public void Contar_Total_Filtrado_Y_ConFiltroVacio()
    {
        string db = Conectar(":memory:");
        SembrarPersonas(db);

        Assert.Equal(5, Numero(Contar(db, "personas")));
        Assert.Equal(5, Numero(Contar(db, "personas", S(""))));
        Assert.Equal(3, Numero(Contar(db, "personas", S("$.edad >= @min"), D(("min", N(30))))));
        Assert.Equal(0, Numero(Contar(db, "inexistente")));
    }

    [Fact]
    public void OperacionesSobreConexionCerrada_LanzanRuntimeError()
    {
        string db = Conectar(":memory:");
        Cerrar(db);
        Assert.Contains("Conexión inválida o ya cerrada", Assert.Throws<RuntimeError>(() => Insertar(db, "c", D(("x", N(1))))).Message);
        Assert.Contains("Conexión inválida o ya cerrada", Assert.Throws<RuntimeError>(() => Contar(db, "c")).Message);
        Assert.Contains("Conexión inválida o ya cerrada", Assert.Throws<RuntimeError>(() => Buscar(db, "c")).Message);
    }

    #endregion

    #region Conversión BSON

    [Fact]
    public void Roundtrip_TodosLosTiposSoportados()
    {
        string db = Conectar(":memory:");
        var doc = D(
            ("_id", S("tipos")),
            ("nulo", LatinoNull.Instance),
            ("verdadero", B(true)),
            ("falso", B(false)),
            ("entero", N(42)),
            ("grande", N(3000000000)),
            ("real", N(3.5)),
            ("texto", S("hola ñandú")),
            ("lista", L(N(1), S("dos"), B(true), LatinoNull.Instance)),
            ("tupla", new LatinoTuple(new List<LatinoObject> { S("a"), N(2) })),
            ("anidado", D(("nivel", N(2)), ("hijos", L(D(("k", S("v"))))))));

        Assert.Equal("tipos", Texto(Insertar(db, "c", doc)));
        var leido = Dicc(ObtenerDoc(db, "c", S("tipos")));

        Assert.Same(LatinoNull.Instance, Obtener(leido, "nulo"));
        Assert.True(Logico(Obtener(leido, "verdadero")));
        Assert.False(Logico(Obtener(leido, "falso")));
        Assert.Equal(42, Numero(Obtener(leido, "entero")));
        Assert.Equal(3000000000d, Numero(Obtener(leido, "grande")));
        Assert.Equal(3.5, Numero(Obtener(leido, "real")));
        Assert.Equal("hola ñandú", Texto(Obtener(leido, "texto")));

        var lista = Lista(Obtener(leido, "lista"));
        Assert.Equal(4, lista.Count);
        Assert.Equal(1, Numero(lista[0]));
        Assert.Equal("dos", Texto(lista[1]));
        Assert.True(Logico(lista[2]));
        Assert.Same(LatinoNull.Instance, lista[3]);

        // Una tupla se lee como lista (contrato SPEC §3).
        var tupla = Obtener(leido, "tupla");
        Assert.IsType<LatinoList>(tupla);
        Assert.Equal("a", Texto(Lista(tupla)[0]));

        var anidado = Dicc(Obtener(leido, "anidado"));
        Assert.Equal(2, Numero(Obtener(anidado, "nivel")));
        var hijos = Lista(Obtener(anidado, "hijos"));
        Assert.Equal("v", Texto(Obtener(Dicc(hijos[0]), "k")));
    }

    [Fact]
    public void Escritura_UsaInt32Int64DoubleSegunElValor()
    {
        string ruta = RutaDb("tipos.db");
        string db = Conectar(ruta);
        Insertar(db, "c", D(
            ("_id", S("t")),
            ("i", N(42)),
            ("l", N(3000000000)),
            ("d", N(1.5)),
            ("neg", N(-2147483648)),
            ("limite", N(2147483647))));
        Cerrar(db);

        using var nativo = new LiteDatabase(new ConnectionString { Filename = ruta });
        var raw = nativo.GetCollection("c").FindById(new BsonValue("t"));
        Assert.NotNull(raw);
        Assert.Equal(BsonType.Int32, raw!["i"].Type);
        Assert.Equal(42, raw["i"].AsInt32);
        Assert.Equal(BsonType.Int64, raw["l"].Type);
        Assert.Equal(3000000000L, raw["l"].AsInt64);
        Assert.Equal(BsonType.Double, raw["d"].Type);
        Assert.Equal(BsonType.Int32, raw["neg"].Type);
        Assert.Equal(int.MinValue, raw["neg"].AsInt32);
        Assert.Equal(BsonType.Int32, raw["limite"].Type);
        Assert.Equal(int.MaxValue, raw["limite"].AsInt32);
    }

    [Theory]
    [InlineData(double.NaN)]
    [InlineData(double.PositiveInfinity)]
    [InlineData(double.NegativeInfinity)]
    public void Conversion_RechazaNaN_EInfinito(double valor)
    {
        string db = Conectar(":memory:");
        var ex = Assert.Throws<RuntimeError>(() => Insertar(db, "c", D(("n", N(valor)))));
        Assert.Contains("NaN", ex.Message);
        Assert.Equal(0, Numero(Contar(db, "c")));
    }

    [Fact]
    public void Conversion_RechazaClaveNoString_Vacia_YConNulo()
    {
        string db = Conectar(":memory:");

        var conClaveNumerica = new Dictionary<LatinoObject, LatinoObject>(LatinoObjectComparer.Instance)
        {
            [N(1)] = S("x")
        };
        Assert.Contains("cadenas", Assert.Throws<RuntimeError>(() =>
            Insertar(db, "c", new LatinoDictionary(conClaveNumerica, false))).Message);

        Assert.Contains("vacías", Assert.Throws<RuntimeError>(() => Insertar(db, "c", D(("", S("x"))))).Message);
        Assert.Contains("nulo", Assert.Throws<RuntimeError>(() => Insertar(db, "c", D(("a\0b", S("x"))))).Message);
        Assert.Equal(0, Numero(Contar(db, "c")));
    }

    [Fact]
    public void Conversion_DetectaCicloEnLista_ComoRuntimeError()
    {
        string db = Conectar(":memory:");
        var lista = new LatinoList(new List<LatinoObject>());
        lista.Elements.Add(lista);

        var ex = Assert.Throws<RuntimeError>(() => Insertar(db, "c", D(("ciclo", lista))));
        Assert.Contains("referencia circular", ex.Message);
        Assert.Equal(0, Numero(Contar(db, "c")));
    }

    [Fact]
    public void Conversion_DetectaCicloEnDiccionario_ComoRuntimeError()
    {
        string db = Conectar(":memory:");
        var dic = D(("nombre", S("ciclo")));
        dic.Pairs[new LatinoString("yo")] = dic;

        var ex = Assert.Throws<RuntimeError>(() => Insertar(db, "c", dic));
        Assert.Contains("referencia circular", ex.Message);

        // Ciclo indirecto: diccionario -> lista -> diccionario.
        var lista = new LatinoList(new List<LatinoObject>());
        var dic2 = D(("lista", lista));
        lista.Elements.Add(dic2);
        Assert.Contains("referencia circular", Assert.Throws<RuntimeError>(() => Insertar(db, "c", dic2)).Message);
        Assert.Equal(0, Numero(Contar(db, "c")));
    }

    [Fact]
    public void Conversion_ReferenciaCompartidaNoEsCiclo()
    {
        string db = Conectar(":memory:");
        var compartida = L(N(1), N(2));
        string id = Texto(Insertar(db, "c", D(("a", compartida), ("b", compartida))));

        var leido = Dicc(ObtenerDoc(db, "c", S(id)));
        var a = Lista(Obtener(leido, "a"));
        var b = Lista(Obtener(leido, "b"));
        Assert.Equal(2, a.Count);
        Assert.Equal(2, b.Count);
        Assert.NotSame(a, b);
    }

    [Fact]
    public void Conversion_RechazaTiposNoSoportados()
    {
        string db = Conectar(":memory:");
        var noSoportados = new LatinoObject[]
        {
            new LatinoSet(),
            new LatinoStack(),
            new LatinoQueue(),
            new NativeFunction((_, _) => LatinoNull.Instance, 0),
            new LatinoInstance(new LatinoClass("Prueba", null!, new Dictionary<string, LatinoFunction>()))
        };

        foreach (var valor in noSoportados)
        {
            var ex = Assert.Throws<RuntimeError>(() => Insertar(db, "c", D(("x", valor))));
            Assert.Contains("No se puede convertir", ex.Message);
            Assert.Contains(valor.TypeName, ex.Message);
        }
        Assert.Equal(0, Numero(Contar(db, "c")));
    }

    [Fact]
    public void Lectura_TiposExternos_ObjectId_Guid_DateTime_Binary()
    {
        string ruta = RutaDb("externo.db");
        var objectId = ObjectId.NewObjectId();
        var guid = Guid.NewGuid();
        var fechaUtc = new DateTime(2026, 12, 29, 15, 30, 45, 123, DateTimeKind.Utc);
        byte[] binario = { 0, 1, 2, 250, 255 };

        using (var nativo = new LiteDatabase(new ConnectionString { Filename = ruta }))
        {
            nativo.GetCollection("ext").Insert(new BsonDocument
            {
                ["_id"] = new BsonValue("ext1"),
                ["oid"] = new BsonValue(objectId),
                ["guid"] = new BsonValue(guid),
                ["dt"] = new BsonValue(fechaUtc),
                ["bin"] = new BsonValue(binario)
            });
        }

        string db = Conectar(ruta);
        var doc = Dicc(ObtenerDoc(db, "ext", S("ext1")));

        Assert.Equal(objectId.ToString().ToLowerInvariant(), Texto(Obtener(doc, "oid")));
        Assert.True(EsHex24Minusculas(Texto(Obtener(doc, "oid"))));
        Assert.Equal(guid.ToString("D"), Texto(Obtener(doc, "guid")));
        Assert.Equal("2026-12-29T15:30:45.123Z", Texto(Obtener(doc, "dt")));
        Assert.Equal(Convert.ToBase64String(binario), Texto(Obtener(doc, "bin")));
    }

    [Fact]
    public void FallbackObjectId_Hex24_EnObtenerYEliminar()
    {
        string ruta = RutaDb("fallback.db");
        var objectId = ObjectId.NewObjectId();
        string hex = objectId.ToString().ToLowerInvariant();

        using (var nativo = new LiteDatabase(new ConnectionString { Filename = ruta }))
        {
            nativo.GetCollection("ext").Insert(new BsonDocument
            {
                ["_id"] = new BsonValue(objectId),
                ["nombre"] = new BsonValue("Externo")
            });
        }

        string db = Conectar(ruta);
        var doc = Dicc(ObtenerDoc(db, "ext", S(hex)));
        Assert.Equal(hex, Texto(Obtener(doc, "_id")));
        Assert.Equal("Externo", Texto(Obtener(doc, "nombre")));

        Assert.True(Logico(Eliminar(db, "ext", S(hex))));
        Assert.Equal(0, Numero(Contar(db, "ext")));
        Assert.False(Logico(Eliminar(db, "ext", S(hex))));
    }

    #endregion

    #region Consultas, índices y LiteSQL

    [Fact]
    public void Buscar_SinFiltro_DevuelveTodos()
    {
        string db = Conectar(":memory:");
        SembrarPersonas(db);
        var res = Lista(Buscar(db, "personas"));
        Assert.Equal(5, res.Count);
        Assert.All(res, x => Assert.IsType<LatinoDictionary>(x));
    }

    [Fact]
    public void Buscar_FiltroParametrizado_OrdenDesc_Saltar_Limite()
    {
        string db = Conectar(":memory:");
        SembrarPersonas(db);

        var res = Lista(Buscar(db, "personas", S("$.edad >= @min"), D(
            ("parametros", D(("min", N(25)))),
            ("ordenar", S("edad")),
            ("desc", B(true)),
            ("saltar", N(1)),
            ("limite", N(2)))));

        // Edades >= 25 ordenadas desc: 40 (Carla), 35 (Elena), 30 (Ana), 25 (Diego) -> saltar 1, limite 2 => Elena, Ana.
        Assert.Equal(2, res.Count);
        Assert.Equal("p5", Texto(Obtener(Dicc(res[0]), "_id")));
        Assert.Equal("p1", Texto(Obtener(Dicc(res[1]), "_id")));
    }

    [Fact]
    public void Buscar_OrdenarAnidado_Y_FiltroVacio()
    {
        string db = Conectar(":memory:");
        SembrarPersonas(db);

        var res = Lista(Buscar(db, "personas", S(""), D(("ordenar", S("direccion.ciudad")), ("limite", N(2)))));
        Assert.Equal(2, res.Count);
        Assert.Equal("p2", Texto(Obtener(Dicc(res[0]), "_id"))); // Bogota
        Assert.Equal("p1", Texto(Obtener(Dicc(res[1]), "_id"))); // Lima (empate por orden de inserción)

        var conParametroAt = Lista(Buscar(db, "personas", S("$.edad < @max"), D(("parametros", D(("@max", N(26)))))));
        Assert.Equal(2, conParametroAt.Count);
    }

    [Fact]
    public void Buscar_OpcionDesconocida_YTiposInvalidos()
    {
        string db = Conectar(":memory:");
        Assert.Contains("opción desconocida", Assert.Throws<RuntimeError>(() => Buscar(db, "c", null, D(("raro", N(1))))).Message);
        Assert.Contains("desc", Assert.Throws<RuntimeError>(() => Buscar(db, "c", null, D(("desc", S("si"))))).Message);
        Assert.Contains("saltar", Assert.Throws<RuntimeError>(() => Buscar(db, "c", null, D(("saltar", N(-1))))).Message);
        Assert.Contains("limite", Assert.Throws<RuntimeError>(() => Buscar(db, "c", null, D(("limite", N(1.5))))).Message);
    }

    [Fact]
    public void Buscar_LimiteCero_DevuelveListaVacia()
    {
        string db = Conectar(":memory:");
        SembrarPersonas(db);

        Assert.Equal(5, Lista(Buscar(db, "personas")).Count);

        var cero = Lista(Buscar(db, "personas", S(""), D(("limite", N(0)))));
        Assert.Empty(cero);

        // Con filtro y orden también debe respetar limite: 0.
        var ceroConFiltro = Lista(Buscar(db, "personas", S("$.edad >= @min"), D(
            ("parametros", D(("min", N(20)))),
            ("ordenar", S("edad")),
            ("limite", N(0)))));
        Assert.Empty(ceroConFiltro);

        // La colección no se altera.
        Assert.Equal(5, Numero(Contar(db, "personas")));
    }

    [Fact]
    public void BuscarUno_ConFiltro_Y_SinCoincidencias()
    {
        string db = Conectar(":memory:");
        SembrarPersonas(db);

        var uno = Dicc(BuscarUno(db, "personas", S("$.nombre = @n"), D(("n", S("Carla")))));
        Assert.Equal("p3", Texto(Obtener(uno, "_id")));

        Assert.IsType<LatinoNull>(BuscarUno(db, "personas", S("$.edad > @max"), D(("max", N(100)))));
        Assert.IsType<LatinoDictionary>(BuscarUno(db, "personas"));
    }

    [Fact]
    public void Sql_SelectParametrizado_DevuelveFilas()
    {
        string db = Conectar(":memory:");
        SembrarPersonas(db);

        var filas = Lista(Sql(db, "SELECT $ FROM personas WHERE edad >= @min ORDER BY edad ASC", D(("min", N(30)))));
        Assert.Equal(3, filas.Count);
        Assert.Equal("p1", Texto(Obtener(Dicc(filas[0]), "_id")));
        Assert.Equal("p5", Texto(Obtener(Dicc(filas[1]), "_id")));
        Assert.Equal("p3", Texto(Obtener(Dicc(filas[2]), "_id")));

        var conteo = Lista(Sql(db, "SELECT COUNT(*) AS total FROM personas"));
        Assert.Single(conteo);
        Assert.Equal(5, Numero(Obtener(Dicc(conteo[0]), "total")));
    }

    [Fact]
    public void Sql_Insert_Y_ErrorDeSintaxis()
    {
        string db = Conectar(":memory:");
        var res = Lista(Sql(db, "INSERT INTO personas VALUES { _id: 's1', nombre: 'Zoe', edad: 22 }"));
        Assert.Single(res);
        Assert.Equal(1, Numero(Contar(db, "personas")));

        var ex = Assert.Throws<RuntimeError>(() => Sql(db, "SELECTT $ FROM personas"));
        Assert.Contains("inválida", ex.Message);
        Assert.Equal(1, Numero(Contar(db, "personas")));
    }

    [Fact]
    public void Sql_SoloLectura_RechazaIntoYSentenciasEncadenadas_PeroPermiteLiterales()
    {
        string ruta = RutaDb();
        string db = Conectar(ruta);
        SembrarPersonas(db);
        Cerrar(db);

        string ro = Conectar(ruta, D(("soloLectura", B(true))));

        foreach (var prohibido in new[]
        {
            "SELECT $ INTO copia FROM personas",
            "select $ into copia from personas",
            "SELECT $ FROM personas; DELETE FROM personas",
            "SELECT $ FROM personas;",
            "  SELECT $ FROM personas WHERE nombre = 'Ana'; DROP COLLECTION personas"
        })
        {
            var ex = Assert.Throws<RuntimeError>(() => Sql(ro, prohibido));
            Assert.Contains("solo lectura", ex.Message);
        }

        // 'into' o ';' dentro de un literal de cadena no bloquean una consulta de solo lectura.
        Assert.Empty(Lista(Sql(ro, "SELECT $ FROM personas WHERE nombre = 'into'")));
        Assert.Empty(Lista(Sql(ro, "SELECT $ FROM personas WHERE nombre = ';'")));
        Assert.Empty(Lista(Sql(ro, "SELECT $ FROM personas WHERE nombre = 'x; DELETE FROM personas'")));
        Assert.Empty(Lista(Sql(ro, "SELECT $ FROM personas WHERE nombre = 'INTO'")));

        // Nada se modificó: los 5 documentos siguen ahí.
        Assert.Equal(5, Numero(Contar(ro, "personas")));
        Assert.Equal(5, Lista(Sql(ro, "SELECT $ FROM personas")).Count);
        Cerrar(ro);
    }

    [Fact]
    public void Sql_BucleDe200Consultas_NoAgotaLectores()
    {
        string db = Conectar(":memory:");
        SembrarPersonas(db);

        for (int i = 0; i < 200; i++)
        {
            var filas = Lista(Sql(db, "SELECT $ FROM personas WHERE edad >= @min", D(("min", N(20)))));
            Assert.Equal(5, filas.Count);
            var buscados = Lista(Buscar(db, "personas", S("$.edad >= @min"), D(("parametros", D(("min", N(20)))))));
            Assert.Equal(5, buscados.Count);
        }
    }

    [Fact]
    public void CrearIndice_Simple_Anidado_Unico_Duplicado_Y_Eliminar()
    {
        string db = Conectar(":memory:");
        SembrarPersonas(db);

        Assert.True(Logico(CrearIndice(db, "personas", "edad")));
        Assert.False(Logico(CrearIndice(db, "personas", "edad")));
        Assert.True(Logico(CrearIndice(db, "personas", "direccion.ciudad")));
        Assert.True(Logico(CrearIndice(db, "personas", "$.email", B(true))));

        var indices = Lista(Indices(db, "personas")).Select(Dicc).ToList();
        Assert.Contains(indices, d => Texto(Obtener(d, "expresion")) == "$._id" && Logico(Obtener(d, "unico")));
        Assert.Contains(indices, d => Texto(Obtener(d, "nombre")) == "edad" && !Logico(Obtener(d, "unico")));
        Assert.Contains(indices, d => Texto(Obtener(d, "expresion")) == "$.direccion.ciudad" && !Logico(Obtener(d, "unico")));
        Assert.Contains(indices, d => Texto(Obtener(d, "nombre")) == "email" && Logico(Obtener(d, "unico")));

        var ex = Assert.Throws<RuntimeError>(() =>
            Insertar(db, "personas", D(("_id", S("p6")), ("email", S("ana@ej.com")))));
        Assert.Contains("campo único", ex.Message);

        Assert.True(Logico(EliminarIndice(db, "personas", "email")));
        Assert.False(Logico(EliminarIndice(db, "personas", "email")));
        Assert.False(Logico(EliminarIndice(db, "personas", "noexiste")));

        // Tras eliminar el índice único, el duplicado ya se permite.
        Assert.Equal("p6", Texto(Insertar(db, "personas", D(("_id", S("p6")), ("email", S("ana@ej.com"))))));
    }

    #endregion

    #region Transacciones

    [Fact]
    public void Transaccion_Commit_PropagaValorDeRetorno()
    {
        string db = Conectar(":memory:");
        var cb = new NativeFunction((_, a) =>
        {
            string id = Texto(a[0]);
            Insertar(id, "c", D(("n", N(1))));
            Insertar(id, "c", D(("n", N(2))));
            return S("resultado-ok");
        }, 1);

        var retorno = Transaccion(db, cb);
        Assert.Equal("resultado-ok", Texto(retorno));
        Assert.Equal(2, Numero(Contar(db, "c")));
    }

    [Fact]
    public void Transaccion_Rollback_CuandoElCallbackFalla()
    {
        string db = Conectar(":memory:");
        Insertar(db, "c", D(("_id", S("previo")), ("n", N(0))));

        var cb = new NativeFunction((_, a) =>
        {
            string id = Texto(a[0]);
            Insertar(id, "c", D(("_id", S("tx1")), ("n", N(1))));
            Insertar(id, "c", D(("_id", S("tx2")), ("n", N(2))));
            throw new RuntimeError(null!, "fallo controlado dentro de la transacción");
        }, 1);

        var ex = Assert.Throws<RuntimeError>(() => Transaccion(db, cb));
        Assert.Contains("fallo controlado", ex.Message);
        Assert.Equal(1, Numero(Contar(db, "c")));
        Assert.IsType<LatinoNull>(ObtenerDoc(db, "c", S("tx1")));
    }

    [Fact]
    public void Transaccion_Anidada_Rechazada_Y_RollbackExterno()
    {
        string db = Conectar(":memory:");
        var interna = new NativeFunction((_, _) => LatinoNull.Instance, 1);
        var externa = new NativeFunction((interp, a) =>
        {
            string id = Texto(a[0]);
            Insertar(id, "c", D(("_id", S("antes")), ("n", N(1))));
            Transaccion(id, interna, interp);
            return N(1);
        }, 1);

        var ex = Assert.Throws<RuntimeError>(() => Transaccion(db, externa));
        Assert.Contains("No se permiten transacciones anidadas en LiteDB.", ex.Message);
        Assert.Equal(0, Numero(Contar(db, "c")));
    }

    [Fact]
    public void Transaccion_FuncionNoCallable_LanzaErrorDeTipo()
    {
        string db = Conectar(":memory:");
        var ex = Assert.Throws<RuntimeError>(() => Transaccion(db, S("no soy funcion")));
        Assert.Contains("funcion", ex.Message);
    }

    #endregion

    #region FileStorage

    [Fact]
    public void GuardarArchivo_SinMetadatos_DevuelveInfo()
    {
        string db = Conectar(":memory:");
        byte[] datos = Encoding.UTF8.GetBytes("contenido de prueba");
        string origen = EscribirArchivoLocal("origen.txt", datos);

        var info = Dicc(GuardarArchivo(db, "doc/uno", origen));
        Assert.Equal("doc/uno", Texto(Obtener(info, "id")));
        Assert.Equal("origen.txt", Texto(Obtener(info, "nombre")));
        Assert.Equal(datos.Length, Numero(Obtener(info, "tamanoBytes")));
        Assert.False(string.IsNullOrWhiteSpace(Texto(Obtener(info, "mime"))));
        Assert.Matches(new Regex(@"^\d{4}-\d{2}-\d{2}T\d{2}:\d{2}:\d{2}\.\d{3}Z$"), Texto(Obtener(info, "fecha")));
        Assert.IsType<LatinoNull>(Obtener(info, "metadatos"));
        Assert.True(Logico(ExisteArchivo(db, "doc/uno")));
        Assert.False(Logico(ExisteArchivo(db, "doc/otro")));
    }

    [Fact]
    public void GuardarArchivo_ConMetadatos_Y_LeerArchivo_IntegridadSha256()
    {
        string db = Conectar(RutaDb("files.db"));
        byte[] datos = new byte[4096];
        new Random(12345).NextBytes(datos);
        string origen = EscribirArchivoLocal("binario.bin", datos);

        var info = Dicc(GuardarArchivo(db, "bin/1", origen, D(("autor", S("Frank")), ("version", N(1)))));
        var meta = Dicc(Obtener(info, "metadatos"));
        Assert.Equal("Frank", Texto(Obtener(meta, "autor")));
        Assert.Equal(1, Numero(Obtener(meta, "version")));

        string destino = Path.Combine(_raiz, "descargas", "sub", "copia.bin");
        var res = Dicc(LeerArchivo(db, "bin/1", destino));
        Assert.Equal("bin/1", Texto(Obtener(res, "id")));
        Assert.Equal(Path.GetFullPath(destino), Texto(Obtener(res, "ruta")));
        Assert.Equal(datos.Length, Numero(Obtener(res, "tamanoBytes")));

        byte[] descargado = File.ReadAllBytes(destino);
        Assert.Equal(datos, descargado);
        Assert.Equal(
            Convert.ToHexString(SHA256.HashData(datos)),
            Convert.ToHexString(SHA256.HashData(descargado)));
    }

    [Fact]
    public void LeerArchivo_Inexistente_Y_RutaLocalInexistente_LanzanError()
    {
        string db = Conectar(":memory:");
        Assert.Contains("no existe", Assert.Throws<RuntimeError>(() => LeerArchivo(db, "no/existe", Path.Combine(_raiz, "x.bin"))).Message);
        Assert.Contains("no existe", Assert.Throws<RuntimeError>(() => GuardarArchivo(db, "a", Path.Combine(_raiz, "no-existe.bin"))).Message);
    }

    [Fact]
    public void ListarArchivos_ConYSinPrefijo()
    {
        string db = Conectar(":memory:");
        string origen = EscribirArchivoLocal("f.txt", new byte[] { 1, 2, 3 });
        GuardarArchivo(db, "docs/a", origen);
        GuardarArchivo(db, "docs/b", origen);
        GuardarArchivo(db, "img/c", origen);

        Assert.Equal(3, Lista(ListarArchivos(db)).Count);
        var conPrefijo = Lista(ListarArchivos(db, "docs/")).Select(Dicc).Select(d => Texto(Obtener(d, "id"))).OrderBy(x => x, StringComparer.Ordinal).ToList();
        Assert.Equal(new[] { "docs/a", "docs/b" }, conPrefijo);
        Assert.Empty(Lista(ListarArchivos(db, "zzz/")));
    }

    [Fact]
    public void EliminarArchivo_Existente_Inexistente()
    {
        string db = Conectar(":memory:");
        string origen = EscribirArchivoLocal("f.txt", new byte[] { 9, 8, 7 });
        GuardarArchivo(db, "x", origen);

        Assert.True(Logico(EliminarArchivo(db, "x")));
        Assert.False(Logico(EliminarArchivo(db, "x")));
        Assert.False(Logico(ExisteArchivo(db, "x")));
        Assert.Empty(Lista(ListarArchivos(db)));
    }

    #endregion

    #region Concurrencia

    [Fact]
    public async Task Concurrencia_EscriturasYLecturasParalelas_SobreUnaConexion()
    {
        string db = Conectar(RutaDb("paralelo.db"));
        var tareas = new List<Task>();

        for (int t = 0; t < 4; t++)
        {
            int hilo = t;
            tareas.Add(Task.Run(() =>
            {
                for (int i = 0; i < 25; i++)
                    Insertar(db, "paralelo", D(("hilo", N(hilo)), ("i", N(i))));
            }));
        }
        for (int t = 0; t < 4; t++)
        {
            tareas.Add(Task.Run(() =>
            {
                for (int i = 0; i < 20; i++)
                {
                    Contar(db, "paralelo");
                    Buscar(db, "paralelo", S("$.i >= @min"), D(("parametros", D(("min", N(10))))));
                }
            }));
        }

        await Task.WhenAll(tareas);
        Assert.Equal(100, Numero(Contar(db, "paralelo")));
    }

    [Fact]
    public async Task Concurrencia_TransaccionesParalelas_Serializadas()
    {
        string db = Conectar(RutaDb("txpar.db"));
        var tareas = new List<Task>();
        for (int t = 0; t < 4; t++)
        {
            int hilo = t;
            tareas.Add(Task.Run(() =>
            {
                var interp = new Interpreter();
                var cb = new NativeFunction((_, a) =>
                {
                    string id = Texto(a[0]);
                    for (int i = 0; i < 10; i++)
                        Insertar(id, "tx", D(("hilo", N(hilo)), ("i", N(i))));
                    return N(1);
                }, 1);
                Transaccion(db, cb, interp);
            }));
        }

        await Task.WhenAll(tareas);
        Assert.Equal(40, Numero(Contar(db, "tx")));
    }

    #endregion

    #region Utilidades, créditos y contrato de API

    [Fact]
    public void NuevoId_EsHex24Minusculas_YUnico()
    {
        var ids = new HashSet<string>(StringComparer.Ordinal);
        for (int i = 0; i < 100; i++)
        {
            string id = Texto(NuevoId());
            Assert.True(EsHex24Minusculas(id), $"Id inesperado: {id}");
            Assert.True(ids.Add(id), $"Id duplicado: {id}");
        }
    }

    [Fact]
    public void Creditos_IncluyeVersionDeLiteDB_LicenciaYNotaDeSeguridad()
    {
        var c = Dicc(Creditos());
        Assert.Equal("latinodb", Texto(Obtener(c, "plugin")));
        Assert.Equal("1.0.0", Texto(Obtener(c, "version")));
        Assert.Equal("LiteDB", Texto(Obtener(c, "motor")));
        Assert.Equal("5.0.21", Texto(Obtener(c, "versionMotor")));
        Assert.Equal("MIT", Texto(Obtener(c, "licencia")));
        Assert.False(string.IsNullOrWhiteSpace(Texto(Obtener(c, "autorMotor"))));
        Assert.Contains("cripto.dll", Texto(Obtener(c, "notaSeguridad")));
        Assert.Equal(7, c.Pairs.Count);
    }

    [Fact]
    public void Ensamblado_SeLlamaLatinodb_YExportaExactamente31Funciones()
    {
        var asm = typeof(LatinoDBPlugin).Assembly;
        Assert.Equal("latinodb", asm.GetName().Name);
        Assert.Equal(new Version(1, 0, 0, 0), asm.GetName().Version);

        var esperadas = new[]
        {
            "conectar", "cerrar", "info", "checkpoint", "reconstruir",
            "colecciones", "existeColeccion", "eliminarColeccion", "renombrarColeccion",
            "insertar", "insertarVarios", "obtener", "actualizar", "guardar", "eliminar", "eliminarDonde", "contar",
            "buscar", "buscarUno", "sql", "crearIndice", "eliminarIndice", "indices",
            "transaccion",
            "guardarArchivo", "leerArchivo", "listarArchivos", "existeArchivo", "eliminarArchivo",
            "nuevoId", "creditos"
        };

        var metodos = typeof(LatinoDBPlugin).GetMethods(BindingFlags.Public | BindingFlags.Static)
            .Select(m => (Metodo: m, Atributo: m.GetCustomAttribute<LatinoExtensionAttribute>()))
            .Where(x => x.Atributo is not null && x.Atributo.FunctionName.StartsWith("latinodb.", StringComparison.Ordinal))
            .ToList();

        Assert.Equal(31, metodos.Count);
        var nombres = metodos.Select(x => x.Atributo!.FunctionName["latinodb.".Length..]).ToList();
        Assert.Equal(31, nombres.Distinct(StringComparer.Ordinal).Count());
        Assert.Equal(esperadas.OrderBy(x => x, StringComparer.Ordinal), nombres.OrderBy(x => x, StringComparer.Ordinal));

        foreach (var (metodo, atributo) in metodos)
        {
            string nombre = atributo!.FunctionName["latinodb.".Length..];
            Assert.True(nombre.Length > 0 && char.IsLower(nombre[0]), $"Nombre no camelCase: {nombre}");
            Assert.DoesNotContain('_', nombre);
            Assert.False(string.IsNullOrWhiteSpace(atributo.Help), $"Help vacío en {nombre}");
            Assert.False(string.IsNullOrWhiteSpace(atributo.Returns), $"Returns vacío en {nombre}");
            Assert.NotNull(atributo.Args);

            var parametros = metodo.GetParameters();
            bool firmaValida = parametros.Length == 1 && parametros[0].ParameterType == typeof(List<LatinoObject>);
            bool firmaConInterp = parametros.Length == 2
                                  && parametros[0].ParameterType == typeof(Interpreter)
                                  && parametros[1].ParameterType == typeof(List<LatinoObject>);
            Assert.True(firmaValida || firmaConInterp, $"Firma inválida en {nombre}");
            Assert.Equal(typeof(LatinoObject), metodo.ReturnType);
        }

        // La transacción es la única función que recibe el Interpreter.
        var conInterp = metodos.Where(x => x.Metodo.GetParameters().Length == 2).Select(x => x.Atributo!.FunctionName).ToList();
        Assert.Equal(new[] { "latinodb.transaccion" }, conInterp);
    }

    [Fact]
    public void Validacion_Aridad_Y_Tipos()
    {
        Assert.Contains("acepta entre 1 y 2", Assert.Throws<RuntimeError>(() => LatinoDBPlugin.Conectar(new List<LatinoObject>())).Message);
        Assert.Contains("acepta entre 1 y 2", Assert.Throws<RuntimeError>(() => LatinoDBPlugin.Conectar(new List<LatinoObject> { S("a"), D(), D() })).Message);
        Assert.Contains("'ruta' debe ser cadena", Assert.Throws<RuntimeError>(() => LatinoDBPlugin.Conectar(new List<LatinoObject> { N(1) })).Message);
        Assert.Contains("'db' debe ser cadena", Assert.Throws<RuntimeError>(() => LatinoDBPlugin.Cerrar(new List<LatinoObject> { N(1) })).Message);
        Assert.Contains("acepta exactamente 0", Assert.Throws<RuntimeError>(() => LatinoDBPlugin.NuevoId(new List<LatinoObject> { N(1) })).Message);
        Assert.Contains("acepta exactamente 0", Assert.Throws<RuntimeError>(() => LatinoDBPlugin.Creditos(new List<LatinoObject> { S("x") })).Message);

        string db = Conectar(":memory:");
        Assert.Contains("'doc' debe ser diccionario", Assert.Throws<RuntimeError>(() => Insertar(db, "c", null!)).Message);
        Assert.Contains("'doc' debe ser diccionario", Assert.Throws<RuntimeError>(() => LatinoDBPlugin.Insertar(new List<LatinoObject> { S(db), S("c"), N(1) })).Message);
        Assert.Contains("'coleccion' debe ser cadena", Assert.Throws<RuntimeError>(() => LatinoDBPlugin.Insertar(new List<LatinoObject> { S(db), N(1), D() })).Message);
        Assert.Contains("'docs' debe ser lista", Assert.Throws<RuntimeError>(() => LatinoDBPlugin.InsertarVarios(new List<LatinoObject> { S(db), S("c"), D() })).Message);
        Assert.Contains("'unico' debe ser logico", Assert.Throws<RuntimeError>(() => CrearIndice(db, "c", "x", S("si"))).Message);
        Assert.Contains("'opciones' debe ser diccionario", Assert.Throws<RuntimeError>(() => LatinoDBPlugin.Buscar(new List<LatinoObject> { S(db), S("c"), S(""), N(1) })).Message);
        Assert.Contains("acepta entre 2 y 4", Assert.Throws<RuntimeError>(() => LatinoDBPlugin.Buscar(new List<LatinoObject> { S(db) })).Message);
        Assert.Contains("'funcion' debe ser funcion", Assert.Throws<RuntimeError>(() => Transaccion(db, S("x"))).Message);
    }

    #endregion
}
