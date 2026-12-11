using System.Diagnostics;
using System.Net;
using System.Text;
using Junaid.GoogleGemini.Net.Exceptions;
using Junaid.GoogleGemini.Net.Extensions;
using Junaid.GoogleGemini.Net.Infrastructure;
using Junaid.GoogleGemini.Net.Services.Interfaces;
using Junaid.GoogleGemini.Net.Tests.Infrastructure;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace Junaid.GoogleGemini.Net.Tests.Services;

public class FileServiceTests
{
    [Fact]
    public async Task UploadFileAsync_PerformsResumableHandshake_AndReturnsFile()
    {
        // Step 1 response: empty 200 carrying the upload-session URL header.
        var start = new HttpResponseMessage(HttpStatusCode.OK);
        start.Headers.TryAddWithoutValidation("X-Goog-Upload-URL", "https://example.test/upload/session-1");

        // Step 2 response: the finalized file resource.
        const string fileJson =
            """{"file":{"name":"files/abc","mimeType":"image/png","state":"ACTIVE","uri":"https://example.test/files/abc"}}""";
        var finalize = FakeHttpMessageHandler.JsonResponse(HttpStatusCode.OK, fileJson);

        var handler = FakeHttpMessageHandler.Sequence(start, finalize);
        var files = BuildFileService(handler);
        var bytes = Encoding.UTF8.GetBytes("hello-file");

        var result = await files.UploadFileAsync(bytes, "image/png", "test.png");

        Assert.Equal("files/abc", result.Name);
        Assert.Equal("ACTIVE", result.State);
        Assert.Equal("https://example.test/files/abc", result.Uri);
        Assert.Equal(2, handler.CallCount); // start + finalize

        // The start request must declare the resumable protocol.
        Assert.True(handler.Requests[0].Headers.Contains("X-Goog-Upload-Protocol"));
        Assert.Equal("resumable", Header(handler.Requests[0], "X-Goog-Upload-Protocol"));
        Assert.Equal("start", Header(handler.Requests[0], "X-Goog-Upload-Command"));
        Assert.Equal(bytes.Length.ToString(), Header(handler.Requests[0], "X-Goog-Upload-Header-Content-Length"));
        Assert.Equal("image/png", Header(handler.Requests[0], "X-Goog-Upload-Header-Content-Type"));

        // The finalize request goes to the server-issued URL and carries the raw bytes.
        Assert.Equal("https://example.test/upload/session-1", handler.Requests[1].RequestUri!.ToString());
        Assert.Equal("0", Header(handler.Requests[1], "X-Goog-Upload-Offset"));
        Assert.Equal("upload, finalize", Header(handler.Requests[1], "X-Goog-Upload-Command"));
        Assert.Equal("hello-file", handler.RequestBodies[1]);
    }

    [Fact]
    public async Task UploadFileAsync_StartWithoutUploadUrl_Throws_AndMakesNoSecondRequest()
    {
        var handler = FakeHttpMessageHandler.RespondWith(HttpStatusCode.OK, "{}");
        var files = BuildFileService(handler);

        await Assert.ThrowsAsync<GeminiException>(
            () => files.UploadFileAsync(Encoding.UTF8.GetBytes("x"), "text/plain", "x.txt"));

        Assert.Equal(1, handler.CallCount);
    }

    [Fact]
    public async Task UploadFileAsync_StartGets503_MakesOneRequest_AndThrows()
    {
        var handler = FakeHttpMessageHandler.RespondWith(HttpStatusCode.ServiceUnavailable, "{}");
        var files = BuildFileService(handler);

        var ex = await Assert.ThrowsAsync<GeminiApiException>(
            () => files.UploadFileAsync(Encoding.UTF8.GetBytes("x"), "text/plain", "x.txt"));

        Assert.Equal(HttpStatusCode.ServiceUnavailable, ex.StatusCode);
        Assert.Equal(1, handler.CallCount);
    }

