using System.IdentityModel.Tokens.Jwt;
using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using System.Security.Claims;
using System.Security.Cryptography;
using HomeFinder.Infrastructure.Data;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.Routing;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.IdentityModel.Protocols;
using Microsoft.IdentityModel.Protocols.OpenIdConnect;
using Microsoft.IdentityModel.Tokens;

namespace IntegrationTests;

public class ProductionAuthenticationTests
{
    private const string TenantId = "11111111-1111-1111-1111-111111111111";
    private const string ClientId = "22222222-2222-2222-2222-222222222222";
    private const string Audience = "api://" + ClientId;
    private const string Issuer = "https://login.microsoftonline.com/" + TenantId + "/v2.0";

    [Theory]
    [InlineData("e2e-user")]
    [InlineData("e2e-reader")]
    [InlineData("e2e-no-roles")]
    public async Task NormalHost_RejectsE2eTokensAndHasNoE2eEndpoints(string token)
    {
        await using var factory = CreateFactory();
        using var client = factory.CreateClient();
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", token);
        Assert.Equal(HttpStatusCode.Unauthorized, (await client.GetAsync("/api/items")).StatusCode);
        var endpoints = factory.Services.GetRequiredService<EndpointDataSource>().Endpoints.OfType<RouteEndpoint>();
        Assert.DoesNotContain(endpoints, endpoint => endpoint.RoutePattern.RawText?.StartsWith("/__e2e/") == true);
        Assert.DoesNotContain(typeof(Program).Assembly.GetReferencedAssemblies(), assembly => assembly.Name == "HomeFinder.E2eHost");
    }

    [Theory]
    [InlineData(true, "access_as_user", "Items.Read", "/api/items", HttpStatusCode.OK)]
    [InlineData(false, "unrelated access_as_user another", "Items.Read", "/api/items", HttpStatusCode.OK)]
    [InlineData(true, null, "Items.Read", "/api/items", HttpStatusCode.Forbidden)]
    [InlineData(true, "read_only access_as_user_extra", "Items.Read", "/api/items", HttpStatusCode.Forbidden)]
    [InlineData(false, "ACCESS_AS_USER", "Items.Read", "/api/items", HttpStatusCode.Forbidden)]
    [InlineData(true, "access_as_user", "Items.Create", "/api/items", HttpStatusCode.Forbidden)]
    [InlineData(true, "access_as_user", null, "/api/items", HttpStatusCode.Forbidden)]
    [InlineData(true, "access_as_user", null, "/api/users/me/profile", HttpStatusCode.OK)]
    [InlineData(true, null, "User", "/api/users/me/profile", HttpStatusCode.Forbidden)]
    public async Task NormalHost_EnforcesDelegatedScopeAndExistingRoles(
        bool mapInboundClaims, string? scope, string? role, string path, HttpStatusCode expected)
    {
        using var rsa = RSA.Create(2048);
        var signingKey = new RsaSecurityKey(rsa) { KeyId = "test-signing-key" };
        await using var factory = CreateFactory(signingKey, mapInboundClaims);
        using var client = factory.CreateClient();
        client.DefaultRequestHeaders.Authorization = CreateAuthorization(signingKey, scope, role);
        using var response = await client.GetAsync(path);
        Assert.Equal(expected, response.StatusCode);
    }

