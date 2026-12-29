#!/usr/bin/env dotnet
// Empaquetador multiplataforma de Latino.LatinoDB (file-based app .NET 10).
// Uso: dotnet run build_latinodb.cs [-- --core-path <ruta/Latino.Core.dll>]
//      o bien: LATINO_CORE_PATH=<ruta> dotnet run build_latinodb.cs
//
// Genera en dist/:
//   dist/stage/  latinodb.dll, LiteDB.dll, THIRD-PARTY-NOTICES.txt, LICENSE, README.md
//   dist/final/  latinodb-v<version>.zip (determinista: orden ordinal, separador '/',
//                timestamp fijo 2026-01-01T00:00:00Z, permisos Unix 0644)
//                SHA256SUMS.txt (UTF-8 sin BOM, LF estricto, hash minúsculas + dos espacios + nombre)

using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Xml.Linq;

static int Ejecutar(string fileName, IReadOnlyList<string> argumentos, string directorio)
{
    var psi = new ProcessStartInfo
    {
        FileName = fileName,
        WorkingDirectory = directorio,
        UseShellExecute = false,
        RedirectStandardOutput = false,
        RedirectStandardError = false
    };
    foreach (string arg in argumentos)
        psi.ArgumentList.Add(arg);

    using var proceso = Process.Start(psi);
    if (proceso is null)
    {
        Console.Error.WriteLine("No se pudo iniciar: " + fileName);
        return 1;
    }
    proceso.WaitForExit();
    return proceso.ExitCode;
}

static string EncontrarRaiz()
{
    var dir = new DirectoryInfo(Environment.CurrentDirectory);
    while (dir is not null)
    {
        if (File.Exists(Path.Combine(dir.FullName, "Latino.LatinoDB.slnx")))
            return dir.FullName;
        dir = dir.Parent;
    }
    throw new DirectoryNotFoundException("No se encontró Latino.LatinoDB.slnx en el árbol de directorios.");
}

static string? ParsearCorePath(string[] args)
{
    string? resultado = Environment.GetEnvironmentVariable("LATINO_CORE_PATH");
    for (int i = 0; i < args.Length; i++)
    {
        if (args[i] == "--core-path" && i + 1 < args.Length)
            resultado = args[++i];
        else if (args[i].StartsWith("--core-path=", StringComparison.Ordinal))
            resultado = args[i]["--core-path=".Length..];
    }
    return string.IsNullOrWhiteSpace(resultado) ? null : resultado;
}

static bool EsEntradaProhibida(string nombreNormalizado)
{
    string archivo = Path.GetFileName(nombreNormalizado);
    string extension = Path.GetExtension(nombreNormalizado);
    return archivo.Equals("Latino.Core.dll", StringComparison.OrdinalIgnoreCase) ||
           extension.Equals(".pdb", StringComparison.OrdinalIgnoreCase) ||
           archivo.EndsWith(".deps.json", StringComparison.OrdinalIgnoreCase) ||
           (extension.Equals(".dll", StringComparison.OrdinalIgnoreCase) &&
            !archivo.Equals("latinodb.dll", StringComparison.Ordinal) &&
            !archivo.Equals("LiteDB.dll", StringComparison.Ordinal));
}

