using System.Text.Json;

namespace Settlement.Api.Events;

/// <summary>
/// Zarf gövdesini v1 sözleşmesine göre çözer. Bozuk JSON kalıcı hatadır; paylaşılan tüketici
/// yeniden dener ve <c>MaxAttempts</c> sonunda DLQ'ya taşır.
/// </summary>
public static class SettlementEventSerializer
{
    private static readonly JsonSerializerOptions SerializerOptions = new(JsonSerializerDefaults.Web);

    public static T Deserialize<T>(ReadOnlyMemory<byte> body, string expectedType)
    {
        try
        {
            var envelope = JsonSerializer.Deserialize<T>(body.Span, SerializerOptions);

            return envelope ?? throw new InvalidOperationException(
                $"settlement.event.invalid_payload: {expectedType} gövdesi boş.");
        }
        catch (JsonException exception)
        {
            throw new InvalidOperationException(
                $"settlement.event.invalid_payload: {expectedType} gövdesi v1 zarfına uymuyor.",
                exception);
        }
    }
}
