using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using System.Text.Json.Serialization;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using WorkWeave.API.Auth.Models;
using WorkWeave.API.Auth.Services;
using WorkWeave.API.Data;
using WorkWeave.API.Domain.Constants;

namespace WorkWeave.API.Tests;

public class RefreshTokenAndVersioningTests : IAsyncLifetime
{
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web)
    {
        Converters = { new JsonStringEnumConverter() }
    };

    private SqliteConnection _connection = null!;
    private DbContextOptions<WorkWeaveDbContext> _dbOptions = null!;
    private VersionedApiFactory _factory = null!;
    private HttpClient _client = null!;

    public async Task InitializeAsync()
    {
        _connection = new SqliteConnection("DataSource=:memory:");
        await _connection.OpenAsync();

        _dbOptions = new DbContextOptionsBuilder<WorkWeaveDbContext>()
            .UseSqlite(_connection)
            .Options;

        await using (var ctx = new TestSqliteWorkWeaveDbContext(_dbOptions))
        {
            await ctx.Database.EnsureCreatedAsync();
        }

        _factory = new VersionedApiFactory(_dbOptions);
        _client = _factory.CreateClient();
    }

    public async Task DisposeAsync()
    {
        _client.Dispose();
        await _factory.DisposeAsync();
        await _connection.DisposeAsync();
    }

    [Fact]
    public async Task RefreshTokens_RotateDetectReuseRevokeOnLogoutAndDeactivation()
    {
        var loginResp = await _client.PostAsJsonAsync(
            "/api/auth/login",
            new LoginRequest("admin@workweave.local", "AdminPass!123456"));
        Assert.Equal(HttpStatusCode.OK, loginResp.StatusCode);

        var adminAuth = await loginResp.Content.ReadFromJsonAsync<LoginResponse>(JsonOptions);
        Assert.NotNull(adminAuth);
        Assert.False(string.IsNullOrWhiteSpace(adminAuth!.RefreshToken));
        Assert.NotNull(adminAuth.RefreshTokenExpiresAtUtc);

        // Verify stored token is hashed, never plaintext
        await using (var verifyCtx = new TestSqliteWorkWeaveDbContext(_dbOptions))
        {
            var stored = await verifyCtx.RefreshTokens.SingleAsync(t => t.UserId == adminAuth.User.Id);
            Assert.NotEqual(adminAuth.RefreshToken, stored.TokenHash);
            Assert.Equal(AuthService.HashRefreshToken(adminAuth.RefreshToken!), stored.TokenHash);
        }

        // Create isolated employee
        _client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", adminAuth.AccessToken);
        var createEmp = await _client.PostAsJsonAsync(
            "/api/users",
            new CreateUserRequest("ref.emp@workweave.local", "Refresh Emp", "EmpPass!123456", SystemRoles.Employee, "QA"));
        Assert.Equal(HttpStatusCode.Created, createEmp.StatusCode);
        var empUser = await createEmp.Content.ReadFromJsonAsync<UserInfoDto>(JsonOptions);

        // Login as employee
        var empClient = _factory.CreateClient();
        var empLoginResp = await empClient.PostAsJsonAsync(
            "/api/auth/login",
            new LoginRequest("ref.emp@workweave.local", "EmpPass!123456"));
        var empAuth1 = await empLoginResp.Content.ReadFromJsonAsync<LoginResponse>(JsonOptions);
        Assert.NotNull(empAuth1?.RefreshToken);

        // Rotate refresh token via /api/v1/auth/refresh
        var refreshResp = await empClient.PostAsJsonAsync(
            "/api/v1/auth/refresh",
            new RefreshTokenRequest(empAuth1!.RefreshToken!));
        Assert.Equal(HttpStatusCode.OK, refreshResp.StatusCode);
        var empAuth2 = await refreshResp.Content.ReadFromJsonAsync<LoginResponse>(JsonOptions);
        Assert.NotNull(empAuth2?.RefreshToken);
        Assert.NotEqual(empAuth1.RefreshToken, empAuth2!.RefreshToken);

        // Replay of old rotated token must fail (401) AND revoke active rotated family
        var replayResp = await empClient.PostAsJsonAsync(
            "/api/auth/refresh",
            new RefreshTokenRequest(empAuth1.RefreshToken!));
        Assert.Equal(HttpStatusCode.Unauthorized, replayResp.StatusCode);

        var revokedFollowup = await empClient.PostAsJsonAsync(
            "/api/auth/refresh",
            new RefreshTokenRequest(empAuth2.RefreshToken!));
        Assert.Equal(HttpStatusCode.Unauthorized, revokedFollowup.StatusCode);

        // Fresh login, then logout revokes token
        var empLogin2 = await (await empClient.PostAsJsonAsync(
            "/api/auth/login",
            new LoginRequest("ref.emp@workweave.local", "EmpPass!123456"))).Content.ReadFromJsonAsync<LoginResponse>(JsonOptions);
        empClient.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", empLogin2!.AccessToken);

        var logoutResp = await empClient.PostAsJsonAsync("/api/auth/logout", new LogoutRequest(empLogin2.RefreshToken));
        Assert.Equal(HttpStatusCode.NoContent, logoutResp.StatusCode);

        var postLogoutRefresh = await empClient.PostAsJsonAsync(
            "/api/auth/refresh",
            new RefreshTokenRequest(empLogin2.RefreshToken!));
        Assert.Equal(HttpStatusCode.Unauthorized, postLogoutRefresh.StatusCode);

        // Fresh login, then deactivation revokes both active JWT (401) and refresh token (403)
        var empLogin3 = await (await empClient.PostAsJsonAsync(
            "/api/auth/login",
            new LoginRequest("ref.emp@workweave.local", "EmpPass!123456"))).Content.ReadFromJsonAsync<LoginResponse>(JsonOptions);

        var deactivateResp = await _client.PatchAsJsonAsync(
            $"/api/users/{empUser!.Id}/status",
            new UpdateUserStatusRequest(false));
        Assert.Equal(HttpStatusCode.OK, deactivateResp.StatusCode);

        empClient.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", empLogin3!.AccessToken);
        var meAfterDeactivate = await empClient.GetAsync("/api/auth/me");
        Assert.Equal(HttpStatusCode.Unauthorized, meAfterDeactivate.StatusCode);

        var refreshAfterDeactivate = await empClient.PostAsJsonAsync(
            "/api/auth/refresh",
            new RefreshTokenRequest(empLogin3.RefreshToken!));
        Assert.Equal(HttpStatusCode.Forbidden, refreshAfterDeactivate.StatusCode);
    }

    [Fact]
    public async Task ApiVersioning_SupportsDefaultV1UrlAndHeaderWhilePreservingLegacyApiRoutes()
    {
        var loginResp = await _client.PostAsJsonAsync(
            "/api/auth/login",
            new LoginRequest("admin@workweave.local", "AdminPass!123456"));
        var auth = await loginResp.Content.ReadFromJsonAsync<LoginResponse>(JsonOptions);
        _client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", auth!.AccessToken);

        // 1. Legacy unversioned route
        var legacyResp = await _client.GetAsync("/api/workflows");
        Assert.Equal(HttpStatusCode.OK, legacyResp.StatusCode);
        Assert.True(legacyResp.Headers.TryGetValues("api-supported-versions", out var supported));
        Assert.Contains("1.0", supported);

        // 2. URI path segment /api/v1/workflows
        var v1UriResp = await _client.GetAsync("/api/v1/workflows");
        Assert.Equal(HttpStatusCode.OK, v1UriResp.StatusCode);

        // 3. Header X-Api-Version: 1.0
        using var headerReq = new HttpRequestMessage(HttpMethod.Get, "/api/workflows");
        headerReq.Headers.Add("X-Api-Version", "1.0");
        var headerResp = await _client.SendAsync(headerReq);
        Assert.Equal(HttpStatusCode.OK, headerResp.StatusCode);

        // 4. Unsupported version returns 404 (unmatched segment) or 400 (unsupported header)
        var v2Resp = await _client.GetAsync("/api/v2/workflows");
        Assert.Equal(HttpStatusCode.NotFound, v2Resp.StatusCode);

        using var badHeaderReq = new HttpRequestMessage(HttpMethod.Get, "/api/workflows");
        badHeaderReq.Headers.Add("X-Api-Version", "2.0");
        var badHeaderResp = await _client.SendAsync(badHeaderReq);
        Assert.Equal(HttpStatusCode.BadRequest, badHeaderResp.StatusCode);
    }

    private sealed class VersionedApiFactory(
        DbContextOptions<WorkWeaveDbContext> dbOptions) : WebApplicationFactory<Program>
    {
        protected override void ConfigureWebHost(IWebHostBuilder builder)
        {
            builder.UseEnvironment("Development");
            builder.UseSetting("ConnectionStrings:DefaultConnection", "DataSource=:memory:");
            builder.UseSetting("Jwt:Issuer", "WorkWeave.Tests");
            builder.UseSetting("Jwt:Audience", "WorkWeave.Tests.Client");
            builder.UseSetting("Jwt:SigningKey", "WorkWeaveSuperSecretTestSigningKey_AtLeast32Bytes!");
            builder.UseSetting("Jwt:AccessTokenExpirationMinutes", "60");
            builder.UseSetting("SeedAdmin:Email", "admin@workweave.local");
            builder.UseSetting("SeedAdmin:Password", "AdminPass!123456");
            builder.UseSetting("SeedAdmin:FullName", "Versioned Admin");
            builder.UseSetting("MSSQL_SA_PASSWORD", "TestDummyPassword!123");
            builder.UseSetting("SlaMonitor:Enabled", "false");

            builder.ConfigureServices(services =>
            {
                services.RemoveAll<DbContextOptions<WorkWeaveDbContext>>();
                services.RemoveAll<WorkWeaveDbContext>();
                services.AddSingleton(dbOptions);
                services.AddScoped<WorkWeaveDbContext>(_ => new TestSqliteWorkWeaveDbContext(dbOptions));
            });
        }
    }
}
