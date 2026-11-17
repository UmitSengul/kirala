using System.Text.Json;
using Kirala.Auth;
using Payment.Api.Providers;

namespace Payment.Api.Payments;

/// <summary>
/// Payment HTTP yüzeyi (payment.yaml). İş kuralı yoktur: başlık/gövde doğrulaması burada,
/// durum makinesi ve outbox <see cref="PaymentService"/> içindedir.
/// <para>
/// Doğrulama sırası **sabittir**: simülasyon başlığı → idempotency anahtarı → gövde → iş kuralı.
/// D-P5-6: Production'da simülasyon başlığı yok sayılmaz; açıkça 400 döner.
/// </para>
/// </summary>
public static class PaymentEndpoints
{
    private const string IdempotencyHeader = "Idempotency-Key";
    private const string SimulationHeader = "X-Payment-Simulation";

    private static readonly JsonSerializerOptions BodyOptions = new(JsonSerializerDefaults.Web);

    public static IEndpointRouteBuilder MapPaymentEndpoints(this IEndpointRouteBuilder app)
    {
        // P6-C1 (AC-20): beş iş ucu servis token'ı ister; /health Program'da anonim kalır.
        var api = app.MapGroup("/api/payments").RequireAuthorization(AuthPolicies.Service);

        api.MapPost("/authorize", Authorize);
        api.MapGet("/{id}", Get);
        api.MapPost("/{id}/capture", Capture);
        api.MapPost("/{id}/void", Void);
        api.MapPost("/{id}/refund", Refund);
        return app;
    }

    private static async Task<IResult> Authorize(
        HttpContext context,
        PaymentService service,
        IHostEnvironment environment,
        CancellationToken cancellationToken)
    {
        var simulationError = ReadSimulation(context.Request, environment, out var simulation);
        if (simulationError is not null)
        {
            return simulationError;
        }

        var idempotencyError = ReadIdempotencyKey(context.Request, out var idempotencyKey);
        if (idempotencyError is not null)
        {
            return idempotencyError;
        }

        var (body, bodyErrors) = await ReadAuthorizeBodyAsync(context.Request, cancellationToken);
        if (body is null)
        {
            return Problems.RequestInvalid(bodyErrors);
        }

        var result = await service.AuthorizeAsync(
            new AuthorizePaymentRequest(
                body.BookingId!.Value,
                body.CustomerId!.Value,
                body.Amount!.Value,
                body.Currency!,
                idempotencyKey,
                simulation),
            cancellationToken);

        if (!result.IsSuccess)
        {
            return Problems.FromCode(result.Error!, context);
        }

        var creation = result.Value!;
        var response = PaymentResponse.From(creation.Payment);

        // AC-1: replay 200; ilk yetkilendirme 201 + Location.
        return creation.Replayed
            ? Results.Ok(response)
            : Results.Created($"/api/payments/{creation.Payment.Id}", response);
    }

    private static async Task<IResult> Get(
        string id,
        HttpContext context,
        PaymentService service,
        CancellationToken cancellationToken)
    {
        if (!Guid.TryParse(id, out var paymentId))
        {
            return Problems.FromCode(PaymentErrors.PaymentNotFound, context);
        }

        var result = await service.GetAsync(paymentId, cancellationToken);

        return result.IsSuccess
            ? Results.Ok(PaymentResponse.From(result.Value!))
            : Problems.FromCode(result.Error!, context);
    }

    private static async Task<IResult> Capture(
        string id,
        HttpContext context,
        PaymentService service,
        IHostEnvironment environment,
        CancellationToken cancellationToken)
    {
        var simulationError = ReadSimulation(context.Request, environment, out var simulation);
        if (simulationError is not null)
        {
            return simulationError;
        }

        var idempotencyError = ReadIdempotencyKey(context.Request, out _);
        if (idempotencyError is not null)
        {
            return idempotencyError;
        }

        if (!Guid.TryParse(id, out var paymentId))
        {
            return Problems.FromCode(PaymentErrors.PaymentNotFound, context);
        }

        var result = await service.CaptureAsync(paymentId, simulation, cancellationToken);

        return result.IsSuccess
            ? Results.Ok(PaymentResponse.From(result.Value!))
            : Problems.FromCode(result.Error!, context);
    }

    private static async Task<IResult> Void(
        string id,
        HttpContext context,
        PaymentService service,
        IHostEnvironment environment,
        CancellationToken cancellationToken)
    {
        var simulationError = ReadSimulation(context.Request, environment, out _);
        if (simulationError is not null)
        {
            return simulationError;
        }

        if (!Guid.TryParse(id, out var paymentId))
        {
            return Problems.FromCode(PaymentErrors.PaymentNotFound, context);
        }

        var result = await service.VoidAsync(paymentId, cancellationToken);

        return result.IsSuccess
            ? Results.Ok(PaymentResponse.From(result.Value!))
            : Problems.FromCode(result.Error!, context);
    }

