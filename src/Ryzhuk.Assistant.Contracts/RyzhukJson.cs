using System.Text.Json;

namespace Ryzhuk.Assistant.Contracts;

/// <summary>
/// Opzioni JSON condivise da API, persistenza e test: snake_case per farle
/// combaciare con gli schema (policy-decision, action-origin) che usano
/// snapshot_required, risk_class, autonomy_mode ecc. Gli enum restano
/// stringhe esplicite via [JsonStringEnumMemberName] su ogni tipo enum
/// (non toccate dalla naming policy, che vale solo per i nomi di proprieta').
/// </summary>
public static class RyzhukJson
{
    public static JsonSerializerOptions Options { get; } = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.SnakeCaseLower,
        PropertyNameCaseInsensitive = true,
        DefaultIgnoreCondition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull,
    };

    /// <summary>
    /// L'etichetta stringa (snake_case, es. "on"/"experimental") con cui un enum viene
    /// serializzato dal contratto (via [JsonStringEnumMemberName]). Usato dove un enum
    /// va incorporato in un campo di tipo string (es. NodeDto.Status/RiskLevel, T-016
    /// requisito 8): senza questo helper si rischia il valore ToString() nativo di C#
    /// ("On", "Experimental"), incoerente con il resto del contratto JSON.
    /// </summary>
    public static string EnumLabel<T>(T value) where T : struct, Enum =>
        JsonSerializer.Serialize(value, Options).Trim('"');
}
