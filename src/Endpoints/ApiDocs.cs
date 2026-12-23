using System.Text.Json;
using System.Text.Json.Nodes;
using Microsoft.OpenApi;
using Scalar.AspNetCore;

namespace YoutubeStatKeeper.Service.Endpoints;

/// <summary>
/// API 문서(OpenAPI)와, 문서를 보며 요청을 보내 볼 수 있는 화면을 구성합니다.
/// 설명은 처리 메서드와 응답 형식의 문서 주석에서 옮겨지고, 여기서는 주석으로 나타낼 수 없는 것만 채웁니다.
/// </summary>
internal static class ApiDocs
{
    /// <summary>
    /// 문서 화면의 경로입니다.
    /// </summary>
    public const string Path = "/docs";

    /// <summary>
    /// 영상 API의 분류 이름입니다.
    /// </summary>
    public const string VideoTag = "영상";

    /// <summary>
    /// 채널 API의 분류 이름입니다.
    /// </summary>
    public const string ChannelTag = "채널";

    /// <summary>
    /// 순위·돌파 기록 API의 분류 이름입니다.
    /// </summary>
    public const string RankingTag = "순위와 기록";

    /// <summary>
    /// 수집 API의 분류 이름입니다.
    /// </summary>
    public const string CollectionTag = "수집";

    /// <summary>
    /// 문서에 예시로 넣을 영상 ID입니다.
    /// </summary>
    public const string ExampleVideoId = "cYRkZmBuDqI";

    /// <summary>
    /// 문서에 예시로 넣을 채널 ID입니다.
    /// </summary>
    public const string ExampleChannelId = "UCuCuz9DzBYyw0PBV1yqo2EQ";

    // 화면에 나오는 분류 순서
    private static readonly string[] TagOrder = [VideoTag, ChannelTag, RankingTag, CollectionTag];

    /// <summary>
    /// API 문서 생성을 등록합니다.
    /// </summary>
    /// <param name="services">서비스 컬렉션.</param>
    /// <returns>같은 서비스 컬렉션.</returns>
    public static IServiceCollection AddApiDocs(this IServiceCollection services) => services.AddOpenApi(options =>
    {
        // 문서의 제목과 분류 순서를 정합니다.
        options.AddDocumentTransformer((document, _, _) =>
        {
            document.Info = new OpenApiInfo
            {
                Title = "창팝위키 유튜브 통계 API",
                Version = "v1",
                Description = "창팝위키에 등재된 영상과 그 영상을 올린 채널의 유튜브 통계를 조회하는 API입니다. "
                    + "설명에 나오는 run은 수집 한 번을 뜻합니다. 시각은 UTC, 날짜는 한국 시간(KST) 기준입니다.",
            };
            document.Tags = new HashSet<OpenApiTag>(TagOrder.Select(name => new OpenApiTag { Name = name }));

            // 기본값은 앱이 받은 요청의 주소입니다. HTTPS 프록시 뒤에서는 http 주소가 되어 브라우저가 화면의 요청을 막으므로,
            // 문서를 연 주소를 그대로 쓰게 합니다.
            document.Servers = [new OpenApiServer { Url = "/" }];
            return Task.CompletedTask;
        });

        // 파라미터 묶음 형식의 속성 이름은 대문자로 시작하므로, 응답 필드와 같은 표기로 맞춥니다.
        options.AddOperationTransformer((operation, _, _) =>
        {
            foreach (OpenApiParameter parameter in operation.Parameters?.OfType<OpenApiParameter>() ?? [])
                parameter.Name = JsonNamingPolicy.CamelCase.ConvertName(parameter.Name ?? "");
            return Task.CompletedTask;
        });
    });

