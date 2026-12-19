using System.Buffers.Binary;
using ESeriesWiring.Core.Ista;
using Microsoft.Data.Sqlite;

namespace ESeriesWiring.Tests;

/// <summary>
/// A tiny ISTA on disk, with the tables the import reads but with made-up content: no BMW data belongs into the
/// repository. It has an E87 before and after its facelift and an E84.
/// </summary>
public sealed class MadeUpIsta
{
    const long Chassis = IstaCars.ChassisProperty, Engine = IstaCars.EngineProperty, Steering = IstaCars.SteeringProperty;
    const long E87 = 11, E84 = 12, N52 = 21, N43 = 22, N20 = 23, Left = 31, Right = 32;

    public static readonly byte[] Film = "not really a film"u8.ToArray();

    static readonly byte[] Png = Convert.FromBase64String(
        "iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAYAAAAfFcSJAAAADUlEQVR42mNkYPhfDwAChwGA60e6kgAAAABJRU5ErkJggg==");

    long next = 1000;

    public string Root { get; }

    /// <param name="wire">The colour of a wire in the diagram SP1.</param>
    public MadeUpIsta(string folder, string version = "4.10.10", string wire = "BR/VI")
    {
        Root = Path.Combine(folder, "BMW", "ISPI", "TRIC", "ISTA");
        Directory.CreateDirectory(Path.Combine(Root, "SQLiteDBs"));
        using var index = Create("DiagDocDb", """
            CREATE TABLE RG_VERSION (SUBSYSTEM TEXT, VERSION TEXT, CREATIONDATE TEXT);
            CREATE TABLE XEP_INFOOBJECTS (ID INTEGER, IDENTIFIER TEXT, TITLE_ENGB TEXT, INFOTYPE TEXT);
            CREATE TABLE XEP_IOCONTENTS (ID INTEGER, CONTROLID INTEGER, CONTENT_ENGB INTEGER);
            CREATE TABLE XEP_RULES (ID INTEGER, RULE BLOB);
            CREATE TABLE XEP_DIAGNOSISOBJECTS (ID INTEGER, CONTROLID INTEGER, TITLE_ENGB TEXT, NAME TEXT, NODECLASS INTEGER, GROBZEICHEN TEXT, VERSTECKT INTEGER, SORT_ORDER INTEGER);
            CREATE TABLE XEP_CHARACTERISTICS (ID INTEGER, PARENTID INTEGER, NAME TEXT, TITLE_ENGB TEXT);
            CREATE TABLE XEP_VEHICLES (TYPEKEYID INTEGER, CHARACTERISTICID INTEGER);
            CREATE TABLE VINRANGES (TYPSCHLUESSEL TEXT, PRODUCTIONDATEYEAR TEXT, PRODUCTIONDATEMONTH TEXT);
            CREATE TABLE XEP_REFDIAGNOSISTREE (ID INTEGER, DIAGNOSISOBJECTCONTROLID INTEGER);
            CREATE TABLE XEP_REFINFOOBJECTS (ID INTEGER, INFOOBJECTID INTEGER, LINK_TYPE_ID TEXT);
            CREATE TABLE XEP_INFOSEGMENTS (ID INTEGER, CONTENT_ENGB INTEGER, INFORMATIONSFORMAT TEXT);
            CREATE TABLE XEP_REFINFOSEGMENTS (ID INTEGER, LINKID TEXT, BAUSTEINID INTEGER);
            """);
        using var texts = Create("xmlvalueprimitive_ENGB", "CREATE VIRTUAL TABLE xmlvalueprimitive USING fts5 (id, data);");
        using var common = Create("xmlvalueprimitive_OTHER", "CREATE VIRTUAL TABLE xmlvalueprimitive USING fts5 (id, data);");
        using var streams = Create("streamdataprimitive_OTHER", "CREATE TABLE streamdataprimitive (id INTEGER PRIMARY KEY, stream BLOB);");
        Run(index, "INSERT INTO RG_VERSION VALUES ('DATABASE', $0, '2020-07-01')", version);

        // The cars
        foreach (var (id, property, name) in new[] { (E87, Chassis, "E87"), (E84, Chassis, "E84"), (N52, Engine, "N52"), (N43, Engine, "N43"), (N20, Engine, "N20"), (Left, Steering, "LL"), (Right, Steering, "RL") })
            Run(index, "INSERT INTO XEP_CHARACTERISTICS VALUES ($0, $1, $2, NULL)", id, property, name);
        Car("AA11", E87, N52, Left, 200409, 200702);
        Car("AA12", E87, N43, Left, 200703, 201106);
        Car("AA13", E87, N43, Right, 200703, 201106);
        Car("AA14", E84, N20, Left, 200910, 201506);

        // Complete vehicle > platform > Drive, with a folder that is only for the E84
        Folder(101, 0, "Root", 5058306);
        Folder(102, 101, "PL2");
        Folder(103, 102, "Drive");
        Folder(104, 103, "All-wheel drive", rule: Is(Chassis, E84));
        // Component and signal information > platform > the components and signals
        Folder(201, 0, "Root", 5216642);
        Folder(202, 201, "PL2");
        Folder(203, 202, "Components");
        Folder(204, 203, "Test unit", code: "A1");
        Folder(205, 203, "Not in any diagram", code: "A77");

        // In the WDS too, with another wire colour
        Document(103, "SSP", "SSP-BTS-SP1", "Fuel pump", MadeUpWds.Svg("A1", wire), Is(Engine, N52));
        // After the facelift
        Document(103, "SSP", "SSP-BTS-SP_NEW", "Fuel pump", MadeUpWds.Svg("A1", "SW"), All(Is(Chassis, E87), Built(true, 200703)));
        Document(104, "SSP", "SSP-BTS-SP_E84", "Transfer case", MadeUpWds.Svg("A1", "GN"), Is(Chassis, E84));
        // For motorcycles and for another car
        Document(103, "SSP", "SSP-BTS-SP_BIKE", "Motorcycle", MadeUpWds.Svg("A1", "GN"), null);
        Document(103, "SSP", "SSP-BTS-SP_F30", "Another car", MadeUpWds.Svg("A1", "GN"), Is(Chassis, 99));
        // In no folder: one for the E84, and one that is for no car in particular
        Document(0, "FUB", "FUB-HIL-HI_E84", "Unlocking by hand", "<HELP><DOCUMENTTITLE>Unlocking by hand</DOCUMENTTITLE></HELP>", Is(Chassis, E84));
        Document(0, "FUB", "FUB-HIL-HI_ALL", "For later cars", "<HELP><DOCUMENTTITLE>For later cars</DOCUMENTTITLE></HELP>", null);
        long page = Document(204, "FUB", "FUB-FUB-FB_A1", "How the test unit works", """
            <?xml version="1.0" encoding="UTF-8"?>
            <DIAGNOSISDOCUMENT><FUNCTIONALDESCRIPTION><HEADING>Functional description</HEADING><DOCUMENTTITLE>How the test unit works</DOCUMENTTITLE>
            <CHAPTER><HEADING>Start</HEADING><PARAGRAPH>It <EMPHASIZE>hums</EMPHASIZE>.</PARAGRAPH><GRAPHIC LINKID="G1"/><GRAPHIC LINKID="G2"/></CHAPTER>
            </FUNCTIONALDESCRIPTION></DIAGNOSISDOCUMENT>
            """, null);
        Picture(page, "G1", "PIX-PIX-PNG-1", Png);
        Picture(page, "G2", "GRA-MP4-MP4-1", Film);

        void Car(string type, long chassis, long engine, long steering, int from, int to)
        {
            long id = next++;
            Run(index, "INSERT INTO XEP_CHARACTERISTICS VALUES ($0, 1, $1, NULL)", id, type);
            foreach (long value in new[] { chassis, engine, steering })
                Run(index, "INSERT INTO XEP_VEHICLES VALUES ($0, $1)", id, value);
            foreach (int month in new[] { from, to })
                Run(index, "INSERT INTO VINRANGES VALUES ($0, $1, $2)", type, $"{month / 100}", $"{month % 100:00}");
        }

        void Folder(long control, long parent, string title, long type = 1, string? code = null, byte[]? rule = null)
        {
            long id = next++;
            Run(index, "INSERT INTO XEP_DIAGNOSISOBJECTS VALUES ($0, $1, $2, $2, $3, $4, 0, 0)", id, control, title, type, code);
            if (parent > 0)
                Run(index, "INSERT INTO XEP_REFDIAGNOSISTREE VALUES ($0, $1)", parent, control);
            if (rule != null)
                Run(index, "INSERT INTO XEP_RULES VALUES ($0, $1)", id, rule);
        }

        long Document(long folder, string type, string identifier, string title, string text, byte[]? rule)
        {
            long id = next++, control = next++, content = next++;
            Run(index, "INSERT INTO XEP_INFOOBJECTS VALUES ($0, $1, $2, $3)", id, identifier, title, type);
            Run(index, "INSERT INTO XEP_IOCONTENTS VALUES ($0, $1, $2)", control, id, content);
            if (folder > 0)
                Run(index, "INSERT INTO XEP_REFINFOOBJECTS VALUES ($0, $1, 'DiagobjDocumentLink')", folder, id);
            if (rule != null)
                Run(index, "INSERT INTO XEP_RULES VALUES ($0, $1)", id, rule);
            // Diagrams are in the database for all languages
            Run(type == "SSP" ? common : texts, "INSERT INTO xmlvalueprimitive VALUES ($0, $1)", content.ToString(), text);
            return control;
        }

        void Picture(long control, string link, string format, byte[] data)
        {
            long segment = next++, content = next++;
            Run(index, "INSERT INTO XEP_INFOSEGMENTS VALUES ($0, $1, $2)", segment, content, format);
            Run(index, "INSERT INTO XEP_REFINFOSEGMENTS VALUES ($0, $1, $2)", control, link, segment);
            Run(streams, "INSERT INTO streamdataprimitive VALUES ($0, $1)", content, data);
        }
    }

