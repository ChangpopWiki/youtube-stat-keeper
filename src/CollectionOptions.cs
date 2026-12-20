namespace YoutubeStatKeeper.Service;

/// <summary>
/// 자동 수집의 예정 시각, 재시도, 소스 이상 가드를 정하는 설정입니다.
/// </summary>
public class CollectionOptions
{
    /// <summary>
    /// 설정 파일에서 이 설정을 읽어 올 섹션 이름입니다.
    /// </summary>
    public const string SectionName = "Collection";

    /// <summary>
    /// 예정 시각의 기준이 되는 KST 시각을 가져오거나 설정합니다. 이 시각부터 <see cref="Interval"/>마다 자동 수집합니다.
    /// </summary>
    public TimeOnly TimeKst { get; set; } = new(0, 0);

    /// <summary>
    /// 자동 수집 간격을 가져오거나 설정합니다.
    /// </summary>
    public TimeSpan Interval { get; set; } = TimeSpan.FromDays(1);

    /// <summary>
    /// 실패 후 같은 예정분 안에서 다시 시도하기까지의 간격을 가져오거나 설정합니다.
    /// </summary>
    public TimeSpan RetryInterval { get; set; } = TimeSpan.FromHours(1);

    /// <summary>
    /// 예정 시각 하나당 최대 자동(Scheduled) 실행 횟수를 가져오거나 설정합니다.
    /// </summary>
    public int MaxRunsPerSchedule { get; set; } = 4;

    /// <summary>
    /// 소스 이상 가드의 하한 비율을 가져오거나 설정합니다.
    /// 직전 성공 run 대비 소스 ID 수(및 API가 반환한 영상 수)가 이 비율 미만이면 run을 중단합니다.
    /// </summary>
    public double SourceShrinkThreshold { get; set; } = 0.5;
}
