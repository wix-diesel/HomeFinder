using HomeFinder.Application.Services;
using HomeFinder.Infrastructure.Services;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using SkiaSharp;
using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;

namespace IntegrationTests;

[Collection("ImageTests")]
public class UserProfileAvatarIntegration : IClassFixture<TestApplicationFactory>
{
    private readonly TestApplicationFactory _factory;

    public UserProfileAvatarIntegration(TestApplicationFactory factory)
    {
        _factory = factory;
    }

    [Fact]
    public async Task UploadAndGetAvatar_Flow_Works()
    {
        // 認証済みテストユーザーとメモリ上の Blob を使い、画像処理だけ実装に戻す。
        await using var factory = _factory.WithWebHostBuilder(builder =>
            builder.ConfigureServices(services =>
            {
                services.RemoveAll<IImageProcessor>();
                services.AddSingleton<IImageProcessor, SkiaSharpImageProcessor>();
            }));
        using var client = factory.CreateClient();
        using var profile = await client.GetAsync("/api/users/me/profile");
        profile.EnsureSuccessStatusCode();

        using var jpeg = JpegFixture.CreateOrientedJpeg(SKEncodedOrigin.RightTop);
        using var content = new MultipartFormDataContent();
        var imageContent = new StreamContent(jpeg);
        imageContent.Headers.ContentType = new MediaTypeHeaderValue("image/jpeg");
        content.Add(imageContent, "file", "avatar.jpg");

        using var upload = await client.PostAsync("/api/users/me/profile/avatar", content);
        Assert.Equal(HttpStatusCode.NoContent, upload.StatusCode);

        using var get = await client.GetAsync("/api/users/me/profile/avatar");
        Assert.Equal(HttpStatusCode.OK, get.StatusCode);
        Assert.Equal("image/webp", get.Content.Headers.ContentType?.MediaType);
        Assert.EndsWith(".webp", get.Content.Headers.ContentDisposition?.FileNameStar);

        var bytes = await get.Content.ReadAsByteArrayAsync();
        Assert.Equal(-1, bytes.AsSpan().IndexOf("EXIF"u8));
        Assert.Equal(-1, bytes.AsSpan().IndexOf("2025:04:03 12:34:56"u8));
        using var codec = SKCodec.Create(new MemoryStream(bytes));
        Assert.NotNull(codec);
        Assert.Equal(SKEncodedImageFormat.Webp, codec.EncodedFormat);
        Assert.Equal(SKEncodedOrigin.TopLeft, codec.EncodedOrigin);
        using var bitmap = SKBitmap.Decode(codec);
        Assert.NotNull(bitmap);
        Assert.Equal(40, bitmap.Width);
        Assert.Equal(80, bitmap.Height);
        // 右に90度回転すると左下の青い領域が左上に移る。
        Assert.InRange(bitmap.GetPixel(5, 5).Blue, 225, 255);

        var payload = new { displayName = "テストユーザ" };
        using var put = await client.PutAsJsonAsync("/api/users/me/profile", payload);
        Assert.Equal(HttpStatusCode.OK, put.StatusCode);
        Assert.DoesNotContain("avatarImagePath", await put.Content.ReadAsStringAsync());
    }
}
