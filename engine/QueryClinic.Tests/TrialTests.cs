using System.Text.Json;
using QueryClinic.Rules;

namespace QueryClinic.Tests;

/// <summary>The rewrites of the model trial, with the comparison as it is now. No model is needed for that.</summary>
public class TrialTests
{
    private static readonly JsonElement[] Rewrites =
        [.. JsonDocument.Parse(File.ReadAllText("results.json")).RootElement.GetProperty("rewrite").EnumerateArray()];

    public static IEnumerable<object[]> Answers =>
        Rewrites.Select((r, i) => new object[] { i, r.GetProperty("model").GetString()!, r.GetProperty("script").GetString()! });

    [Theory]
    [MemberData(nameof(Answers))]
    public void Check_gives_the_published_result(int index, string model, string script)
    {
        var before = File.ReadAllText(Path.Combine("queries", Path.GetFileName(script)));
        var result = Clinic.Compare(before, Rewrites[index].GetProperty("answer").GetString()!);

        Assert.True(Rewrites[index].GetProperty("passesCheck").GetBoolean() == result.Passed, $"{model}, {script}: {result}");
    }
}
