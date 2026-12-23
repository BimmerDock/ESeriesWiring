using System.Buffers.Binary;
using BimmerDock.Ista;
using Microsoft.Data.Sqlite;

namespace ESeriesWiring.Tests;

/// <summary>
/// A tiny ISTA on disk, with the tables the import reads but with made-up content: no BMW data belongs into the
/// repository. It has an E87 before and after its facelift and an E84.
/// </summary>
public sealed class MadeUpIsta
{
    const long Chassis = IstaCars.ChassisProperty, Engine = IstaCars.EngineProperty, Steering = IstaCars.SteeringProperty;
    const long E87 = 11, E84 = 12, N52 = 21, N43 = 22, N20 = 23, Left = 31, Right = 32, F30 = 13, E36 = 14, Sales = 63826443;
    const long Xenon = 51, Heater = 52, Alpina = 53, Ihka = 61, Ihkr = 62, Phone = 71;

    public static readonly byte[] Film = "not really a film"u8.ToArray();

    static readonly byte[] Png = Convert.FromBase64String(
        "iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAYAAAAfFcSJAAAADUlEQVR42mNkYPhfDwAChwGA60e6kgAAAABJRU5ErkJggg==");

    /// <summary>One bus with two control units, one of them with another name in some cars; made like the bus diagrams of ISTA.</summary>
    public const string BusDiagram = """
        <svg viewBox="0 0 4000 2000" xmlns="http://www.w3.org/2000/svg"><title>Bordnetztopologiediagramm</title>
        <style type="text/css"> .busline {stroke:#000000;stroke-width:10px;fill:none;} .bustext {font-size:42px;fill:#000000} text.default {font-size:40px;fill:#000000} rect.default {fill:#FFFFFF;stroke:#000000;stroke-width:5px}</style>
        <g id="BusGroups"><g id="K-CAN"><path class="busline" d="M100,100h500"/><text class="bustext" x="100" y="80">K-CAN</text></g></g>
        <g id="ECUGroups"><rect id="box0-JBE" class="default" x="600" y="50" width="245" height="95"/><text id="JBE" class="default" x="650" y="110">JBE</text>
        <rect class="default" x="50" y="50" width="245" height="95"/><text id="CTM" class="default" x="60" y="110" visibility="hidden">CTM</text><text id="SHD" class="default" x="60" y="110">SHD</text></g></svg>
        """;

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
            CREATE TABLE VINRANGES (VINBANDFROM TEXT, VINBANDTO TEXT, TYPSCHLUESSEL TEXT, PRODUCTIONDATEYEAR TEXT, PRODUCTIONDATEMONTH TEXT, GEARBOX_TYPE TEXT, VIN17_4_7 TEXT);
            CREATE TABLE VINRANGES_CKDALL (VINBANDFROM TEXT, VINBANDTO TEXT, TYPSCHLUESSEL TEXT, PACKAGINGDATEYEAR TEXT, PACKAGINGDATEMONTH TEXT, GEARBOX_TYPE TEXT, VIN17_4_7 TEXT);
            CREATE TABLE XEP_SALAPAS (ID INTEGER, NAME TEXT, TITLE_ENGB TEXT);
            CREATE TABLE XEP_ECUCLIQUES (ID INTEGER, CLIQUENKURZBEZEICHNUNG TEXT, TITLE_ENGB TEXT);
            CREATE TABLE XEP_EQUIPMENT (ID INTEGER, NAME TEXT, TITLE_ENGB TEXT);
            CREATE TABLE STD_TYPEKEY_SA_LINK (VEHICLETYPE_ID INTEGER, SALAPA_OID INTEGER, VERB TEXT, VBA_SOP TEXT, VBA_EOP TEXT);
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
        foreach (var (id, property, name) in new[] { (E87, Chassis, "E87"), (E84, Chassis, "E84"), (N52, Engine, "N52"), (N43, Engine, "N43"), (N20, Engine, "N20"), (Left, Steering, "LL"), (Right, Steering, "RL"), (F30, Chassis, "F30"), (E36, Chassis, "E36") })
            Run(index, "INSERT INTO XEP_CHARACTERISTICS VALUES ($0, $1, $2, NULL)", id, property, name);
        Car("AA11", E87, N52, Left, 200409, 200702);
        Car("AA12", E87, N43, Left, 200703, 201106);
        Car("AA13", E87, N43, Right, 200703, 201106);
        Car("AA14", E84, N20, Left, 200910, 201506);
        Car("AA15", F30, N20, Left, 201201, 201801);
        Car("AA16", E36, N52, Left, 199201, 199801);
        Run(index, "INSERT INTO XEP_CHARACTERISTICS VALUES (41, $0, '130I', '130i')", Sales);
        Run(index, "INSERT INTO XEP_VEHICLES SELECT ID, 41 FROM XEP_CHARACTERISTICS WHERE NAME = 'AA11'");
        // The last seven characters; the car with the AA19 in its number is of the type AA12, as with cars for the USA
        Numbers("VINRANGES", "VA10000", "VA10999", "AA11", 200503, "M", "AA11");
        Numbers("VINRANGES", "VA11000", "VA11000", "AA12", 200703, "A", "AA19");
        Numbers("VINRANGES", "VA20000", "VA29999", "AA14", 201001, null, null);
        Numbers("VINRANGES", "VF10000", "VF10999", "AA15", 201301, "A", "AA15");
        Numbers("VINRANGES", "VA10500", "VA10600", "AA15", 201501, "A", "AA15");
        Numbers("VINRANGES", "0010000", "0010999", "AA16", 199305, "M", "AA16");
        Numbers("VINRANGES_CKDALL", "VA10000", "VA10999", "AA11", 200504, "M", "AA11");
        Numbers("VINRANGES_CKDALL", "VK10000", "VK10999", "AA13", 200801, "M", "AA13");

