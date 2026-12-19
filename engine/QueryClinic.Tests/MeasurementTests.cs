using System.Text.Json;
using QueryClinic.Rules;

namespace QueryClinic.Tests;

/// <summary>The published measurements have to describe the rules as they are now. No SQL Server is needed for that.</summary>
public class MeasurementTests
{
    private static readonly JsonElement[] Cases =
        [.. JsonDocument.Parse(File.ReadAllText("measurements.json")).RootElement.GetProperty("cases").EnumerateArray()];

    public static IEnumerable<object[]> Measured =>
        Cases.Select((c, i) => new object[] { i, c.GetProperty("rule").GetString()! });

    [Theory]
    [MemberData(nameof(Measured))]
    public void Measured_fix_is_the_current_fix(int index, string rule)
    {
        var sql = Cases[index].GetProperty("before").GetProperty("sql").GetString()!;
        var after = Cases[index].GetProperty("after").GetProperty("sql").GetString()!;

        Assert.Contains(Clinic.Diagnose(sql).Findings, f => f.Rule == rule);
        Assert.DoesNotContain(Clinic.Diagnose(after).Findings, f => f.Rule == rule);

        if (!Cases[index].GetProperty("ownFix").GetBoolean()) return;
        while (Clinic.Diagnose(sql).Findings.FirstOrDefault(f => f.Rule == rule && f.Fix != null) is { } finding)
            sql = Clinic.Apply(sql, finding.Fix!.Edits);
        Assert.Equal(after, sql);
    }
}
