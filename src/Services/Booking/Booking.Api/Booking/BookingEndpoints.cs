using System.Globalization;
using System.Text.Json;
using Kirala.Auth;

namespace Booking.Api.Booking;

/// <summary>
/// Booking HTTP yüzeyi (booking.yaml). İş kuralı yoktur: başlık/gövde doğrulaması burada,
/// saga <see cref="BookingService"/> içindedir.
/// <para>
/// Doğrulama sırası **sabittir** (paket P3-A2 §2, P6-A): token yoksa middleware her şeyden önce 401
/// döner; token varsa sıra pazar → principal (<c>sub</c>) → idempotency → gövde → iş kuralıdır.
/// Testler bu sıraya dayanır; önceki adımın hatası sonraki adımın hatasını gizler.
/// </para>
/// </summary>
public static class BookingEndpoints
{
    private const string MarketHeader = "X-Market";
    private const string IdempotencyHeader = "Idempotency-Key";

    private static readonly string[] SupportedMarkets = ["US", "DE", "TR", "RU"];

    private static readonly JsonSerializerOptions BodyOptions = new(JsonSerializerDefaults.Web);

    public static IEndpointRouteBuilder MapBookingEndpoints(this IEndpointRouteBuilder app)
    {
        app.MapPost("/api/bookings", CreateBooking).RequireAuthorization(AuthPolicies.Customer);
        app.MapGet("/api/bookings", ListBookings).RequireAuthorization(AuthPolicies.Customer);
        app.MapGet("/api/bookings/{id}", GetBooking).RequireAuthorization();
        app.MapPost("/api/bookings/{id}/cancel", CancelBooking).RequireAuthorization();
        return app;
    }

    private static async Task<IResult> CreateBooking(
        HttpContext context,
        BookingService service,
        CancellationToken cancellationToken)
    {
        var request = context.Request;

        var marketError = ReadMarket(request, out var market);
        if (marketError is not null)
        {
            return marketError;
        }

        var principalError = ReadPrincipal(context, out var customerId);
        if (principalError is not null)
        {
            return principalError;
        }

        var idempotencyError = ReadIdempotencyKey(request, out var idempotencyKey);
        if (idempotencyError is not null)
        {
            return idempotencyError;
        }

        var (body, bodyErrors) = await ReadBodyAsync(request, cancellationToken);
        if (body is null)
        {
            return Problems.RequestInvalid(bodyErrors);
        }

        // İş kuralı (dönem sınırları, catalog, hold, ödeme) saga'da; hata kodu HTTP'ye burada eşlenir.
        var result = await service.CreateAsync(
            new CreateBookingRequest(
                customerId,
                idempotencyKey,
                market,
                body.ItemId!.Value,
                body.Period!.Start!.Value,
                body.Period.End!.Value),
            cancellationToken);

        if (!result.IsSuccess)
        {
            return Problems.FromCode(result.Error!, context);
        }

        var creation = result.Value!;
        var response = BookingResponse.From(creation.Booking);

        // AC-2/D-P3-6: replay 200; ilk oluşturma 201 + Location.
        return creation.Replayed
            ? Results.Ok(response)
            : Results.Created($"/api/bookings/{creation.Booking.Id}", response);
    }

    /// <summary>
    /// AC-1…AC-4 (P14): çağıranın kendi rezervasyonları, yeniden eskiye. <c>limit</c> yoksa 50;
    /// 1…100 dışı/geçersiz değer <c>request.invalid</c> (sessiz kırpma yok).
    /// </summary>
    private static async Task<IResult> ListBookings(
        HttpContext context,
        BookingService service,
        CancellationToken cancellationToken)
    {
        var principalError = ReadPrincipal(context, out var customerId);
        if (principalError is not null)
        {
            return principalError;
        }

        var limitError = ReadLimit(context.Request, out var limit);
        if (limitError is not null)
        {
            return limitError;
        }

        var bookings = await service.ListAsync(customerId, limit, cancellationToken);

        return Results.Ok(bookings.Select(BookingResponse.From).ToArray());
    }

    private static async Task<IResult> GetBooking(
        string id,
        HttpContext context,
        BookingService service,
        CancellationToken cancellationToken)
    {
        var principalError = ReadPrincipal(context, out var customerId);
        if (principalError is not null)
        {
            return principalError;
        }

        // AC-9: biçimsel geçersiz kimlik de "yok" gibi davranır.
        if (!Guid.TryParse(id, out var bookingId))
        {
            return Problems.FromCode(BookingErrors.BookingNotFound, context);
        }

        var result = await service.GetAsync(bookingId, customerId, cancellationToken);

        return result.IsSuccess
            ? Results.Ok(BookingResponse.From(result.Value!))
            : Problems.FromCode(result.Error!, context);
    }

