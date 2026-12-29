using System.Globalization;
using Latino.Core.Runtime;
using Latino.Core.Types;
using LiteDB;

namespace Latino.LatinoDB;

/// <summary>
/// Conversión bidireccional entre los tipos de Latino.NET (LatinoObject) y los tipos BSON de LiteDB
/// (SPEC §3). Incluye detección de referencias circulares (ADR-002) y helpers de interoperabilidad.
/// </summary>
internal static class BsonConverter
{
    public const string MensajeCiclo = "Se detectó una referencia circular al convertir el documento a BSON.";

    /// <summary>Convierte un LatinoObject a BsonValue. Lanza RuntimeError si el tipo no es soportado o hay ciclos.</summary>
    public static BsonValue ToBson(LatinoObject valor) =>
        ToBson(valor, new HashSet<object>(ReferenceEqualityComparer.Instance));

    /// <summary>Convierte un diccionario de Latino.NET en BsonDocument (copia nueva, sin mutar el original).</summary>
    public static BsonDocument ToBsonDocument(LatinoDictionary diccionario)
    {
        var visitados = new HashSet<object>(ReferenceEqualityComparer.Instance);
        return DiccionarioABson(diccionario, visitados);
    }

    /// <summary>Convierte un valor BsonValue a su equivalente LatinoObject.</summary>
    public static LatinoObject FromBson(BsonValue valor)
    {
        switch (valor.Type)
        {
            case BsonType.Null:
                return LatinoNull.Instance;
            case BsonType.Boolean:
                return new LatinoBoolean(valor.AsBoolean);
            case BsonType.Int32:
                return new LatinoNumber(valor.AsInt32);
            case BsonType.Int64:
                return new LatinoNumber(valor.AsInt64);
            case BsonType.Double:
                return new LatinoNumber(valor.AsDouble);
            case BsonType.Decimal:
                return new LatinoNumber((double)valor.AsDecimal);
            case BsonType.String:
                return new LatinoString(valor.AsString);
            case BsonType.Array:
            {
                var elementos = new List<LatinoObject>();
                foreach (var item in valor.AsArray)
                    elementos.Add(FromBson(item));
                return new LatinoList(elementos);
            }
            case BsonType.Document:
                return FromBsonDocument(valor.AsDocument);
            case BsonType.ObjectId:
                return new LatinoString(valor.AsObjectId.ToString().ToLowerInvariant());
            case BsonType.Guid:
                return new LatinoString(valor.AsGuid.ToString("D"));
            case BsonType.DateTime:
                return new LatinoString(valor.AsDateTime.ToUniversalTime()
                    .ToString("yyyy-MM-dd'T'HH:mm:ss.fff'Z'", CultureInfo.InvariantCulture));
            case BsonType.Binary:
                return new LatinoString(Convert.ToBase64String(valor.AsBinary));
            default:
                throw new RuntimeError(null!, $"Tipo BSON no soportado al leer: {valor.Type}.");
        }
    }

    /// <summary>Convierte un BsonDocument en un LatinoDictionary con LatinoObjectComparer.Instance.</summary>
    public static LatinoDictionary FromBsonDocument(BsonDocument documento)
    {
        var pares = new Dictionary<LatinoObject, LatinoObject>(LatinoObjectComparer.Instance);
        foreach (var par in documento)
            pares[new LatinoString(par.Key)] = FromBson(par.Value);
        return new LatinoDictionary(pares, false);
    }

    /// <summary>
    /// Reconoce cadenas de exactamente 24 caracteres hexadecimales como ObjectId
    /// (interoperabilidad con bases creadas por LiteDB Studio u otras herramientas).
    /// </summary>
    public static bool TryParseObjectId(string texto, out ObjectId objectId)
    {
        objectId = ObjectId.Empty;
        if (texto is null || texto.Length != 24) return false;
        foreach (char c in texto)
        {
            bool hex = (c >= '0' && c <= '9') || (c >= 'a' && c <= 'f') || (c >= 'A' && c <= 'F');
            if (!hex) return false;
        }
        try
        {
            objectId = new ObjectId(texto);
            return true;
        }
        catch (Exception)
        {
            return false;
        }
    }

    private static BsonValue ToBson(LatinoObject valor, HashSet<object> visitados)
    {
        switch (valor)
        {
            case LatinoNull:
                return BsonValue.Null;
            case LatinoBoolean b:
                return new BsonValue(b.Value);
            case LatinoNumber n:
                return NumeroABson(n.Value);
            case LatinoString s:
                return new BsonValue(s.Value);
            case LatinoList l:
                return ListaABson(l, l.Elements, visitados);
            case LatinoTuple t:
                return ListaABson(t, t.Elements, visitados);
            case LatinoDictionary d:
                return DiccionarioABson(d, visitados);
            default:
                throw new RuntimeError(null!,
                    $"No se puede convertir un valor de tipo '{valor.TypeName}' a BSON. " +
                    "Usa nulo, logico, decimal, cadena, lista, tupla o diccionario.");
        }
    }

    private static BsonValue NumeroABson(double valor)
    {
        if (double.IsNaN(valor) || double.IsInfinity(valor))
            throw new RuntimeError(null!,
                "No se puede guardar NaN o infinito en la base de datos (BSON no los soporta).");

        if (Math.Truncate(valor) == valor)
        {
            if (valor >= int.MinValue && valor <= int.MaxValue)
                return new BsonValue((int)valor);
            // 2^63 es exactamente representable en double; long.MaxValue se redondea a 2^63, por eso se excluye.
            if (valor >= -9223372036854775808.0 && valor < 9223372036854775808.0)
                return new BsonValue((long)valor);
        }
        return new BsonValue(valor);
    }

    private static BsonArray ListaABson(LatinoObject contenedor, List<LatinoObject> elementos, HashSet<object> visitados)
    {
        if (!visitados.Add(contenedor))
            throw new RuntimeError(null!, MensajeCiclo);
        try
        {
            var arreglo = new BsonArray();
            foreach (var elemento in elementos)
                arreglo.Add(ToBson(elemento, visitados));
            return arreglo;
        }
        finally
        {
            visitados.Remove(contenedor);
        }
    }

    private static BsonDocument DiccionarioABson(LatinoDictionary diccionario, HashSet<object> visitados)
    {
        if (!visitados.Add(diccionario))
            throw new RuntimeError(null!, MensajeCiclo);
        try
        {
            var documento = new BsonDocument();
            foreach (var par in diccionario.Pairs)
            {
                if (par.Key is not LatinoString claveLatina)
                    throw new RuntimeError(null!,
                        $"Las claves de un diccionario BSON deben ser cadenas (se recibió '{par.Key.TypeName}').");

                string clave = claveLatina.Value;
                if (clave.Length == 0)
                    throw new RuntimeError(null!, "Las claves de un diccionario BSON no pueden estar vacías.");
                if (clave.IndexOf('\0') >= 0)
                    throw new RuntimeError(null!,
                        "Las claves de un diccionario BSON no pueden contener el carácter nulo ('\\0').");

                documento[clave] = ToBson(par.Value, visitados);
            }
            return documento;
        }
        finally
        {
            visitados.Remove(diccionario);
        }
    }
}