        // What the cars could have: the list of the first type starts after its first cars, and the E84 has none
        Run(index, """
            INSERT INTO XEP_SALAPAS VALUES (51, '522', 'Xenon light'), (52, '536', 'Auxiliary heating'), (53, '920', 'Alpina'), (54, '999', 'Not in any rule');
            INSERT INTO XEP_ECUCLIQUES VALUES (61, 'ihka', 'Automatic air conditioning'), (62, 'ihkr', 'Air conditioning');
            INSERT INTO XEP_EQUIPMENT VALUES (71, 'phone a', 'Telephone connection available?');
            """);
        foreach (var (type, option, from) in new[] { ("AA11", Xenon, "2006-03"), ("AA12", Xenon, "2007-03"), ("AA12", Heater, "2007-09"), ("AA12", 54, "2007-03") })
            Run(index, "INSERT INTO STD_TYPEKEY_SA_LINK SELECT ID, $1, 'O', $2, '2011-06-30 00:00:00' FROM XEP_CHARACTERISTICS WHERE NAME = $0", type, option, from + "-01 00:00:00");

        // Complete vehicle > platform > Drive, with a folder that is only for the E84
        Folder(101, 0, "Root", 5058306);
        Folder(102, 101, "PL2");
        Folder(103, 102, "Drive");
        Folder(104, 103, "All-wheel drive", rule: Is(Chassis, E84));
        Folder(105, 103, "Headlight", rule: All(Is(Chassis, E87), Option(Xenon)));
        Folder(106, 103, "Headlight", rule: All(Is(Chassis, E87), Not(Option(Xenon))));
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
        // For cars with certain equipment
        Document(105, "SSP", "SSP-BTS-SP_XENON", "Low beam", MadeUpWds.Svg("A1", "GE"), All(Is(Chassis, E87), Option(Xenon)));
        Document(106, "SSP", "SSP-BTS-SP_HALOGEN", "Low beam", MadeUpWds.Svg("A1", "GE"), All(Is(Chassis, E87), Not(Option(Xenon))));
        Document(103, "SSP", "SSP-BTS-SP_HEATER", "Auxiliary heating", MadeUpWds.Svg("A1", "RT"), All(Is(Chassis, E87), Option(Heater), Any(Unit(Ihka), Unit(Ihkr))));
        Document(103, "SSP", "SSP-BTS-SP_ALPINA", "Boost pressure", MadeUpWds.Svg("A1", "RT"), All(Is(Chassis, E87), Any(Option(Alpina), Other(Phone))));
        // The buses of the cars before and after the facelift
        Document(0, "BNT", "BNT-BNT-E87_03_2004", "Bordnetztopologiediagramm", BusDiagram, All(Is(Chassis, E87), Built(false, 200702)));
        Document(0, "BNT", "BNT-BNT-E87_03_2007", "Bordnetztopologiediagramm", BusDiagram, All(Is(Chassis, E87), Built(true, 200703)));
        Document(0, "BNT", "BNT-XML-E87", "Bordnetztopologiediagramm", "<EcuTreeConfiguration/>", Is(Chassis, E87));
        // For motorcycles and for another car
        Document(103, "SSP", "SSP-BTS-SP_BIKE", "Motorcycle", MadeUpWds.Svg("A1", "GN"), null);
        Document(103, "SSP", "SSP-BTS-SP_F30", "Another car", MadeUpWds.Svg("A1", "GN"), Is(Chassis, 99));
        // In no folder: one for the E84, and one that is for no car in particular
        Document(0, "FUB", "FUB-HIL-HI_E84", "Unlocking by hand", "<HELP><DOCUMENTTITLE>Unlocking by hand</DOCUMENTTITLE></HELP>", Is(Chassis, E84));
        Document(0, "FUB", "FUB-HIL-HI_ALL", "For later cars", "<HELP><DOCUMENTTITLE>For later cars</DOCUMENTTITLE></HELP>", null);
        // The change is given with its day
        Document(0, "FUB", "FUB-HIL-HI_DAY", "Unlocking by remote control", "<HELP><DOCUMENTTITLE>Unlocking by remote control</DOCUMENTTITLE></HELP>", All(Is(Chassis, E84), BuiltOn(true, new DateTime(2012, 3, 15))));
        long page = Document(204, "FUB", "FUB-FUB-FB_A1", "How the test unit works", """
            <?xml version="1.0" encoding="UTF-8"?>
            <DIAGNOSISDOCUMENT><FUNCTIONALDESCRIPTION><HEADING>Functional description</HEADING><DOCUMENTTITLE>How the test unit works</DOCUMENTTITLE>
            <CHAPTER><HEADING>Start</HEADING><PARAGRAPH>It <EMPHASIZE>hums</EMPHASIZE>.</PARAGRAPH><GRAPHIC LINKID="G1"/><GRAPHIC LINKID="G2"/></CHAPTER>
            <CHAPTER><HEADING>End</HEADING><GRAPHIC LINKID="G3"/></CHAPTER>
            </FUNCTIONALDESCRIPTION></DIAGNOSISDOCUMENT>
            """, null);
        // The same picture in two places of the page: ISTA has both links in one row
        Picture(page, "G1,G3", "PIX-PIX-PNG-1", Png);
        Picture(page, "G2", "GRA-MP4-MP4-1", Film);

