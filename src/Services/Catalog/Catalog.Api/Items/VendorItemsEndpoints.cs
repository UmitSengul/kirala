using System.Diagnostics;
using System.Security.Claims;
using System.Text.Json;
using Catalog.Api.Data;
using Catalog.Api.Outbox;
using Kirala.Auth;
using Microsoft.EntityFrameworkCore;

namespace Catalog.Api.Items;

/// <summary>
/// P20-A (D-P25-2/5/7): satıcı ürün uçları. Yalnız <see cref="AuthPolicies.Vendor"/> ister;
/// kimlik <c>sub</c>'dan, pazar <c>X-Market</c>'ten gelir. Sahiplik ihlali 403 değil 404'tür:
/// başka satıcının ürününün varlığı sızdırılmaz (P6-C deseni).
/// </summary>
public static class VendorItemsEndpoints
{
    private const string VendorItemsPath = "/api/vendor/items";
    private const int MinTitleLength = 3;
    private const int MaxTitleLength = 120;
    private const int MaxImageUrlLength = 300;

    // D-P25-7: gövdedeki amount aralığı; numeric(18,2) ile uyumlu.
    private const decimal MinAmount = 0.01m;
    private const decimal MaxAmount = 1_000_000.00m;

    private static readonly JsonSerializerOptions SerializerOptions = new(JsonSerializerDefaults.Web);

    public static IEndpointRouteBuilder MapVendorItemsEndpoints(this IEndpointRouteBuilder app)
    {
        var group = app.MapGroup(VendorItemsPath).RequireAuthorization(AuthPolicies.Vendor);

        group.MapGet("", GetItems);
        group.MapPost("", CreateItem);
        group.MapPut("/{id}", UpdateItem);
        group.MapDelete("/{id}", DeleteItem);

        return app;
    }

    private static async Task<IResult> GetItems(
        HttpRequest request,
        ClaimsPrincipal user,
        CatalogDbContext db,
        CancellationToken cancellationToken)
    {
        var marketError = ItemsHttp.ValidateMarket(request, out var market);
        if (marketError is not null)
        {
            return marketError;
        }

        if (AuthClaims.ReadCustomerId(user) is not { } vendorId)
        {
            return InvalidPrincipal();
        }

        var errors = new Dictionary<string, string[]>(StringComparer.Ordinal);
        var page = ItemsHttp.ReadPaging(request, "page", ItemsHttp.DefaultPage, 1, int.MaxValue, errors);
        var pageSize = ItemsHttp.ReadPaging(
            request,
            "pageSize",
            ItemsHttp.DefaultPageSize,
            1,
            ItemsHttp.MaxPageSize,
            errors);

        if (errors.Count > 0)
        {
            return ItemsHttp.Problem(StatusCodes.Status400BadRequest, "request.invalid", errors);
        }

        var filtered = db.Items
            .AsNoTracking()
            .Where(item => item.Market == market
                && item.VendorId == vendorId
                && item.DeletedAt == null);

        var totalCount = await filtered.CountAsync(cancellationToken);
        var skip = ((long)page - 1) * pageSize;

        List<VendorItemDto> items = skip >= totalCount
            ? []
            : await filtered
                .OrderBy(item => item.Id)
                .Skip((int)skip)
                .Take(pageSize)
                .Select(item => new VendorItemDto(
                    item.Id,
                    item.Market,
                    item.Title,
                    item.VendorId,
                    new MoneyDto(item.Amount, item.Currency),
                    item.ImageUrl,
                    item.UpdatedAt))
                .ToListAsync(cancellationToken);

        return Results.Ok(new VendorItemsResponse(items, page, pageSize, totalCount));
    }

    private static async Task<IResult> CreateItem(
        HttpRequest request,
        ClaimsPrincipal user,
        CatalogDbContext db,
        TimeProvider timeProvider,
        CancellationToken cancellationToken)
    {
        var marketError = ItemsHttp.ValidateMarket(request, out var market);
        if (marketError is not null)
        {
            return marketError;
        }

        // D-P25-1: vendorId yalnız token sub'ından gelir; gövde bu alanı taşımaz.
        if (AuthClaims.ReadCustomerId(user) is not { } vendorId)
        {
            return InvalidPrincipal();
        }

        var (input, inputError) = await ReadInputAsync(request, market, cancellationToken);
        if (inputError is not null)
        {
            return inputError;
        }

        var now = timeProvider.GetUtcNow();
        var item = new Item
        {
            Id = Guid.NewGuid(),
            Market = market,
            Title = input!.Title,
            VendorId = vendorId,
            Amount = input.Amount,
            Currency = input.Currency,
            CreatedAt = now,
            UpdatedAt = now,
            ImageUrl = input.ImageUrl,
        };

        db.Items.Add(item);
        AddUpsertedEvent(db, item, now);

        // AC-3: ürün ve item.upserted aynı SaveChanges/transaction içinde yazılır.
        await db.SaveChangesAsync(cancellationToken);

        return Results.Created($"{VendorItemsPath}/{item.Id}", VendorItemDto.From(item));
    }

