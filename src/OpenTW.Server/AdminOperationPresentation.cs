using System.Text.Json;

namespace OpenTW.Server;

internal static class AdminOperationPresentation
{
    private static readonly JsonElement EmptyRequest = JsonSerializer.SerializeToElement(new { });

    public static AdminOperationRecord ForClient(AdminOperationRecord operation) =>
        operation with { Request = EmptyRequest };

    public static AdminRuntimeEvent ForClient(AdminRuntimeEvent item)
    {
        if (!item.Type.StartsWith("operation.", StringComparison.Ordinal) ||
            item.Payload.ValueKind != JsonValueKind.Object)
            return item;
        var fields = item.Payload.EnumerateObject().ToDictionary(property => property.Name,
            property => property.Name.Equals("request", StringComparison.OrdinalIgnoreCase)
                ? EmptyRequest : property.Value);
        return item with { Payload = JsonSerializer.SerializeToElement(fields) };
    }
}