    private static async Task<IResult> CancelBooking(
        string id,
        HttpContext context,
        BookingService service,
        CancellationToken cancellationToken)
    {
        var principalError = ReadPrincipal(context, out var customerId);
        if (principalError is not null)
        {
            return principalError;
        }

        if (!Guid.TryParse(id, out var bookingId))
        {
            return Problems.FromCode(BookingErrors.BookingNotFound, context);
        }

        var result = await service.CancelAsync(bookingId, customerId, cancellationToken);

        return result.IsSuccess
            ? Results.Ok(BookingResponse.From(result.Value!))
            : Problems.FromCode(result.Error!, context);
    }

    /// <summary>AC-10: <c>X-Market</c> zorunlu; <c>US|DE|TR|RU</c> (trim + case-insensitive).</summary>
    private static IResult? ReadMarket(HttpRequest request, out string market)
    {
        market = request.Headers.TryGetValue(MarketHeader, out var values)
            ? values.ToString().Trim().ToUpperInvariant()
            : string.Empty;

        if (market.Length == 0)
        {
            return Problems.MarketRequired();
        }

        return SupportedMarkets.Contains(market, StringComparer.Ordinal)
            ? null
            : Problems.MarketUnknown();
    }

    /// <summary>
    /// D-P6-2/4 (AC-3): kimlik yalnız token <c>sub</c>'ından gelir; istemci başlığı kabul edilmez.
    /// <c>sub</c> yok/boş/UUID değilse 401 <c>auth.invalid_principal</c> döner.
    /// </summary>
    private static IResult? ReadPrincipal(HttpContext context, out Guid customerId)
    {
        var subject = context.User.FindFirst(AuthClaims.Subject)?.Value;

        return Guid.TryParse(subject, out customerId) && customerId != Guid.Empty
            ? null
            : Problems.FromCode(AuthErrors.InvalidPrincipal, context);
    }

    /// <summary>
    /// D-P14-2: <c>limit</c> yoksa 50; varsa tam olarak bir değer ve 1…100 aralığında olmalı.
    /// Kültürden bağımsız <c>int.TryParse</c> (invariant).
    /// </summary>
    private static IResult? ReadLimit(HttpRequest request, out int limit)
    {
        limit = 50;

        if (!request.Query.TryGetValue("limit", out var values))
        {
            return null;
        }

        if (values.Count != 1
            || !int.TryParse(values[0], NumberStyles.Integer, CultureInfo.InvariantCulture, out var parsed)
            || parsed is < 1 or > 100)
        {
            return Problems.RequestInvalid("limit", "invalid");
        }

        limit = parsed;
        return null;
    }

    private static IResult? ReadIdempotencyKey(HttpRequest request, out Guid idempotencyKey)
    {
        idempotencyKey = Guid.Empty;

        if (!request.Headers.TryGetValue(IdempotencyHeader, out var values)
            || string.IsNullOrWhiteSpace(values.ToString()))
        {
            return Problems.RequestInvalid("idempotencyKey", "required");
        }

        return Guid.TryParse(values.ToString().Trim(), out idempotencyKey)
            ? null
            : Problems.RequestInvalid("idempotencyKey", "invalid");
    }

    private static async Task<(CreateBookingBody? Body, IReadOnlyDictionary<string, string[]> Errors)> ReadBodyAsync(
        HttpRequest request,
        CancellationToken cancellationToken)
    {
        CreateBookingBody? body;

        try
        {
            body = await JsonSerializer.DeserializeAsync<CreateBookingBody>(
                request.Body, BodyOptions, cancellationToken);
        }
        catch (JsonException)
        {
            return (null, new Dictionary<string, string[]>(StringComparer.Ordinal)
            {
                ["body"] = ["invalid"],
            });
        }

        if (body is null)
        {
            return (null, new Dictionary<string, string[]>(StringComparer.Ordinal)
            {
                ["body"] = ["required"],
            });
        }

        var errors = new Dictionary<string, string[]>(StringComparer.Ordinal);

        if (body.ItemId is null || body.ItemId == Guid.Empty)
        {
            errors["itemId"] = ["invalid"];
        }

        if (body.Period is null)
        {
            errors["period"] = ["required"];
        }
        else
        {
            if (body.Period.Start is null)
            {
                errors["period.start"] = ["required"];
            }

            if (body.Period.End is null)
            {
                errors["period.end"] = ["required"];
            }
        }

        return errors.Count == 0
            ? (body, errors)
            : (null, errors);
    }
}