try
{
    string raiz = EncontrarRaiz();
    string? corePath = ParsearCorePath(args);
    string rutaProyecto = Path.Combine(raiz, "src", "Latino.LatinoDB", "Latino.LatinoDB.csproj");
    string rutaSolucion = Path.Combine(raiz, "Latino.LatinoDB.slnx");
    string dist = Path.Combine(raiz, "dist");
    string stage = Path.Combine(dist, "stage");
    string final = Path.Combine(dist, "final");

    var xml = XDocument.Load(rutaProyecto);
    string version = xml.Root?.Element("PropertyGroup")?.Element("Version")?.Value?.Trim()
        ?? throw new InvalidOperationException("No se encontró <Version> en " + rutaProyecto);
    Console.WriteLine("=== Empaquetado Latino.LatinoDB v" + version + " ===");
    if (corePath is not null)
        Console.WriteLine("Latino.Core: " + corePath);

    string[] propiedadCore = corePath is null
        ? Array.Empty<string>()
        : new[] { "-p:LatinoCorePath=" + corePath };

    // 1. Limpiar y recrear dist/ (stage/ y final/)
    if (Directory.Exists(dist))
        Directory.Delete(dist, recursive: true);
    Directory.CreateDirectory(stage);
    Directory.CreateDirectory(final);
    Console.WriteLine("[1/8] dist/ recreado (dist/stage/ y dist/final/).");

    // 2. Compilar Release el plugin
    var argsBuild = new List<string> { "build", rutaProyecto, "-c", "Release", "--nologo" };
    argsBuild.AddRange(propiedadCore);
    Console.WriteLine("[2/8] dotnet build plugin (Release)...");
    if (Ejecutar("dotnet", argsBuild, raiz) != 0)
    {
        Console.Error.WriteLine("ERROR: dotnet build del plugin falló (fail-fast).");
        return 1;
    }

    // 3. Compilar la solución completa (incluye el proyecto de tests)
    var argsBuildSolucion = new List<string> { "build", rutaSolucion, "-c", "Release", "--nologo" };
    argsBuildSolucion.AddRange(propiedadCore);
    Console.WriteLine("[3/8] dotnet build solución (Release)...");
    if (Ejecutar("dotnet", argsBuildSolucion, raiz) != 0)
    {
        Console.Error.WriteLine("ERROR: dotnet build de la solución falló (fail-fast).");
        return 1;
    }

    // 4. Ejecutar pruebas xUnit en Release (fail-fast)
    var argsTest = new List<string> { "test", rutaSolucion, "-c", "Release", "--no-build", "--nologo" };
    argsTest.AddRange(propiedadCore);
    Console.WriteLine("[4/8] dotnet test (Release, --no-build)...");
    if (Ejecutar("dotnet", argsTest, raiz) != 0)
    {
        Console.Error.WriteLine("ERROR: dotnet test falló (fail-fast).");
        return 1;
    }

    // 5. Verificar la salida del plugin: latinodb.dll + LiteDB.dll presentes, sin Latino.Core.dll
    string salida = Path.Combine(raiz, "src", "Latino.LatinoDB", "bin", "Release", "net10.0");
    string dllPlugin = Path.Combine(salida, "latinodb.dll");
    string dllLiteDb = Path.Combine(salida, "LiteDB.dll");
    if (!File.Exists(dllPlugin))
        throw new FileNotFoundException("No se encontró el DLL compilado: " + dllPlugin);
    if (!File.Exists(dllLiteDb))
        throw new FileNotFoundException("No se encontró LiteDB.dll en la salida del plugin: " + dllLiteDb);
    if (File.Exists(Path.Combine(salida, "Latino.Core.dll")))
        throw new InvalidOperationException("Higiene: Latino.Core.dll NO debe estar en la salida del plugin (" + salida + ").");
    string? nombreReal = Directory.GetFiles(salida)
        .Select(Path.GetFileName)
        .FirstOrDefault(n => string.Equals(n, "latinodb.dll", StringComparison.OrdinalIgnoreCase));
    if (!string.Equals(nombreReal, "latinodb.dll", StringComparison.Ordinal))
        throw new InvalidOperationException("El ensamblado del plugin debe llamarse exactamente 'latinodb.dll' (minúsculas).");
    Console.WriteLine("[5/8] Salida del plugin verificada: latinodb.dll + LiteDB.dll, sin Latino.Core.dll.");

    // 6. Copiar al staging
    var entradas = new (string Nombre, string Origen)[]
    {
        ("latinodb.dll", dllPlugin),
        ("LiteDB.dll", dllLiteDb),
        ("THIRD-PARTY-NOTICES.txt", Path.Combine(raiz, "THIRD-PARTY-NOTICES.txt")),
        ("LICENSE", Path.Combine(raiz, "LICENSE")),
        ("README.md", Path.Combine(raiz, "README.md"))
    };
    foreach (var (nombre, origen) in entradas)
    {
        if (!File.Exists(origen))
            throw new FileNotFoundException("Falta el archivo requerido para el paquete: " + origen);
        File.Copy(origen, Path.Combine(stage, nombre), overwrite: true);
    }

    var esperadosStage = new HashSet<string>(entradas.Select(e => e.Nombre), StringComparer.Ordinal);
    var realesStage = Directory.GetFiles(stage).Select(Path.GetFileName).ToList();
    if (realesStage.Count != esperadosStage.Count || realesStage.Any(n => n is null || !esperadosStage.Contains(n)))
        throw new InvalidOperationException("Contenido inesperado en dist/stage/: " + string.Join(", ", realesStage));
    Console.WriteLine("[6/8] Staging completo: " + string.Join(", ", entradas.Select(e => e.Nombre).OrderBy(n => n, StringComparer.Ordinal)) + ".");

    // 7. ZIP determinista (orden ordinal, '/', timestamp fijo, permisos Unix 0644)
    string nombreZip = "latinodb-v" + version + ".zip";
    string rutaZip = Path.Combine(final, nombreZip);
    var fechaFija = new DateTimeOffset(2026, 1, 1, 0, 0, 0, TimeSpan.Zero);
    const int permisoArchivo = unchecked((int)(0x81A4U << 16)); // 0644 regular

    var archivosZip = entradas
        .Select(e => (Nombre: e.Nombre.Replace('\\', '/'), Ruta: Path.Combine(stage, e.Nombre)))
        .OrderBy(e => e.Nombre, StringComparer.Ordinal)
        .ToList();

    using (var stream = new FileStream(rutaZip, FileMode.Create, FileAccess.Write, FileShare.None))
    using (var zip = new ZipArchive(stream, ZipArchiveMode.Create))
    {
        foreach (var (nombre, ruta) in archivosZip)
        {
            if (nombre.Contains("..", StringComparison.Ordinal) || nombre.StartsWith('/') || nombre.Contains('\\'))
                throw new InvalidOperationException("Ruta insegura en el ZIP: " + nombre);
            if (EsEntradaProhibida(nombre))
                throw new InvalidOperationException("Higiene del ZIP: se rechaza incluir '" + nombre + "'.");
            if (!File.Exists(ruta))
                throw new FileNotFoundException("Falta el archivo requerido para el ZIP: " + ruta);

            var entrada = zip.CreateEntry(nombre, CompressionLevel.Optimal);
            entrada.LastWriteTime = fechaFija;
            entrada.ExternalAttributes = permisoArchivo;
            using var origen = File.OpenRead(ruta);
            using var destino = entrada.Open();
            origen.CopyTo(destino);
        }
    }

    // Verificación posterior del ZIP: conjunto y orden exactos, timestamps fijos, modo 0644, sin entradas prohibidas
    using (var lectura = ZipFile.OpenRead(rutaZip))
    {
        var nombresReales = lectura.Entries.Select(e => e.FullName).ToList();
        var nombresEsperados = archivosZip.Select(a => a.Nombre).ToList();
        if (!nombresReales.SequenceEqual(nombresEsperados, StringComparer.Ordinal))
            throw new InvalidOperationException("El contenido del ZIP no coincide con el esperado: " + string.Join(", ", nombresReales));
        foreach (var entrada in lectura.Entries)
        {
            // El ZIP almacena la fecha DOS en hora local sin desplazamiento: se compara el reloj de pared.
            if (entrada.LastWriteTime.DateTime != fechaFija.DateTime)
                throw new InvalidOperationException("Timestamp no fijo en la entrada del ZIP: " + entrada.FullName);
            if (((entrada.ExternalAttributes >> 16) & 0xFFFF) != 0x81A4)
                throw new InvalidOperationException("Permisos Unix no fijos (0644) en la entrada del ZIP: " + entrada.FullName);
            if (EsEntradaProhibida(entrada.FullName))
                throw new InvalidOperationException("Higiene del ZIP: entrada prohibida '" + entrada.FullName + "'.");
        }
    }
    Console.WriteLine("[7/8] ZIP determinista creado: " + nombreZip + " (" + archivosZip.Count + " entradas).");

    // 8. SHA256SUMS.txt (minúsculas, dos espacios, LF estricto, UTF-8 sin BOM)
    string[] artefactos = { nombreZip };
    var sb = new StringBuilder();
    foreach (string nombre in artefactos)
    {
        byte[] hash = SHA256.HashData(File.ReadAllBytes(Path.Combine(final, nombre)));
        sb.Append(Convert.ToHexStringLower(hash)).Append("  ").Append(nombre).Append('\n');
    }
    byte[] bytesSums = new UTF8Encoding(false).GetBytes(sb.ToString());
    File.WriteAllBytes(Path.Combine(final, "SHA256SUMS.txt"), bytesSums);

    var permitidosFinal = new HashSet<string>(StringComparer.Ordinal) { nombreZip, "SHA256SUMS.txt" };
    var sobrantesFinal = Directory.GetFiles(final).Select(Path.GetFileName).Where(n => n is null || !permitidosFinal.Contains(n)).ToList();
    if (sobrantesFinal.Count > 0)
        throw new InvalidOperationException("Archivos inesperados en dist/final/: " + string.Join(", ", sobrantesFinal));
    if (bytesSums.Length >= 3 && bytesSums[0] == 0xEF && bytesSums[1] == 0xBB && bytesSums[2] == 0xBF)
        throw new InvalidOperationException("SHA256SUMS.txt no debe llevar BOM.");
    if (Encoding.UTF8.GetString(bytesSums).Contains('\r'))
        throw new InvalidOperationException("SHA256SUMS.txt debe usar LF estricto.");
    Console.WriteLine("[8/8] SHA256SUMS.txt generado (LF estricto, sin BOM).");

    Console.WriteLine("=== Artefactos en dist/final/ ===");
    foreach (string nombre in artefactos.Concat(new[] { "SHA256SUMS.txt" }))
    {
        var info = new FileInfo(Path.Combine(final, nombre));
        string hash = Convert.ToHexStringLower(SHA256.HashData(File.ReadAllBytes(info.FullName)));
        Console.WriteLine(string.Format(CultureInfo.InvariantCulture,
            "  {0,-24} {1,9} bytes  sha256={2}", nombre, info.Length, hash));
    }
    Console.WriteLine("=== Archivos en dist/stage/ ===");
    foreach (var (nombre, ruta) in archivosZip)
    {
        var info = new FileInfo(ruta);
        string hash = Convert.ToHexStringLower(SHA256.HashData(File.ReadAllBytes(ruta)));
        Console.WriteLine(string.Format(CultureInfo.InvariantCulture,
            "  {0,-24} {1,9} bytes  sha256={2}", nombre, info.Length, hash));
    }
    Console.WriteLine("=== SHA256SUMS.txt ===");
    Console.Write(sb.ToString());
    Console.WriteLine("=== ZIP: entradas ===");
    using (var lectura = ZipFile.OpenRead(rutaZip))
    {
        foreach (var entrada in lectura.Entries)
            Console.WriteLine(string.Format(CultureInfo.InvariantCulture,
                "  {0,-24} {1,9} bytes  {2:yyyy-MM-ddTHH:mm:ssZ}  modo={3:x4}",
                entrada.FullName, entrada.Length, entrada.LastWriteTime.DateTime, (entrada.ExternalAttributes >> 16) & 0xFFFF));
    }
    Console.WriteLine("OK: empaquetado completado.");
    return 0;
}
catch (Exception ex)
{
    Console.Error.WriteLine("ERROR: " + ex.Message);
    return 1;
}
