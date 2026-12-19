// Runs queries on a real SQL Server before and after the fix, and writes down what changed.
//   dotnet run -c Release --project engine/QueryClinic.Measure
// The connection string comes from QUERY_CLINIC_SQL. The program creates its own database, QueryClinicShop.
using System.Diagnostics;
using System.Reflection;
using System.Text.Encodings.Web;
using System.Text.Json;
using Microsoft.Data.SqlClient;
using QueryClinic.Rules;

const string Database = "QueryClinicShop";
const int Runs = 7;
System.Globalization.CultureInfo.CurrentCulture = System.Globalization.CultureInfo.InvariantCulture;

var server = Environment.GetEnvironmentVariable("QUERY_CLINIC_SQL")
    ?? throw new InvalidOperationException("Set QUERY_CLINIC_SQL to the connection string of a SQL Server for tests.");
var output = args.FirstOrDefault() ?? "web/src/lib/measurements.json";

var setup = Stopwatch.StartNew();
CreateShop();
Console.WriteLine($"Shop ready in {setup.Elapsed.TotalSeconds:0} s");

using var work = Open(Database); // runs the queries
using var watch = Open(Database); // reads the counters of the first connection
var session = Scalar<short>(work, "SELECT @@SPID");

var results = new List<object>();
foreach (var test in Cases.All)
{
    var after = test.After ?? OwnFix(test);
    if (Clinic.Diagnose(after).Findings.Any(f => f.Rule == test.Rule)) throw new InvalidOperationException($"{test.Rule}: still there after the fix");

    Execute(work, $"ALTER DATABASE {Database} SET COMPATIBILITY_LEVEL = {test.Compatibility};");

    // One run of each to fill the cache and compare the results, then the measured ones in turns.
    var first = Run(test, test.Before);
    var second = Run(test, after);
    if (test.SameRows && (first.Rows != second.Rows || test.Rule != "select-star" && first.Content != second.Content))
        throw new InvalidOperationException($"{test.Rule}: the fix changed the result, {first.Rows} rows became {second.Rows}");

    var before = new List<Measured>();
    var then = new List<Measured>();
    for (var i = 0; i < Runs; i++)
    {
        before.Add(Run(test, test.Before));
        then.Add(Run(test, after));
    }
    var (a, b) = (Middle(before), Middle(then));
    Console.WriteLine($"{test.Rule,-24} rows {a.Rows,9:N0} -> {b.Rows,9:N0}   pages {a.Pages,9:N0} -> {b.Pages,9:N0}   cpu {a.Cpu,5} -> {b.Cpu,5} ms   time {a.Ms,7:0.0} -> {b.Ms,7:0.0} ms   {test.Setting}");
    Console.WriteLine($"{"",24} cpu before {string.Join(' ', before.Select(x => x.Cpu))}, after {string.Join(' ', then.Select(x => x.Cpu))}");
    results.Add(new
    {
        rule = test.Rule,
        ownFix = test.After == null,
        sameRows = test.SameRows,
        setting = test.Setting,
        before = new { sql = test.Before, rows = a.Rows, pages = a.Pages, cpu = a.Cpu, ms = Math.Round(a.Ms, 1) },
        after = new { sql = after, rows = b.Rows, pages = b.Pages, cpu = b.Cpu, ms = Math.Round(b.Ms, 1) },
    });
}

var report = new
{
    server = Scalar<string>(watch, "SELECT LEFT(@@VERSION, CHARINDEX(' (', @@VERSION) - 1)").Replace("Microsoft ", ""),
    version = Scalar<string>(watch, "SELECT CONVERT(varchar(20), SERVERPROPERTY('ProductVersion'))"),
    measured = DateTime.UtcNow.ToString("yyyy-MM-dd"),
    runs = Runs,
    customers = Scalar<int>(watch, "SELECT COUNT(*) FROM dbo.Customers"),
    orders = Scalar<int>(watch, "SELECT COUNT(*) FROM dbo.Orders"),
    cases = results,
};
File.WriteAllText(output, JsonSerializer.Serialize(report, new JsonSerializerOptions { WriteIndented = true, DefaultIgnoreCondition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull, Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping }).ReplaceLineEndings("\n") + "\n");
Console.WriteLine($"Written to {output}");