    [Theory]
    [InlineData("access_as_user", "User", true)]
    [InlineData("access_as_user", "Admin", true)]
    [InlineData("access_as_user", "User,Admin", true)]
    [InlineData("access_as_user", null, false)]
    [InlineData("access_as_user", "Items.Read", false)]
    [InlineData(null, "User", false)]
    [InlineData(null, "Admin", false)]
    [InlineData(null, "User,Admin", false)]
    [InlineData("unrelated", null, false)]
    public async Task SharedMasters_RequireDelegatedScopeAndEitherRole(string? scope, string? roles, bool allowed)
    {
        using var rsa = RSA.Create(2048);
        var signingKey = new RsaSecurityKey(rsa) { KeyId = "test-signing-key" };
        await using var factory = CreateFactory(signingKey);
        using var client = factory.CreateClient();
        client.DefaultRequestHeaders.Authorization = CreateAuthorization(signingKey, scope, roles);

        HttpStatusCode Expected(HttpStatusCode success) => allowed ? success : HttpStatusCode.Forbidden;

        // 登録が拒否されるケースでも、有効な形式の ID で更新・削除の認可を確認する。
        async Task<Guid> CreateAsync(string path, object payload)
        {
            using var response = await client.PostAsJsonAsync(path, payload);
            Assert.Equal(Expected(HttpStatusCode.Created), response.StatusCode);
            if (!allowed) return Guid.NewGuid();
            var resource = await response.Content.ReadFromJsonAsync<JsonElement>();
            return resource.GetProperty("id").GetGuid();
        }

        const string categories = "/api/categories";
        const string rooms = "/api/rooms";
        var categoryId = await CreateAsync(categories, new { name = "収納", icon = "home", color = "#4ECDC4" });
        var roomId = await CreateAsync(rooms, new { name = "書斎", description = "本の保管" });
        var shelves = $"{rooms}/{roomId}/shelves";
        var shelfId = await CreateAsync(shelves, new { name = "上段", description = "文庫" });

        foreach (var path in new[] { categories, $"{categories}/{categoryId}", rooms, shelves })
        {
            using var response = await client.GetAsync(path);
            Assert.Equal(Expected(HttpStatusCode.OK), response.StatusCode);
        }

        using var category = await client.PutAsJsonAsync($"{categories}/{categoryId}",
            new { name = "書籍", icon = "home", color = "#4ECDC4" });
        using var room = await client.PutAsJsonAsync($"{rooms}/{roomId}", new { name = "居間", description = "本の保管" });
        using var shelf = await client.PutAsJsonAsync($"{shelves}/{shelfId}", new { name = "下段", description = "文庫" });
        Assert.Equal(Expected(HttpStatusCode.OK), category.StatusCode);
        Assert.Equal(Expected(HttpStatusCode.OK), room.StatusCode);
        Assert.Equal(Expected(HttpStatusCode.OK), shelf.StatusCode);

        foreach (var path in new[] { $"{categories}/{categoryId}", $"{shelves}/{shelfId}", $"{rooms}/{roomId}" })
        {
            using var response = await client.DeleteAsync(path);
            Assert.Equal(Expected(HttpStatusCode.NoContent), response.StatusCode);
        }
    }

    private static AuthenticationHeaderValue CreateAuthorization(SecurityKey signingKey, string? scope, string? roles)
    {
        var claims = new List<Claim>
        {
            new("ver", "2.0"),
            new("tid", TenantId),
            new("oid", "33333333-3333-3333-3333-333333333333"),
            new("sub", "auth-fixture-user"),
            new("preferred_username", "testuser@example.test"),
        };
        if (scope is not null) claims.Add(new Claim("scp", scope));
        if (roles is not null)
            claims.AddRange(roles.Split(',').Select(role => new Claim("roles", role)));
        var jwt = new JwtSecurityToken(
            Issuer,
            Audience,
            claims,
            expires: DateTime.UtcNow.AddMinutes(5),
            signingCredentials: new SigningCredentials(signingKey, SecurityAlgorithms.RsaSha256));
        return new AuthenticationHeaderValue("Bearer", new JwtSecurityTokenHandler().WriteToken(jwt));
    }

    private static WebApplicationFactory<Program> CreateFactory(SecurityKey? signingKey = null, bool mapInboundClaims = true)
    {
        return new WebApplicationFactory<Program>().WithWebHostBuilder(builder =>
        {
            builder.UseEnvironment("Production");
            builder.ConfigureAppConfiguration((_, config) => config.AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["AzureAd:Instance"] = "https://login.microsoftonline.com/",
                ["AzureAd:TenantId"] = TenantId,
                ["AzureAd:ClientId"] = ClientId,
                ["AzureAd:Audience"] = Audience,
                ["AzureBlobStorage:AccountName"] = "authfixture",
            }));
            builder.ConfigureServices(services =>
            {
                services.RemoveAll<DbContextOptions<ItemDbContext>>();
                services.RemoveAll<IDbContextOptionsConfiguration<ItemDbContext>>();
                // テスト間では分離し、同じホストへの複数リクエストではデータを共有する。
                var databaseName = $"ProductionAuth-{Guid.NewGuid()}";
                services.AddDbContext<ItemDbContext>(options => options.UseInMemoryDatabase(databaseName));
                // 認証ハンドラーは本番用のまま、メタデータ取得だけを外部通信なしにする。
                services.PostConfigure<JwtBearerOptions>(JwtBearerDefaults.AuthenticationScheme, options =>
                {
                    var configuration = new OpenIdConnectConfiguration { Issuer = Issuer };
                    if (signingKey is not null) configuration.SigningKeys.Add(signingKey);
                    options.ConfigurationManager = new StaticConfigurationManager<OpenIdConnectConfiguration>(configuration);
                    options.TokenValidationParameters.ValidIssuer = Issuer;
                    options.MapInboundClaims = mapInboundClaims;
                    if (!mapInboundClaims) options.TokenValidationParameters.RoleClaimType = "roles";
                });
            });
        });
    }
}
