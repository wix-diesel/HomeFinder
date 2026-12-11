using System.IdentityModel.Tokens.Jwt;
using System.Net;
using System.Net.Http.Headers;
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
        var claims = new List<Claim>
        {
            new("ver", "2.0"),
            new("tid", TenantId),
            new("oid", "33333333-3333-3333-3333-333333333333"),
            new("sub", "auth-fixture-user"),
            new("preferred_username", "testuser@example.test"),
        };
        if (scope is not null) claims.Add(new Claim("scp", scope));
        if (role is not null) claims.Add(new Claim("roles", role));
        var jwt = new JwtSecurityToken(
            Issuer,
            Audience,
            claims,
            expires: DateTime.UtcNow.AddMinutes(5),
            signingCredentials: new SigningCredentials(signingKey, SecurityAlgorithms.RsaSha256));
        client.DefaultRequestHeaders.Authorization =
            new AuthenticationHeaderValue("Bearer", new JwtSecurityTokenHandler().WriteToken(jwt));
        using var response = await client.GetAsync(path);
        Assert.Equal(expected, response.StatusCode);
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
                services.AddDbContext<ItemDbContext>(options => options.UseInMemoryDatabase($"ProductionAuth-{Guid.NewGuid()}"));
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