    [Fact]
    public async Task GetFileAsync_NormalizesBothNameForms_ToTheSamePath()
    {
        var handler = FakeHttpMessageHandler.RespondWith(
            HttpStatusCode.OK, """{"name":"files/abc","state":"ACTIVE"}""");
        var files = BuildFileService(handler);

        await files.GetFileAsync("abc");
        await files.GetFileAsync("files/abc");

        Assert.Equal(2, handler.CallCount);
        Assert.EndsWith("/v1beta/files/abc", handler.Requests[0].RequestUri!.AbsolutePath);
        Assert.Equal(handler.Requests[0].RequestUri!.AbsolutePath, handler.Requests[1].RequestUri!.AbsolutePath);
        Assert.DoesNotContain("files/files", handler.Requests[0].RequestUri!.AbsolutePath);
    }

    [Fact]
    public async Task GetFileAsync_EmptyObjectBody_ReturnsNullPropertiesWithoutThrowing()
    {
        var handler = FakeHttpMessageHandler.RespondWith(HttpStatusCode.OK, "{}");
        var files = BuildFileService(handler);

        var file = await files.GetFileAsync("files/abc");

        Assert.Null(file.Name);
        Assert.Null(file.State);
        Assert.Null(file.MimeType);
    }

    [Fact]
    public async Task ListFilesAsync_SendsPageSizeAndEscapedPageToken_AndReadsNextPageToken()
    {
        var handler = FakeHttpMessageHandler.RespondWith(
            HttpStatusCode.OK, """{"files":[],"nextPageToken":"files-next"}""");
        var files = BuildFileService(handler);

        var page = await files.ListFilesAsync(pageSize: 5, pageToken: "a+b/c");

        var query = handler.Requests[0].RequestUri!.Query;
        Assert.Contains("pageSize=5", query);
        Assert.Contains("pageToken=", query);
        Assert.DoesNotContain("pageToken=a+b/c", query);
        Assert.Contains("%2B", query);
        Assert.Equal("files-next", page.NextPageToken);
    }

    [Fact]
    public async Task FilesEndpoints_UseDocumentedMethodsAndPaths()
    {
        var handler = new FakeHttpMessageHandler(request =>
        {
            var path = request.RequestUri!.AbsolutePath;
            if (request.Method == HttpMethod.Delete)
            {
                return new HttpResponseMessage(HttpStatusCode.OK);
            }

            if (path.EndsWith("/v1beta/files", StringComparison.Ordinal))
            {
                return FakeHttpMessageHandler.JsonResponse(HttpStatusCode.OK, """{"files":[]}""");
            }

            return FakeHttpMessageHandler.JsonResponse(HttpStatusCode.OK, """{"name":"files/abc"}""");
        });
        var files = BuildFileService(handler);

        await files.GetFileAsync("files/abc");
        await files.ListFilesAsync();
        await files.DeleteFileAsync("files/abc");

        Assert.Equal(HttpMethod.Get, handler.Requests[0].Method);
        Assert.EndsWith("/v1beta/files/abc", handler.Requests[0].RequestUri!.AbsolutePath);
        Assert.Equal(HttpMethod.Get, handler.Requests[1].Method);
        Assert.EndsWith("/v1beta/files", handler.Requests[1].RequestUri!.AbsolutePath);
        Assert.Equal(HttpMethod.Delete, handler.Requests[2].Method);
        Assert.EndsWith("/v1beta/files/abc", handler.Requests[2].RequestUri!.AbsolutePath);
    }

    [Fact]
    public async Task WaitUntilActiveAsync_Throws_WhenStateIsFailed()
    {
        var handler = FakeHttpMessageHandler.RespondWith(
            HttpStatusCode.OK, """{"name":"files/abc","state":"FAILED"}""");
        var files = BuildFileService(handler);

        await Assert.ThrowsAnyAsync<Exception>(
            () => files.WaitUntilActiveAsync(
                "files/abc", pollInterval: TimeSpan.FromMilliseconds(10), timeout: TimeSpan.FromMilliseconds(200)));

        Assert.Equal(1, handler.CallCount);
    }

