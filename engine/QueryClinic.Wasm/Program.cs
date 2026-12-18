using System.Runtime.InteropServices.JavaScript;
using System.Text.Json;
using System.Text.Json.Serialization;
using QueryClinic.Rules;

[assembly: System.Runtime.Versioning.SupportedOSPlatform("browser")]

/// <summary>The rule engine as the page sees it: text in, JSON out.</summary>
public static partial class Engine
{
    public static void Main() { }

    [JSExport]
    public static string Catalog() => JsonSerializer.Serialize(
        Clinic.Rules.Select(r => r.Info).ToList(), EngineJson.Default.ListRuleInfo);

    [JSExport]
    public static string Diagnose(string sql) => JsonSerializer.Serialize(Clinic.Diagnose(sql), EngineJson.Default.Diagnosis);

    [JSExport]
    public static string Compare(string original, string rewritten) =>
        JsonSerializer.Serialize(Clinic.Compare(original, rewritten), EngineJson.Default.Comparison);

    [JSExport]
    public static string HideValues(string sql) => Clinic.HideValues(sql);
}

[JsonSourceGenerationOptions(
    PropertyNamingPolicy = JsonKnownNamingPolicy.CamelCase,
    UseStringEnumConverter = true,
    DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull)]
[JsonSerializable(typeof(List<RuleInfo>))]
[JsonSerializable(typeof(Diagnosis))]
[JsonSerializable(typeof(Comparison))]
internal sealed partial class EngineJson : JsonSerializerContext;
