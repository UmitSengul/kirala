using System.Globalization;
using System.Net;
using System.Text.Json;
using Catalog.Api.Items;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Testing;

namespace Catalog.Tests;

public class ItemsTests : IClassFixture<WebApplicationFactory<Program>>
{
    private const string MarketHeader = "X-Market";
    private const string ItemsPath = "/api/items";

    private readonly WebApplicationFactory<Program> _factory;

    public ItemsTests(WebApplicationFactory<Program> factory) => _factory = factory;

    private HttpClient CreateClient() => _factory.CreateClient();

    private static HttpRequestMessage ItemsRequest(string? market, string query = "")
    {
        var request = new HttpRequestMessage(HttpMethod.Get, $"{ItemsPath}{query}");
        if (market is not null)
        {
            request.Headers.TryAddWithoutValidation(MarketHeader, market);
        }

        return request;
    }

    private static async Task<JsonDocument> ReadJsonAsync(HttpResponseMessage response) =>
        JsonDocument.Parse(await response.Content.ReadAsStringAsync());

    private static void AssertFieldError(JsonElement root, string field)
    {
        var errors = root.GetProperty("errors");
        Assert.True(errors.TryGetProperty(field, out var messages), $"errors.{field} missing");
        Assert.NotEmpty(messages.EnumerateArray());
    }

    [Fact]
    public async Task AC_1_Default_Paging_Returns_First_Page_For_De()
    {
        using var response = await CreateClient().SendAsync(ItemsRequest("DE"));
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal("application/json", response.Content.Headers.ContentType?.MediaType);

        using var body = await ReadJsonAsync(response);
        var root = body.RootElement;

        Assert.Equal(1, root.GetProperty("page").GetInt32());
        Assert.Equal(20, root.GetProperty("pageSize").GetInt32());
        Assert.Equal(3, root.GetProperty("totalCount").GetInt32());
        Assert.Equal(3, root.GetProperty("items").GetArrayLength());
    }

    [Fact]
    public async Task AC_2_PageSize_101_Returns_400_With_PageSize_Error()
    {
        using var response = await CreateClient().SendAsync(ItemsRequest("DE", "?pageSize=101"));
        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);

        using var body = await ReadJsonAsync(response);
        var root = body.RootElement;