    [Fact]
    public async Task WaitUntilActiveAsync_StopsPromptly_WhenTokenIsCancelled()
    {
        var handler = FakeHttpMessageHandler.RespondWith(
            HttpStatusCode.OK, """{"name":"files/abc","state":"PROCESSING"}""");
        var files = BuildFileService(handler);

        using var cts = new CancellationTokenSource(TimeSpan.FromMilliseconds(50));
        var stopwatch = Stopwatch.StartNew();
        var ex = await Record.ExceptionAsync(
            () => files.WaitUntilActiveAsync(
                "files/abc",
                pollInterval: TimeSpan.FromMilliseconds(10),
                timeout: null,
                cancellationToken: cts.Token));
        stopwatch.Stop();

        Assert.NotNull(ex);
        Assert.True(
            stopwatch.Elapsed < TimeSpan.FromSeconds(2),
            $"expected the cancelled wait to end under 2 s, took {stopwatch.Elapsed}");
    }

    [Fact]
    public async Task WaitUntilActiveAsync_NegativePollInterval_ThrowsArgumentOutOfRange()
    {
        var handler = FakeHttpMessageHandler.RespondWith(
            HttpStatusCode.OK, """{"name":"files/abc","state":"PROCESSING"}""");
        var files = BuildFileService(handler);

        await Assert.ThrowsAsync<ArgumentOutOfRangeException>(
            () => files.WaitUntilActiveAsync(
                "files/abc", pollInterval: TimeSpan.FromSeconds(-1)));
    }

    private static string? Header(HttpRequestMessage request, string name) =>
        request.Headers.TryGetValues(name, out var values) ? values.FirstOrDefault() : null;

    [Fact]
    public async Task DownloadFileAsync_ReturnsRawBytes()
    {
        var bytes = new byte[] { 1, 2, 3, 4, 5 };
        var handler = new FakeHttpMessageHandler(req =>
        {
            Assert.Equal(HttpMethod.Get, req.Method);
            Assert.Contains("download/v1beta/files/abc:download", req.RequestUri!.ToString());
            Assert.Contains("alt=media", req.RequestUri!.ToString());
            return new HttpResponseMessage(HttpStatusCode.OK) { Content = new ByteArrayContent(bytes) };
        });
        var files = BuildFileService(handler);

        var result = await files.DownloadFileAsync("files/abc");

        Assert.Equal(bytes, result);
    }

    [Fact]
    public async Task DownloadFileAsync_NormalizesBareName()
    {
        var handler = new FakeHttpMessageHandler(req =>
        {
            Assert.Contains("download/v1beta/files/abc:download", req.RequestUri!.ToString());
            return new HttpResponseMessage(HttpStatusCode.OK) { Content = new ByteArrayContent(new byte[] { 9 }) };
        });
        var files = BuildFileService(handler);

        await files.DownloadFileAsync("abc"); // no "files/" prefix supplied
    }

    [Fact]
    public async Task GetFileAsync_NonJsonErrorBody_StillThrowsGeminiApiExceptionWithStatus()
    {
        var handler = new FakeHttpMessageHandler(_ => new HttpResponseMessage(HttpStatusCode.ServiceUnavailable)
        {
            Content = new StringContent("<html>Upstream error</html>", Encoding.UTF8, "text/html"),
        });
        var files = BuildFileService(handler);

        var ex = await Assert.ThrowsAsync<GeminiApiException>(() => files.GetFileAsync("files/abc"));

        Assert.Equal(HttpStatusCode.ServiceUnavailable, ex.StatusCode);
        Assert.Contains("Files API get file failed with status 503.", ex.Message);
        Assert.Null(ex.Error);
    }

