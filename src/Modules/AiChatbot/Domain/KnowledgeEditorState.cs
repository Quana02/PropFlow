using System.Text;
using System.Text.Json;

namespace PropFlow.Modules.AiChatbot.Domain;

internal static class KnowledgeEditorState
{
    private const int MaxBytes = 256 * 1024;

    public static string ReadText(string state)
    {
        if (Encoding.UTF8.GetByteCount(state) > MaxBytes)
            throw new KnowledgeValidationException("Định dạng tài liệu vượt quá 256 KB.");

        try
        {
            using var document = JsonDocument.Parse(state);
            var root = document.RootElement;
            if (root.ValueKind != JsonValueKind.Object || !root.TryGetProperty("version", out var version) ||
                version.ValueKind != JsonValueKind.Number || !version.TryGetInt32(out var number) || number != 1 ||
                !root.TryGetProperty("nodes", out var nodes) || nodes.ValueKind != JsonValueKind.Array)
                throw InvalidState();

            var text = new StringBuilder();
            foreach (var node in nodes.EnumerateArray()) AppendText(node, text);
            return text.ToString();
        }
        catch (Exception exception) when (exception is JsonException or InvalidOperationException) { throw InvalidState(); }
    }

    private static void AppendText(JsonElement node, StringBuilder text)
    {
        if (node.ValueKind == JsonValueKind.String)
        {
            text.Append(node.GetString());
            return;
        }

        if (node.ValueKind != JsonValueKind.Object || !node.TryGetProperty("tag", out var type) ||
            type.ValueKind != JsonValueKind.String || !node.TryGetProperty("children", out var children) ||
            children.ValueKind != JsonValueKind.Array)
            throw InvalidState();

        var tag = type.GetString();
        if (tag is not ("p" or "div" or "span" or "br" or "hr" or "h1" or "h2" or "h3" or "b" or "strong" or
            "i" or "em" or "u" or "s" or "strike" or "ol" or "ul" or "li" or "blockquote" or "pre" or "code" or
            "table" or "thead" or "tbody" or "tfoot" or "tr" or "th" or "td" or "font")) throw InvalidState();
        var block = tag is "p" or "div" or "h1" or "h2" or "h3" or "blockquote" or "li" or "table" or "tr" or "pre";
        if (block || tag is "br" or "hr") AddLineBreak(text);
        foreach (var child in children.EnumerateArray()) AppendText(child, text);
        if (block) AddLineBreak(text);
        if (tag is "td" or "th") text.Append('\t');
    }

    private static void AddLineBreak(StringBuilder text)
    {
        if (text.Length > 0 && text[^1] != '\n') text.Append('\n');
    }

    private static KnowledgeValidationException InvalidState() => new("Định dạng tài liệu không hợp lệ.");
}
