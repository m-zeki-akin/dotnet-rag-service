using System.Text.Json;

namespace RagService.Core.Answering;

/// <summary>The JSON object the model must return; parsed and validated rather than trusted.</summary>
public sealed record ModelAnswer(bool Supported, string Answer, IReadOnlyList<int> Citations)
{
    private static readonly JsonSerializerOptions Json = new() { PropertyNameCaseInsensitive = true };

    /// <summary>
    /// Parses and validates a model reply. A supported answer needs non-empty text and at least one citation, and every
    /// citation must name one of the <paramref name="sourceCount"/> sources given to the model.
    /// </summary>
    public static bool TryParse(string? text, int sourceCount, out ModelAnswer answer, out string error)
    {
        answer = new ModelAnswer(false, "", []);
        var json = StripCodeFence(text ?? "");
        Dto? dto;
        try
        {
            dto = JsonSerializer.Deserialize<Dto>(json, Json);
        }
        catch (JsonException ex)
        {
            error = $"not valid JSON ({ex.Message})";
            return false;
        }

        if (dto?.Supported is not { } supported)
        {
            error = "missing boolean field \"supported\"";
            return false;
        }

        var citations = (dto.Citations ?? []).Distinct().Order().ToArray();
        if (supported)
        {
            if (string.IsNullOrWhiteSpace(dto.Answer))
            {
                error = "\"answer\" is empty although \"supported\" is true";
                return false;
            }
            if (citations.Length == 0)
            {
                error = "\"citations\" is empty although \"supported\" is true";
                return false;
            }
        }

        foreach (var citation in citations)
        {
            if (citation < 1 || citation > sourceCount)
            {
                error = $"citation {citation} does not refer to one of the {sourceCount} sources";
                return false;
            }
        }

        answer = new ModelAnswer(supported, dto.Answer?.Trim() ?? "", citations);
        error = "";
        return true;
    }

    private static string StripCodeFence(string text)
    {
        var trimmed = text.Trim();
        if (!trimmed.StartsWith("```", StringComparison.Ordinal))
            return trimmed;
        var firstNewLine = trimmed.IndexOf('\n');
        var lastFence = trimmed.LastIndexOf("```", StringComparison.Ordinal);
        return firstNewLine > 0 && lastFence > firstNewLine ? trimmed[(firstNewLine + 1)..lastFence].Trim() : trimmed;
    }

    private sealed record Dto(bool? Supported, string? Answer, int[]? Citations);
}