        Assert.Equal("request.invalid", root.GetProperty("code").GetString());
        AssertFieldError(root, "pageSize");
    }

    [Fact]
    public async Task AC_3_Page_Zero_Returns_400_With_Page_Error()
    {
        using var response = await CreateClient().SendAsync(ItemsRequest("DE", "?page=0"));
        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);

        using var body = await ReadJsonAsync(response);
        var root = body.RootElement;

        Assert.Equal("request.invalid", root.GetProperty("code").GetString());
        AssertFieldError(root, "page");
    }

    [Fact]
    public async Task AC_3_PageSize_Zero_Returns_400_With_PageSize_Error()
    {
        using var response = await CreateClient().SendAsync(ItemsRequest("DE", "?pageSize=0"));
        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);

        using var body = await ReadJsonAsync(response);
        var root = body.RootElement;

        Assert.Equal("request.invalid", root.GetProperty("code").GetString());
        AssertFieldError(root, "pageSize");
    }

    [Fact]
    public async Task AC_4_Missing_Market_Returns_400_Market_Required()
    {
        using var response = await CreateClient().SendAsync(ItemsRequest(null));
        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);

        using var body = await ReadJsonAsync(response);
        Assert.Equal("market.required", body.RootElement.GetProperty("code").GetString());
    }

    [Fact]
    public async Task AC_4_Unknown_Market_Returns_400_Market_Unknown()
    {
        using var response = await CreateClient().SendAsync(ItemsRequest("XX"));
        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);

        using var body = await ReadJsonAsync(response);
        Assert.Equal("market.unknown", body.RootElement.GetProperty("code").GetString());
    }

    [Theory]
    [InlineData("DE", "EUR", "45.00")]
    [InlineData("US", "USD", "50.00")]
    [InlineData("TR", "TRY", "1500.00")]
    [InlineData("RU", "RUB", "4500.00")]
    public async Task AC_5_Items_Carry_Decimal_Amount_And_Market_Currency(
        string market,
        string currency,
        string firstAmount)
    {
        using var response = await CreateClient().SendAsync(ItemsRequest(market));
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);

        using var body = await ReadJsonAsync(response);
        var items = body.RootElement.GetProperty("items");
        Assert.True(items.GetArrayLength() > 0);

        var first = items[0];
        Assert.True(Guid.TryParse(first.GetProperty("id").GetString(), out var id));
        Assert.NotEqual(Guid.Empty, id);
        Assert.False(string.IsNullOrWhiteSpace(first.GetProperty("title").GetString()));

        var firstPrice = first.GetProperty("price");
        Assert.Equal(JsonValueKind.Number, firstPrice.GetProperty("amount").ValueKind);
        Assert.Equal(
            decimal.Parse(firstAmount, CultureInfo.InvariantCulture),
            firstPrice.GetProperty("amount").GetDecimal());

        foreach (var item in items.EnumerateArray())
        {
            Assert.Equal(currency, item.GetProperty("price").GetProperty("currency").GetString());
        }
    }

    [Fact]
    public async Task AC_6_Only_Requested_Market_Is_Returned()
    {
        using var response = await CreateClient().SendAsync(ItemsRequest("DE", "?pageSize=2"));
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);

        using var body = await ReadJsonAsync(response);
        var root = body.RootElement;
        var items = root.GetProperty("items");

        Assert.Equal(2, items.GetArrayLength());
        Assert.Equal(3, root.GetProperty("totalCount").GetInt32());
        Assert.All(items.EnumerateArray(), item =>
            Assert.Equal("EUR", item.GetProperty("price").GetProperty("currency").GetString()));
    }

    [Fact]
    public async Task AC_7_Error_Is_Problem_Json_Without_Stack_Trace()
    {
        using var response = await CreateClient().SendAsync(ItemsRequest("XX"));
        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Equal("application/problem+json", response.Content.Headers.ContentType?.MediaType);

        var text = await response.Content.ReadAsStringAsync();
        Assert.DoesNotContain("stackTrace", text, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("\n   at ", text, StringComparison.Ordinal);

        using var body = JsonDocument.Parse(text);
        var root = body.RootElement;

        Assert.Equal(JsonValueKind.String, root.GetProperty("type").ValueKind);
        Assert.False(string.IsNullOrWhiteSpace(root.GetProperty("title").GetString()));
        Assert.Equal("market.unknown", root.GetProperty("code").GetString());
        Assert.Equal(400, root.GetProperty("status").GetInt32());
    }

    [Theory]
    [InlineData(" de ")]
    [InlineData("DE")]
    [InlineData("de")]
    public async Task AC_8_Market_Header_Is_Trimmed_And_Case_Insensitive(string market)
    {
        using var response = await CreateClient().SendAsync(ItemsRequest(market));
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);

        using var body = await ReadJsonAsync(response);
        Assert.Equal(3, body.RootElement.GetProperty("totalCount").GetInt32());
    }

    [Theory]
    [InlineData("?page=abc", "page")]
    [InlineData("?pageSize=abc", "pageSize")]
    public async Task AC_9_Non_Numeric_Paging_Returns_400_With_Field_Error(string query, string field)
    {
        using var response = await CreateClient().SendAsync(ItemsRequest("DE", query));
        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);

        using var body = await ReadJsonAsync(response);
        var root = body.RootElement;

        Assert.Equal("request.invalid", root.GetProperty("code").GetString());
        AssertFieldError(root, field);
    }

    [Theory]
    [InlineData(999)]
    [InlineData(int.MaxValue)]
    public async Task AC_10_Page_Beyond_Data_Returns_Empty_Items_With_Total(int page)
    {
        using var response = await CreateClient().SendAsync(ItemsRequest("DE", $"?page={page}"));
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);

        using var body = await ReadJsonAsync(response);
        var root = body.RootElement;

        Assert.Equal(0, root.GetProperty("items").GetArrayLength());
        Assert.Equal(3, root.GetProperty("totalCount").GetInt32());
        Assert.Equal(page, root.GetProperty("page").GetInt32());
        Assert.Equal(20, root.GetProperty("pageSize").GetInt32());
    }

    [Fact]
    public void AC_11_No_Controllers_And_Money_Is_Decimal()
    {
        var assembly = typeof(MoneyDto).Assembly;

        Assert.DoesNotContain(assembly.GetTypes(), type => typeof(ControllerBase).IsAssignableFrom(type));

        Assert.Equal(typeof(decimal), typeof(MoneyDto).GetProperty(nameof(MoneyDto.Amount))!.PropertyType);
        Assert.Equal(typeof(string), typeof(MoneyDto).GetProperty(nameof(MoneyDto.Currency))!.PropertyType);

        foreach (var type in new[] { typeof(MoneyDto), typeof(ItemDto), typeof(ItemsResponse) })
        {
            foreach (var property in type.GetProperties())
            {
                Assert.NotEqual(typeof(double), property.PropertyType);
                Assert.NotEqual(typeof(float), property.PropertyType);
            }
        }

        Assert.Equal(typeof(decimal), typeof(ItemDto).GetProperty(nameof(ItemDto.Price))!.PropertyType
            .GetProperty(nameof(MoneyDto.Amount))!.PropertyType);
    }

    [Theory]
    [InlineData("?pageSize=1", 200)]
    [InlineData("?pageSize=100", 200)]
    [InlineData("?pageSize=0", 400)]
    [InlineData("?pageSize=101", 400)]
    [InlineData("?page=0", 400)]
    [InlineData("?page=1", 200)]
    [InlineData("?page=2147483647", 200)]
    public async Task AC_12_Boundary_Values_Are_Enforced(string query, int expectedStatus)
    {
        using var response = await CreateClient().SendAsync(ItemsRequest("DE", query));
        Assert.Equal(expectedStatus, (int)response.StatusCode);

        if (expectedStatus == 200)
        {
            Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        }
        else
        {
            Assert.Equal("application/problem+json", response.Content.Headers.ContentType?.MediaType);
        }
    }
}
