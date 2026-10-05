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

    // 직전 성공 run 대비 소스 ID 수(및 API가 반환한 영상 수)가 이 비율 미만이면 run을 중단한다.
    public double SourceShrinkThreshold { get; set; } = 0.5;
}