    private static async Task<IResult> Refund(
        string id,
        HttpContext context,
        PaymentService service,
        IHostEnvironment environment,
        CancellationToken cancellationToken)
    {
        var simulationError = ReadSimulation(context.Request, environment, out _);
        if (simulationError is not null)
        {
            return simulationError;
        }

        var idempotencyError = ReadIdempotencyKey(context.Request, out var idempotencyKey);
        if (idempotencyError is not null)
        {
            return idempotencyError;
        }

        if (!Guid.TryParse(id, out var paymentId))
        {
            return Problems.FromCode(PaymentErrors.PaymentNotFound, context);
        }

        var (body, valid) = await ReadRefundBodyAsync(context.Request, cancellationToken);
        if (!valid || body is null)
        {
            return Problems.RequestInvalid("body", "invalid");
        }

        var result = await service.RefundAsync(
            paymentId,
            new RefundRequest(body.Amount, body.Reason),
            idempotencyKey,
            cancellationToken);

        return result.IsSuccess
            ? Results.Ok(RefundResponse.From(result.Value!))
            : Problems.FromCode(result.Error!, context);
    }

    /// <summary>
    /// D-P5-6: başlık yalnız Development'ta; diğer ortamlarda istek 400 <c>simulation.not_allowed</c>.
    /// Bilinmeyen değer <c>request.invalid</c>.</summary>
    private static IResult? ReadSimulation(
        HttpRequest request,
        IHostEnvironment environment,
        out SimulationOutcome simulation)
    {
        simulation = SimulationOutcome.Ok;

        if (!request.Headers.TryGetValue(SimulationHeader, out var values))
        {
            return null;
        }

        if (!environment.IsDevelopment())
        {
            return Problems.FromCode(PaymentErrors.SimulationNotAllowed);
        }

        switch (values.ToString().Trim().ToLowerInvariant())
        {
            case "ok":
                simulation = SimulationOutcome.Ok;
                return null;
            case "decline":
                simulation = SimulationOutcome.Decline;
                return null;
            case "timeout":
                simulation = SimulationOutcome.Timeout;
                return null;
            default:
                return Problems.RequestInvalid(SimulationHeader, "invalid");
        }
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

    private static async Task<(AuthorizeBody? Body, IReadOnlyDictionary<string, string[]> Errors)> ReadAuthorizeBodyAsync(
        HttpRequest request,
        CancellationToken cancellationToken)
    {
        AuthorizeBody? body;

        try
        {
            body = await JsonSerializer.DeserializeAsync<AuthorizeBody>(
                request.Body, BodyOptions, cancellationToken);
        }
        catch (JsonException)
        {
            return (null, Error("body", "invalid"));
        }

        if (body is null)
        {
            return (null, Error("body", "required"));
        }

        var errors = new Dictionary<string, string[]>(StringComparer.Ordinal);

        if (body.BookingId is null || body.BookingId == Guid.Empty)
        {
            errors["bookingId"] = ["invalid"];
        }

        if (body.CustomerId is null || body.CustomerId == Guid.Empty)
        {
            errors["customerId"] = ["invalid"];
        }

        if (body.Amount is null)
        {
            errors["amount"] = ["required"];
        }

        if (string.IsNullOrWhiteSpace(body.Currency))
        {
            errors["currency"] = ["required"];
        }

        return errors.Count == 0 ? (body, errors) : (null, errors);
    }

    private static async Task<(RefundBody? Body, bool Valid)> ReadRefundBodyAsync(
        HttpRequest request,
        CancellationToken cancellationToken)
    {
        // Gövde isteğe bağlı: yoksa tam iade + varsayılan neden.
        if (request.ContentLength is 0 or null)
        {
            return (new RefundBody(null, null), true);
        }

        try
        {
            var body = await JsonSerializer.DeserializeAsync<RefundBody>(
                request.Body, BodyOptions, cancellationToken);

            return (body ?? new RefundBody(null, null), true);
        }
        catch (JsonException)
        {
            return (null, false);
        }
    }

    private static Dictionary<string, string[]> Error(string field, string reason)
        => new(StringComparer.Ordinal) { [field] = [reason] };

    private sealed record AuthorizeBody(Guid? BookingId, Guid? CustomerId, decimal? Amount, string? Currency);

    private sealed record RefundBody(decimal? Amount, string? Reason);
}