    // ---- Rules ---------------------------------------------------------------------------------------------------

    public static byte[] Is(long property, long value) => [0x11, .. Number(property), .. Number(value)];

    public static byte[] Built(bool from, int month) => [4, (byte)(from ? 3 : 5), .. Number(month)];

    public static byte[] All(params byte[][] parts) => [1, .. Number(parts.Length)[..4], .. parts.SelectMany(p => p)];

    public static byte[] Any(params byte[][] parts) => [2, .. Number(parts.Length)[..4], .. parts.SelectMany(p => p)];

    public static byte[] Not(byte[] part) => [3, .. part];

    static byte[] Number(long value)
    {
        byte[] data = new byte[8];
        BinaryPrimitives.WriteInt64LittleEndian(data, value);
        return data;
    }

    // ---- The databases -------------------------------------------------------------------------------------------

    SqliteConnection Create(string name, string schema)
    {
        var connection = new SqliteConnection(new SqliteConnectionStringBuilder { DataSource = Path.Combine(Root, "SQLiteDBs", name + ".sqlite"), Pooling = false }.ToString());
        connection.Open();
        Run(connection, schema);
        return connection;
    }

    static void Run(SqliteConnection connection, string sql, params object?[] values)
    {
        using var command = connection.CreateCommand();
        command.CommandText = sql;
        for (int i = 0; i < values.Length; i++)
            command.Parameters.AddWithValue($"${i}", values[i] ?? DBNull.Value);
        command.ExecuteNonQuery();
    }
}
