using System.Net;
using System.Text.Json;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;

namespace YoutubeStatKeeper.Tests.Endpoints;

/// <summary>
/// API 문서와 문서 화면이 실제 API와 맞는지 검증하는 테스트입니다.
/// </summary>
public class ApiDocsTests
{
    /// <summary>
    /// 생성된 OpenAPI 문서에서 API마다 경로와 내용을 짝지어 반환합니다.
    /// </summary>
    /// <param name="client">테스트 호스트 클라이언트.</param>
    /// <returns>경로와 GET 요청의 설명.</returns>
    private static async Task<List<(string Path, JsonElement Operation)>> GetOperationsAsync(HttpClient client)
    {
        using JsonDocument document = JsonDocument.Parse(await client.GetStringAsync("/openapi/v1.json"));
        return document.RootElement.GetProperty("paths").EnumerateObject()
            .Select(path => (path.Name, path.Value.GetProperty("get").Clone()))
            .ToList();
    }

    /// <summary>
    /// 요청 파라미터를 반환합니다. 파라미터가 없는 API면 비어 있습니다.
    /// </summary>
    /// <param name="operation">GET 요청의 설명.</param>
    /// <returns>파라미터 목록.</returns>
    private static IEnumerable<JsonElement> ParametersOf(JsonElement operation) =>
        operation.TryGetProperty("parameters", out JsonElement parameters) ? parameters.EnumerateArray() : [];

    /// <summary>
    /// 모든 API에 짧은 이름과 사용법이 있고, 모든 파라미터에 소문자로 시작하는 이름과 설명이 있는지 확인합니다.
    /// </summary>
    [Test]
    public async Task OpenApi_EveryOperation_HasTitleAndDescriptions()
    {
        // Arrange
        // 앱을 띄웁니다.
        await using var factory = new ApiFactory();

        // Act
        // 문서를 읽습니다.
        List<(string Path, JsonElement Operation)> operations = await GetOperationsAsync(factory.CreateClient());

        // Assert
        // 이름은 문서 주석의 문장이 아니라 따로 정한 짧은 이름이어야 하고, 설명에 코드 이름이 새어 나오면 안 됩니다.
        await Assert.That(operations.Count).IsEqualTo(15);
        foreach ((string path, JsonElement operation) in operations)
        {
            string title = operation.GetProperty("summary").GetString()!;
            await Assert.That(title).DoesNotContain("요청을 처리").Because(path);
            await Assert.That(operation.GetProperty("description").GetString()).IsNotEmpty().Because(path);
            await Assert.That(operation.GetProperty("tags").GetArrayLength()).IsEqualTo(1).Because(path);
            foreach (JsonElement parameter in ParametersOf(operation))
            {
                string name = parameter.GetProperty("name").GetString()!;
                await Assert.That(char.IsLower(name[0])).IsTrue().Because($"{path} {name}");
                await Assert.That(parameter.GetProperty("description").GetString()).IsNotEmpty().Because($"{path} {name}");
                await Assert.That(parameter.GetProperty("description").GetString()!).DoesNotContain("ListRequest").Because($"{path} {name}");
            }
        }
    }

    /// <summary>
    /// 문서에 고를 수 있다고 적힌 값을 API가 모두 받는지 확인합니다.
    /// </summary>
    [Test]
    public async Task OpenApi_ParameterChoices_AreAcceptedByApi()
    {
        // Arrange
        // 앱을 띄우고, 고를 수 있는 값이 있는 파라미터마다 요청을 만듭니다.
        await using var factory = new ApiFactory();
        HttpClient client = factory.CreateClient();
        List<string> urls = (await GetOperationsAsync(client))
            .SelectMany(x => ParametersOf(x.Operation)
                .Where(p => p.GetProperty("schema").TryGetProperty("enum", out _))
                .SelectMany(p => p.GetProperty("schema").GetProperty("enum").EnumerateArray()
                    .Select(choice => $"{x.Path}?{p.GetProperty("name").GetString()}={choice.GetString()}")))
            .ToList();

        // 영상은 상태 3개와 정렬 10개, 채널은 상태 3개와 정렬 8개입니다.
        await Assert.That(urls.Count).IsEqualTo(24);

        foreach (string url in urls)
        {
            // Act
            // 문서에 적힌 값으로 요청합니다.
            using HttpResponseMessage response = await client.GetAsync(url);

            // Assert
            // 모두 받아야 합니다.
            await Assert.That(response.StatusCode).IsEqualTo(HttpStatusCode.OK).Because(url);
        }
    }

    /// <summary>
    /// 운영 환경에서도 문서와 화면이 열리는지 확인합니다.
    /// </summary>
    [Test]
    public async Task Docs_InProduction_AreOpen()
    {
        // Arrange
        // 운영 환경으로 앱을 띄웁니다.
        await using var factory = new ApiFactory();
        await using WebApplicationFactory<Program> production =
            factory.WithWebHostBuilder(builder => builder.UseEnvironment("Production"));
        HttpClient client = production.CreateClient();

        foreach (string url in new[] { "/openapi/v1.json", "/docs/" })
        {
            // Act
            // 문서와 화면을 요청합니다.
            using HttpResponseMessage response = await client.GetAsync(url);

            // Assert
            // 둘 다 열려야 합니다.
            await Assert.That(response.StatusCode).IsEqualTo(HttpStatusCode.OK).Because(url);
        }
    }

    /// <summary>
    /// 문서의 서버 주소에 앱이 받은 요청의 주소가 들어가지 않는지 확인합니다.
    /// HTTPS 프록시 뒤에서 http 주소가 들어가면 브라우저가 화면에서 보내는 요청을 막습니다.
    /// </summary>
    [Test]
    public async Task OpenApi_ServerUrl_IsRelative()
    {
        // Arrange
        // 앱을 띄웁니다.
        await using var factory = new ApiFactory();

        // Act
        // 문서를 읽습니다.
        using JsonDocument document =
            JsonDocument.Parse(await factory.CreateClient().GetStringAsync("/openapi/v1.json"));

        // Assert
        // 문서를 연 주소를 그대로 쓰는 상대 주소 하나만 있어야 합니다.
        List<string?> urls = document.RootElement.GetProperty("servers").EnumerateArray()
            .Select(server => server.GetProperty("url").GetString())
            .ToList();
        await Assert.That(urls.Count).IsEqualTo(1);
        await Assert.That(urls[0]).IsEqualTo("/");
    }
}