    private static async Task<IResult> UpdateItem(
        string id,
        HttpRequest request,
        ClaimsPrincipal user,
        CatalogDbContext db,
        TimeProvider timeProvider,
        CancellationToken cancellationToken)
    {
        var marketError = ItemsHttp.ValidateMarket(request, out var market);
        if (marketError is not null)
        {
            return marketError;
        }

        if (AuthClaims.ReadCustomerId(user) is not { } vendorId)
        {
            return InvalidPrincipal();
        }

        // Sahiplik kontrolü doğrulamadan önce: yabancı/var olmayan/silinmiş id her durumda 404.
        var item = await FindOwnedItemAsync(db, id, market, vendorId, cancellationToken);
        if (item is null)
        {
            return ItemsHttp.ItemNotFound();
        }

        var (input, inputError) = await ReadInputAsync(request, market, cancellationToken);
        if (inputError is not null)
        {
            return inputError;
        }

        var now = timeProvider.GetUtcNow();
        item.Title = input!.Title;
        item.Amount = input.Amount;
        item.Currency = input.Currency;
        item.ImageUrl = input.ImageUrl;
        item.UpdatedAt = now;

        AddUpsertedEvent(db, item, now);

        await db.SaveChangesAsync(cancellationToken);

        return Results.Ok(VendorItemDto.From(item));
    }

    private static async Task<IResult> DeleteItem(
        string id,
        HttpRequest request,
        ClaimsPrincipal user,
        CatalogDbContext db,
        TimeProvider timeProvider,
        CancellationToken cancellationToken)
    {
        var marketError = ItemsHttp.ValidateMarket(request, out var market);
        if (marketError is not null)
        {
            return marketError;
        }

        if (AuthClaims.ReadCustomerId(user) is not { } vendorId)
        {
            return InvalidPrincipal();
        }

        var item = await FindOwnedItemAsync(db, id, market, vendorId, cancellationToken);
        if (item is null)
        {
            return ItemsHttp.ItemNotFound();
        }

        var now = timeProvider.GetUtcNow();

        // D-P25-3: hard delete yok; satır kalır, deleted_at işaretlenir. updated_at'e dokunulmaz:
        // silme bir içerik değişikliği değildir ve Search'ün `updatedAt <= deletedAt` guard'ı
        // mevcut dokümanı silmeye izin verir.
        item.DeletedAt = now;
        AddDeletedEvent(db, item, now);

        await db.SaveChangesAsync(cancellationToken);

        return Results.NoContent();
    }

    private static Task<Item?> FindOwnedItemAsync(
        CatalogDbContext db,
        string id,
        string market,
        Guid vendorId,
        CancellationToken cancellationToken)
    {
        if (!Guid.TryParse(id, out var itemId))
        {
            return Task.FromResult<Item?>(null);
        }

        return db.Items.SingleOrDefaultAsync(
            item => item.Id == itemId
                && item.Market == market
                && item.VendorId == vendorId
                && item.DeletedAt == null,
            cancellationToken);
    }

    /// <summary>
    /// Gövdeyi okur ve doğrular. Bozuk/eksik gövde de RFC 7807 + <c>code</c> + <c>errors</c> döner;
    /// minimal API'nin varsayılan 400'üne bırakılmaz.
    /// </summary>
    private static async Task<(VendorItemInput? Input, IResult? Error)> ReadInputAsync(
        HttpRequest request,
        string market,
        CancellationToken cancellationToken)
    {
        VendorItemBody? body;

        try
        {
            body = await JsonSerializer.DeserializeAsync<VendorItemBody>(
                request.Body,
                SerializerOptions,
                cancellationToken);
        }
        catch (JsonException)
        {
            return (null, InvalidBody());
        }

        if (body is null)
        {
            return (null, InvalidBody());
        }

        return Validate(body, market);
    }

