namespace YoutubeStatKeeper.Service.Workers;

public class CollectionOptions
{
    public const string SectionName = "Collection";

    // 일일 수집 시각 (KST)
    public TimeOnly TimeKst { get; set; } = new(0, 0);

    // 실패 후 같은 KST 날짜 안에서 다시 시도하기까지의 간격
    public TimeSpan RetryInterval { get; set; } = TimeSpan.FromHours(1);

    // 하루 최대 자동(Scheduled) 실행 횟수
    public int MaxRunsPerDay { get; set; } = 4;
}