        void Car(string type, long chassis, long engine, long steering, int from, int to)
        {
            long id = next++;
            Run(index, "INSERT INTO XEP_CHARACTERISTICS VALUES ($0, 1, $1, NULL)", id, type);
            foreach (long value in new[] { chassis, engine, steering })
                Run(index, "INSERT INTO XEP_VEHICLES VALUES ($0, $1)", id, value);
            foreach (int month in new[] { from, to })
                Run(index, "INSERT INTO VINRANGES VALUES (NULL, NULL, $0, $1, $2, NULL, NULL)", type, $"{month / 100}", $"{month % 100:00}");
        }

        void Numbers(string table, string first, string last, string type, int month, string? gearbox, string? vin) =>
            Run(index, $"INSERT INTO {table} VALUES ($0, $1, $2, $3, $4, $5, $6)", first, last, type, $"{month / 100}", $"{month % 100:00}", gearbox, vin);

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
            Run(type is "SSP" or "BNT" ? common : texts, "INSERT INTO xmlvalueprimitive VALUES ($0, $1)", content.ToString(), text);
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

    public static byte[] BuiltOn(bool from, DateTime day) => [0x13, (byte)(from ? 3 : 5), .. Number(day.Ticks)];

    public static byte[] All(params byte[][] parts) => [1, .. Number(parts.Length)[..4], .. parts.SelectMany(p => p)];

    public static byte[] Any(params byte[][] parts) => [2, .. Number(parts.Length)[..4], .. parts.SelectMany(p => p)];

    public static byte[] Not(byte[] part) => [3, .. part];

    public static byte[] Option(long id) => [0x0E, .. Number(id)];

    public static byte[] Unit(long id) => [0x0C, .. Number(id)];

    public static byte[] Other(long id) => [0x0D, .. Number(id)];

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
