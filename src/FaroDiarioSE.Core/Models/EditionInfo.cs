using System.Text.Json;
using System.Text.Json.Serialization;

namespace FaroDiarioSE.Core.Models;

public sealed class EditionInfo
{
    public int Id { get; init; }
    public string DateFormatted { get; init; } = string.Empty;
    public DateOnly Date { get; init; }
    public string SupplementLabel { get; init; } = string.Empty;
    public bool IsSupplement => !string.IsNullOrWhiteSpace(SupplementLabel);
    public string Number { get; init; } = string.Empty;
    public string EditionTypeName { get; init; } = "Diário Oficial do Estado de Sergipe";
    public int PageCount { get; init; }

    public string DisplayTitle =>
        IsSupplement
            ? $"{EditionTypeName} — {SupplementLabel} (Ed. {Number} • {PageCount} págs.)"
            : $"{EditionTypeName} (Ed. {Number} • {PageCount} págs.)";

    public string SuggestedFileName
    {
        get
        {
            var datePart = Date.ToString("yyyy-MM-dd");
            var numPart = string.IsNullOrWhiteSpace(Number) ? $"ID{Id}" : $"Ed{Number}";
            var supPart = IsSupplement ? "_Suplemento" : string.Empty;
            return $"Diario_Oficial_SE_{datePart}_{numPart}{supPart}.pdf";
        }
    }
}

public sealed class EditionPageLink
{
    public int EditionId { get; init; }
    public int PageNumber { get; init; }
    public string RelativeLink { get; init; } = string.Empty;
}

internal sealed class EditionsByDateResponse
{
    [JsonPropertyName("erro")]
    public bool Erro { get; set; }

    [JsonPropertyName("msg")]
    public string? Msg { get; set; }

    [JsonPropertyName("data")]
    public string? Data { get; set; }

    [JsonPropertyName("itens")]
    public List<EditionItemDto>? Itens { get; set; }
}

internal sealed class EditionItemDto
{
    [JsonPropertyName("id")]
    public JsonElement Id { get; set; }

    [JsonPropertyName("data")]
    public string? Data { get; set; }

    [JsonPropertyName("suplemento")]
    public JsonElement Suplemento { get; set; }

    [JsonPropertyName("suplemento_nome")]
    public string? SuplementoNome { get; set; }

    [JsonPropertyName("numero")]
    public JsonElement Numero { get; set; }

    [JsonPropertyName("tipo_edicao_nome")]
    public string? TipoEdicaoNome { get; set; }

    [JsonPropertyName("paginas")]
    public JsonElement Paginas { get; set; }
}

internal sealed class EditionImagesResponse
{
    [JsonPropertyName("erro")]
    public bool Erro { get; set; }

    [JsonPropertyName("msg")]
    public string? Msg { get; set; }

    [JsonPropertyName("itens")]
    public List<EditionImageItemDto>? Itens { get; set; }
}

internal sealed class EditionImageItemDto
{
    [JsonPropertyName("id")]
    public JsonElement Id { get; set; }

    [JsonPropertyName("pagina")]
    public JsonElement Pagina { get; set; }

    [JsonPropertyName("link")]
    public string? Link { get; set; }
}