    /// <summary>
    /// API 문서와 화면의 경로를 연결합니다.
    /// </summary>
    /// <param name="app">웹 앱.</param>
    public static void MapApiDocs(this WebApplication app)
    {
        app.MapOpenApi();
        app.MapScalarApiReference(Path, options =>
        {
            options.Title = "창팝위키 유튜브 통계 API";
            options.Localization = new ScalarLocalizationOptions { Locale = "ko" };

            // 화면이 요청을 보낼 주소를 브라우저에 열린 주소로 정합니다. 프록시가 앱을 하위 경로에 두어도 요청이 앱에 닿습니다.
            options.DynamicBaseServerUrl = true;

            // 응답 형식은 API마다 나오므로 따로 모은 목록을 숨기고, 외부 서비스로 보내거나 잇는 기능을 끕니다.
            options.HideModels = true;
            options.ShowDeveloperTools = DeveloperToolsVisibility.Never;
            options.Telemetry = false;
            options.HideOpenInAiLinks = true;
            options.HideClientButton = true;
            options.Agent = new ScalarAgentOptions { Disabled = true };
            options.Mcp = new ScalarMcpOptions { Disabled = true };
        });
    }

    /// <summary>
    /// 문서와 화면에 나올 API 이름을 정합니다.
    /// 문서 주석의 요약은 코드를 읽는 사람을 위한 문장이라 이름으로 쓰기에 길고, WithSummary로 정한 이름보다 우선하므로 여기서 바꿉니다.
    /// </summary>
    /// <param name="builder">엔드포인트 빌더.</param>
    /// <param name="title">API 이름.</param>
    /// <returns>같은 엔드포인트 빌더.</returns>
    public static RouteHandlerBuilder WithTitle(this RouteHandlerBuilder builder, string title) =>
        builder.AddOpenApiOperationTransformer((operation, _, _) =>
        {
            operation.Summary = title;
            return Task.CompletedTask;
        });

    /// <summary>
    /// 문서에서 파라미터 하나의 예시와 고를 수 있는 값을 채우고, 설명에 덧붙입니다.
    /// 기본값과 범위는 스키마에 넣지 않고 덧붙이는 설명에 적습니다. 스키마에 넣으면 화면이 기본값을 요청에 늘 붙여, ids처럼 혼자 써야 하는 파라미터를 쓸 수 없게 됩니다.
    /// </summary>
    /// <param name="builder">엔드포인트 빌더.</param>
    /// <param name="name">파라미터 이름.</param>
    /// <param name="example">화면에 미리 채워 둘 예시. 없으면 비워 둡니다.</param>
    /// <param name="choices">고를 수 있는 값. 없으면 표시하지 않습니다.</param>
    /// <param name="note">문서 주석의 설명 뒤에 덧붙일 문장. 없으면 덧붙이지 않습니다.</param>
    /// <returns>같은 엔드포인트 빌더.</returns>
    public static RouteHandlerBuilder WithParameter(
        this RouteHandlerBuilder builder,
        string name,
        JsonNode? example = null,
        IEnumerable<string>? choices = null,
        string? note = null) =>
        builder.AddOpenApiOperationTransformer((operation, context, _) =>
        {
            // 파라미터 이름이 바뀌었는데 여기만 옛 이름으로 남는 일이 없도록, 파라미터가 없으면 예외로 알립니다.
            OpenApiParameter parameter = operation.Parameters?.OfType<OpenApiParameter>()
                .FirstOrDefault(p => string.Equals(p.Name, name, StringComparison.OrdinalIgnoreCase))
                ?? throw new InvalidOperationException($"{context.Description.RelativePath}에 {name} 파라미터가 없습니다.");

            parameter.Example = example;
            if (choices is not null && parameter.Schema is OpenApiSchema schema)
                schema.Enum = choices.Select(choice => (JsonNode)choice).ToList();
            if (note is not null)
                parameter.Description = $"{parameter.Description} {note}";
            return Task.CompletedTask;
        });

    /// <summary>
    /// 문서에서 목록을 나누는 limit의 기본값과 최댓값을 채웁니다.
    /// </summary>
    /// <param name="builder">엔드포인트 빌더.</param>
    /// <param name="defaultLimit">요청에 limit가 없을 때 조회할 항목 수.</param>
    /// <param name="maxLimit">limit의 상한.</param>
    /// <returns>같은 엔드포인트 빌더.</returns>
    public static RouteHandlerBuilder WithLimit(
        this RouteHandlerBuilder builder,
        int defaultLimit = ListRequest.DefaultLimit,
        int maxLimit = ListRequest.MaxLimit) =>
        builder.WithParameter("limit", note: $"기본값은 {defaultLimit}, 최댓값은 {maxLimit}입니다.");
}