// Uses the ready-made fixes of the rule like a reader of the page: one, then a new diagnosis, then the next.
static string OwnFix(Case test)
{
    var sql = test.Before;
    while (Clinic.Diagnose(sql).Findings.FirstOrDefault(f => f.Rule == test.Rule && f.Fix != null) is { } finding)
        sql = Clinic.Apply(sql, finding.Fix!.Edits);
    return sql != test.Before ? sql : throw new InvalidOperationException($"{test.Rule}: no ready-made fix");
}

Measured Run(Case test, string sql)
{
    var start = Counters();
    using var command = new SqlCommand("SET NOCOUNT ON;\n" + sql, work) { CommandTimeout = 300 };
    if (sql.Contains("@customer")) command.Parameters.AddWithValue("@customer", Cases.Customer);

    long rows = 0, content = 0;
    var clock = Stopwatch.StartNew();
    using (var reader = command.ExecuteReader())
    {
        var values = new object[reader.FieldCount];
        while (reader.Read())
        {
            reader.GetValues(values);
            var row = 17L;
            foreach (var value in values) row = row * 31 + value.GetHashCode();
            content += row; // a sum, because the order of the rows does not matter
            rows++;
        }
    }
    clock.Stop();
    var end = Counters();
    if (test.Undo != null)
    {
        // An update returns no rows, so count the changed ones and put them back.
        rows = Scalar<int>(work, "SELECT COUNT(*) FROM dbo.Orders WHERE Status = 'Ready'");
        Execute(work, test.Undo);
    }
    return new Measured(rows, content, end.Pages - start.Pages, clock.Elapsed.TotalMilliseconds, end.Cpu - start.Cpu);
}

(long Pages, int Cpu) Counters()
{
    using var command = new SqlCommand("SELECT logical_reads, cpu_time FROM sys.dm_exec_sessions WHERE session_id = @id", watch);
    command.Parameters.AddWithValue("@id", session);
    using var reader = command.ExecuteReader();
    reader.Read();
    return (reader.GetInt64(0), reader.GetInt32(1));
}

// The middle value of each number; a single slow run does not count.
static Measured Middle(List<Measured> runs)
{
    T Median<T>(Func<Measured, T> number) => runs.Select(number).Order().ElementAt(runs.Count / 2);
    return new Measured(runs[0].Rows, runs[0].Content, Median(r => r.Pages), Median(r => r.Ms), Median(r => r.Cpu));
}

void CreateShop()
{
    using (var master = Open("master"))
    {
        Execute(master, $"IF DB_ID('{Database}') IS NOT NULL BEGIN ALTER DATABASE {Database} SET SINGLE_USER WITH ROLLBACK IMMEDIATE; DROP DATABASE {Database}; END; CREATE DATABASE {Database}; ALTER DATABASE {Database} SET RECOVERY SIMPLE;");
    }
    using var stream = Assembly.GetExecutingAssembly().GetManifestResourceStream("QueryClinic.Measure.shop.sql")!;
    using var shop = Open(Database);
    Execute(shop, new StreamReader(stream).ReadToEnd());
}

SqlConnection Open(string database)
{
    var connection = new SqlConnection(new SqlConnectionStringBuilder(server) { InitialCatalog = database, Pooling = false }.ConnectionString);
    connection.Open();
    return connection;
}

static void Execute(SqlConnection connection, string sql)
{
    using var command = new SqlCommand(sql, connection) { CommandTimeout = 300 };
    command.ExecuteNonQuery();
}

static T Scalar<T>(SqlConnection connection, string sql)
{
    using var command = new SqlCommand(sql, connection);
    return (T)command.ExecuteScalar();
}

internal sealed record Measured(long Rows, long Content, long Pages, double Ms, int Cpu);