    [Fact]
    public async Task GetFileAsync_EmptyErrorBody_StillThrowsGeminiApiExceptionWithStatus()
    {
        var handler = new FakeHttpMessageHandler(_ => new HttpResponseMessage(HttpStatusCode.InternalServerError)
        {
            Content = new StringContent(string.Empty, Encoding.UTF8, "application/json"),
        });
        var files = BuildFileService(handler);

        var ex = await Assert.ThrowsAsync<GeminiApiException>(() => files.GetFileAsync("files/abc"));

        Assert.Equal(HttpStatusCode.InternalServerError, ex.StatusCode);
        Assert.Contains("Files API get file failed with status 500.", ex.Message);
        Assert.Null(ex.Error);
    }

    [Fact]
    public async Task WaitUntilActiveAsync_TimeoutShorterThanOnePoll_EndsNearTheTimeout()
    {
        var fake = FakeHttpMessageHandler.RespondWith(
            HttpStatusCode.OK, """{"name":"files/abc","state":"PROCESSING"}""");
        var files = BuildFileService(fake);
        await files.GetFileAsync("files/abc"); // warm up the pipeline

        var stopwatch = Stopwatch.StartNew();
        var call = files.WaitUntilActiveAsync(
            "files/abc",
            pollInterval: TimeSpan.FromSeconds(3),
            timeout: TimeSpan.FromMilliseconds(500));

        var finished = await Task.WhenAny(call, Task.Delay(TimeSpan.FromSeconds(10)));
        stopwatch.Stop();
        Assert.Same(call, finished);

        await Assert.ThrowsAsync<GeminiTimeoutException>(() => call);
        Assert.True(
            stopwatch.Elapsed < TimeSpan.FromSeconds(1.5),
            $"a 500 ms timeout took {stopwatch.Elapsed.TotalMilliseconds:F0} ms; " +
            $"requests = {fake.CallCount}");
    }

    [Fact]
    public async Task WaitUntilActiveAsync_TerminalOnTheLastPoll_ReturnsTheFile()
    {
        var fake = FakeHttpMessageHandler.Sequence(
            FakeHttpMessageHandler.JsonResponse(
                HttpStatusCode.OK, """{"name":"files/abc","state":"PROCESSING"}"""),
            FakeHttpMessageHandler.JsonResponse(
                HttpStatusCode.OK, """{"name":"files/abc","state":"PROCESSING"}"""),
            FakeHttpMessageHandler.JsonResponse(
                HttpStatusCode.OK, """{"name":"files/abc","state":"ACTIVE"}"""));
        var files = BuildFileService(fake);
        await files.GetFileAsync("files/abc"); // warm up the pipeline

        var stopwatch = Stopwatch.StartNew();
        var file = await files.WaitUntilActiveAsync(
            "files/abc",
            pollInterval: TimeSpan.FromSeconds(3),
            timeout: TimeSpan.FromMilliseconds(500));
        stopwatch.Stop();

        Assert.Equal("ACTIVE", file.State);
        Assert.Equal(3, fake.CallCount);
        Assert.True(
            stopwatch.Elapsed < TimeSpan.FromSeconds(1.5),
            $"the last poll took {stopwatch.Elapsed.TotalMilliseconds:F0} ms");
    }

    private static IFileService BuildFileService(FakeHttpMessageHandler handler)
    {
        var services = new ServiceCollection();
        services.AddLogging();
        services.AddGemini(o =>
        {
            o.ApiKey = "AIzaSyDUMMY_KEY_FOR_UNIT_TESTS_12345";
            o.BaseUrl = new Uri("https://example.test/v1beta/");
            o.RateLimit.Enabled = false;
        });

        // Override the Files client's primary handler with our fake.
        services.AddHttpClient(GeminiHttpClients.Files).ConfigurePrimaryHttpMessageHandler(() => handler);

        return services.BuildServiceProvider().GetRequiredService<IFileService>();
    }
}