    private static (VendorItemInput? Input, IResult? Error) Validate(VendorItemBody body, string market)
    {
        var errors = new Dictionary<string, string[]>(StringComparer.Ordinal);
        var currencyMismatch = false;

        var title = body.Title?.Trim() ?? string.Empty;
        if (title.Length == 0)
        {
            errors["title"] = ["required"];
        }
        else if (title.Length is < MinTitleLength or > MaxTitleLength)
        {
            errors["title"] = ["out_of_range"];
        }

        if (body.Amount is not { } amount)
        {
            errors["amount"] = ["required"];
        }
        else if (amount < MinAmount || amount > MaxAmount)
        {
            errors["amount"] = ["out_of_range"];
        }
        else if (decimal.Round(amount, 2) != amount)
        {
            errors["amount"] = ["scale"];
        }

        var expectedCurrency = ItemsHttp.CurrencyFor(market);
        var currency = body.Currency?.Trim() ?? string.Empty;

        if (currency.Length == 0)
        {
            errors["currency"] = ["required"];
        }
        else if (!string.Equals(currency, expectedCurrency, StringComparison.Ordinal))
        {
            // D-P25-7: sessiz düzeltme yok; pazarınkiyle eşleşmeyen para birimi reddedilir.
            errors["currency"] = ["mismatch"];
            currencyMismatch = true;
        }

        var imageUrl = body.ImageUrl?.Trim();
        if (imageUrl?.Length == 0)
        {
            // PUT'ta boş gönderim temizler (AC-5); create'te de "görsel yok" demektir.
            imageUrl = null;
        }

        if (imageUrl is not null)
        {
            if (!imageUrl.StartsWith('/')
                && !imageUrl.StartsWith("https://", StringComparison.Ordinal))
            {
                errors["imageUrl"] = ["invalid"];
            }
            else if (imageUrl.Length > MaxImageUrlLength)
            {
                errors["imageUrl"] = ["out_of_range"];
            }
        }

        if (errors.Count > 0)
        {
            return (
                null,
                ItemsHttp.Problem(
                    StatusCodes.Status400BadRequest,
                    currencyMismatch ? "currency.mismatch" : "request.invalid",
                    errors));
        }

        return (new VendorItemInput(title, body.Amount!.Value, expectedCurrency, imageUrl), null);
    }

    private static void AddUpsertedEvent(CatalogDbContext db, Item item, DateTimeOffset occurredAt)
    {
        var eventId = Guid.NewGuid();
        var envelope = ItemUpsertedEvent.Create(eventId, item, TraceId(), occurredAt);

        db.OutboxMessages.Add(new CatalogOutboxMessage
        {
            Id = eventId,
            Type = ItemUpsertedEvent.Type,
            Payload = ItemUpsertedEvent.Serialize(envelope),
            OccurredAt = occurredAt,
            Attempts = 0,
        });
    }

    private static void AddDeletedEvent(CatalogDbContext db, Item item, DateTimeOffset deletedAt)
    {
        var eventId = Guid.NewGuid();
        var envelope = ItemDeletedEvent.Create(eventId, item, deletedAt, TraceId(), deletedAt);

        db.OutboxMessages.Add(new CatalogOutboxMessage
        {
            Id = eventId,
            Type = ItemDeletedEvent.Type,
            Payload = ItemDeletedEvent.Serialize(envelope),
            OccurredAt = deletedAt,
            Attempts = 0,
        });
    }

    private static string TraceId() =>
        Activity.Current?.TraceId.ToString() ?? Guid.NewGuid().ToString("N");

    private static IResult InvalidPrincipal() =>
        ItemsHttp.Problem(StatusCodes.Status401Unauthorized, AuthErrors.InvalidPrincipal);

    private static IResult InvalidBody() =>
        ItemsHttp.Problem(
            StatusCodes.Status400BadRequest,
            "request.invalid",
            new Dictionary<string, string[]> { ["body"] = ["invalid"] });

    /// <summary>Satıcı gövdesi. Eksik alanlar <c>null</c> kalır ve alan bazında raporlanır.</summary>
    private sealed record VendorItemBody
    {
        public string? Title { get; init; }

        public decimal? Amount { get; init; }

        public string? Currency { get; init; }

        public string? ImageUrl { get; init; }
    }

    private sealed record VendorItemInput(
        string Title,
        decimal Amount,
        string Currency,
        string? ImageUrl);
}
