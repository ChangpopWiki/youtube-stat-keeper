# 용어집

코드, 주석, 문서, 로그에서 쓰는 용어입니다.

## 실행 방식

이 서비스는 프로세스 두 종류로 실행됩니다. 두 프로세스는 같은 SQLite DB를 씁니다.

| 용어 | 코드 / CLI | 뜻 |
|---|---|---|
| 상주 서비스 | `RunScheduler` | 웹 API와 스케줄러를 함께 띄워 두고 계속 실행하는 프로세스입니다. 예정 시각마다 자동으로 수집합니다. |
| 즉시 수집 | `--collect-now` | 스케줄과 관계없이 수집을 한 번만 실행하고 끝나는 프로세스입니다. |

## 추적 대상

| 용어 | 코드 | 뜻 |
|---|---|---|
| 추적 대상 | `ITrackedEntity<TMetadata>` | 수집할 때마다 통계를 기록하는 영상과 채널을 함께 부르는 말입니다. |
| 소스 | `IVideoIdSource`, 설정 `VideoSource:*` | 추적할 영상 ID 목록을 주는 외부 엔드포인트입니다(`cargo`, `text`). |
| 정규화 | `VideoIds.Normalize` | 소스가 준 ID에서 중복을 없애고, 형식(영숫자·`_`·`-` 11자)이 틀린 ID를 경고와 함께 빼는 일입니다. |
| 소스 ID | `FetchResult.SourceIds` | 이번 수집에서 소스가 준 영상 ID를 정규화한 목록입니다. |
| 참조 채널 | `FetchResult.ReferencedChannelIds` | API가 반환한 영상을 올린 채널입니다. 채널 목록을 따로 받지 않고, 이 집합만 추적합니다. |

## 추적 상태

영상·채널마다 하나씩 갖는 상태입니다. 코드에서는 `TrackingStatus`, API에서는 필드 `status`입니다. run의 상태(`RunStatus`)와는 다른 개념입니다.

| 값 | 영상 | 채널 |
|---|---|---|
| `Available` | 소스에 있고 API가 반환했습니다. | 이번에 받은 영상이 가리키고, API가 반환했습니다. |
| `Unavailable` | 소스에 있지만 API가 반환하지 않았습니다(삭제·비공개 등). | 이번에 받은 영상이 가리키지만, API가 반환하지 않았습니다(채널 삭제·해지 등). |
| `Untracked` | 소스에서 빠졌습니다. | 이번에 받은 영상 중 이 채널을 가리키는 영상이 없습니다. |

- **상태 결정**(`FetchResult.VideoStatuses`, `ChannelStatuses`): 소스(채널은 참조 여부)에 있는 대상은 API가 반환했으면 Available, 아니면 Unavailable로 정해집니다. 여기에 없는 대상은 모두 Untracked입니다. 세 조건은 서로 겹치지 않으므로, 대상마다 정확히 하나의 상태가 됩니다.
- **상태 전이**(`TrackedWriter.ApplyStatusesAsync`): 정해진 상태를 적용해 추적 상태가 실제로 바뀐 경우를 말합니다. 바뀔 때만 상태 이력에 한 행을 남깁니다. 반영(upsert)은 상태를 바꾸지 않으므로 둘의 호출 순서는 결과에 영향이 없습니다.
- 상태가 Unavailable이나 Untracked가 돼도 통계와 메타데이터는 마지막 값을 그대로 둡니다.

## 수집 run

| 용어 | 코드 | 뜻 |
|---|---|---|
| run | `Run`, 테이블 `collection_runs`, API `/collection-runs` | 수집 한 번입니다. 성공하든 실패하든 한 행씩 남습니다. 다른 테이블의 `run_id`가 이 행을 가리킵니다. |
| run 저장소 | `RunStore` | run 테이블을 읽고 쓰는 유일한 클래스입니다. run의 시작과 종료를 기록하며, 종료는 그 run이 아직 `Running`일 때만 기록합니다. |
| 시작 방식(trigger) | `RunTrigger` | run을 어떻게 시작했는지입니다. `Scheduled`는 상주 서비스의 일일 스케줄, `Manual`은 즉시 수집입니다. `Imported`는 이 설계 이전(2026-09)에 수집한 데이터를 옮기면서 날짜별로 만든 run이라, 새로 시작할 수 없습니다. |
| run 상태 | `RunStatus` | `Running`으로 시작해 `Succeeded`·`Failed`·`Aborted` 중 하나로 **한 번만** 끝납니다. |
| 중단(Aborted) | `RunStatus.Aborted` | 소스 이상 가드에 걸려 아무것도 반영하지 않고 멈춘 run입니다. 오류로 끝난 Failed와는 다릅니다. |
| 비정상 종료로 남은 run 정리 | `RunStore.FailInterruptedAsync` | 프로세스가 비정상 종료돼 `Running`으로 남은 run을 `Failed`로 바꾸는 일입니다. 상주 서비스가 기동할 때만 하고, 즉시 수집은 하지 않습니다(실행 중인 상주 서비스의 run과 구별할 수 없으므로). |
| 이미 실행 중 | `RunAlreadyRunningException` | 다른 run이 `Running`이라 새 run을 시작하지 못한 경우입니다. `status = 'Running'`인 행에만 걸리는 부분 유니크 인덱스가 `Running` run을 하나로 제한합니다. |
| 이미 끝난 run | `RunAlreadyFinishedException` | 끝내려는 run을 다른 프로세스가 먼저 정리해 버려 종료를 기록할 수 없는 경우입니다. 이때는 반영 전체를 롤백합니다. |

## 수집 파이프라인

run 하나는 Fetch → Guard → Apply 순서로 진행합니다(`RunPipeline`).

| 용어 | 코드 | 뜻 |
|---|---|---|
| Fetch | `Fetcher` | 소스와 YouTube API에서 데이터를 가져오는 단계입니다. 네트워크만 쓰고 DB에는 쓰지 않습니다. |
| 수집 결과 | `FetchResult` | Fetch 단계가 메모리에 모은 소스 ID와 영상·채널 DTO입니다. |
| Guard(소스 이상 가드) | `SourceGuard.FindAbortReason` | 소스 ID 수나 API가 반환한 영상 수가 직전 성공 run보다 크게 줄었으면 run을 중단(Aborted)하는 검사입니다. 중단 사유를 반환하고, 문제가 없으면 null을 반환합니다. |
| 축소 하한 | 설정 `Collection:SourceShrinkThreshold` | 직전 성공 run 대비 허용하는 최소 비율입니다. 이보다 적으면 가드에 걸립니다. |
| 가드 우회 | `--allow-shrink` | 추적 목록을 의도적으로 크게 줄였을 때 가드를 한 번 건너뜁니다. |
| Apply | `Applier` | 수집 결과를 DB에 반영하는 단계입니다. DB만 쓰고 네트워크는 쓰지 않으며, 트랜잭션 하나로 처리합니다. |
| 기록기(writer) | `TrackedWriter`, `VideoWriter`, `ChannelWriter` | 추적 대상 한 종류의 DB 쓰기를 모두 맡습니다. 반영 규칙은 `TrackedWriter`에 있고, 종류마다 다른 필드 매핑은 파생 클래스에 있습니다. 로거와는 관계없습니다. |
| upsert | `TrackedWriter.UpsertAsync`, `UpsertResult` | 없으면 추가하고 있으면 갱신하는 일입니다. 신규 수와 메타데이터가 바뀐 수를 셉니다. |
| 쿼터 유닛 | `QuotaUnits` | YouTube API 사용량입니다. `videos.list`나 `channels.list`를 한 번 요청할 때마다 1유닛을 씁니다. |
| 요청당 최대 ID 수 | `Fetcher.MaxIdsPerRequest` (50) | YouTube API 요청 하나에 넣을 수 있는 ID 수입니다. 추적 대상이 이보다 많으면 요청을 나눠 보냅니다. |
| API 재시도 | `RetryPolicy` | 실패한 API 요청 하나를 최대 3회까지, 간격을 두 배씩 늘리며 다시 요청하는 일입니다. 그래도 실패하면 run 전체가 Failed가 됩니다. 아래의 재시도 간격(run 단위)과는 다릅니다. |
| DB 묶음 | `DbBatch.Size` (500) | DB 조회 하나의 IN 절에 넣는 ID 수입니다. 요청당 최대 ID 수와는 별개입니다. |

## 저장 데이터

| 용어 | 테이블 / C# 모델 | 뜻 |
|---|---|---|
| 현재 상태 행 | `videos`, `channels` / `Video`, `Channel` | 추적 대상마다 하나씩 있는 행입니다. 최신 메타데이터, 최신 통계, 추적 상태를 담습니다. 썸네일 URL처럼 이력을 남기지 않는 값도 여기에만 둡니다. |
| 메타데이터 | (현재 상태 행과 이력 행의 컬럼) / `VideoMetadata`, `ChannelMetadata` | 제목, 설명, 태그처럼 통계가 아닌 정적 필드를 묶은 것입니다. 값으로 비교해 변경을 감지합니다. |
| 메타데이터 이력 | `video_metadata_history`, `channel_metadata_history` / `VideoMetadataHistory`, `ChannelMetadataHistory` | 메타데이터가 바뀔 때마다 그 시점의 메타데이터 전체를 복제해 남기는 행입니다. 바뀐 필드만이 아니라 전체를 남깁니다. |
| 상태 이력 | `video_status_history`, `channel_status_history` / `VideoStatusHistory`, `ChannelStatusHistory` | 상태 전이마다 한 행씩 남기는 기록입니다. |
| 통계 이력 | `video_stats_history`, `channel_stats_history` / `VideoStatsHistory`, `ChannelStatsHistory` | 성공한 run마다 반환된 추적 대상 하나당 한 행씩 남기는 조회수 등의 통계입니다. 키는 (대상, run)이고, 한 번 쓴 행은 바꾸지 않습니다. |
| 수집 시각 | API `collectedAt` | 통계 이력 항목을 남긴 run의 시작 시각(`StartedAt`)입니다. |
| 기록 날짜 | `RecordedDate`, API `recordedDate` | 이력 행을 남긴 run이 시작한 KST 날짜입니다. 이력을 날짜로 훑어볼 때 씁니다. 같은 날의 이력이 여럿이면 `runId`로 구분합니다. |
| KST | `KstDate` | 날짜는 모두 한국 시간(UTC+9) 기준입니다. 시각은 UTC로 저장하고 응답합니다. |

## 스케줄과 상태 점검

| 용어 | 코드 | 뜻 |
|---|---|---|
| 기준 시각 | 설정 `Collection:TimeKst` | 예정 시각을 세기 시작하는 KST 시각(`HH:mm`)입니다. |
| 수집 간격 | 설정 `Collection:Interval` | 예정 시각 사이의 간격입니다. 기본은 하루입니다. |
| 예정 시각 | `RunSchedule.LastScheduledUtc` | 기준 시각부터 수집 간격마다 돌아오는 자동 수집 시점입니다. `LastScheduledUtc`는 지금을 기준으로 가장 최근에 지난 예정 시각을 구합니다. |
| 예정분 | `RunSchedule.Decide` | 한 예정 시각에 해야 할 수집입니다. 그 예정 시각 이후에 시작해 성공한 run(수동 포함)이 있으면 채워집니다. |
| 기대 예정 시각 | `HealthEvaluation.ExpectedScheduledAt`, API `expectedScheduledAt` | 가장 최근에 지난 예정 시각입니다. 지금쯤이면 그 뒤에 시작한 run이 성공해 있어야 합니다. |
| 지금 실행 | `ScheduleDecision.IsDueNow` | 스케줄러가 더 기다리지 않고 지금 run을 시작해야 하는 상태입니다. |
| 재시도 간격 | 설정 `Collection:RetryInterval` | run이 Failed나 Aborted로 끝난 뒤, 같은 예정분의 다음 run을 시작하기까지 기다리는 시간입니다. |
| 자동 실행 횟수 | 설정 `Collection:MaxRunsPerSchedule` | 예정분 하나에 스케줄러가 시작할 수 있는 run 수입니다. 즉시 수집은 세지 않습니다. |
| 재시도 기간 | `RunSchedule.RetryWindow` | 재시도 간격 × 자동 실행 횟수입니다. 시도 사이 간격은 횟수보다 하나 적지만, run마다 걸리는 시간을 감안해 간격 한 번만큼 여유를 둡니다. |
| 남은 시도 | `RunSchedule.HasAttemptLeft` | 그 예정분의 run이 실행 중이거나, 다음 예정 시각이 아직 오지 않았고 자동 실행 횟수가 남은 상태입니다. |
| 상태 점검 | `RunHealth.Evaluate`, `GET /health` | 기대 예정 시각 뒤에 시작해 성공한 run이 있으면 정상(200)입니다. 예정 시각 뒤 재시도 기간 안이고 남은 시도가 있으면, 직전 예정분까지만 성공했어도 정상으로 봅니다. 그 밖에는 비정상(503)입니다. |
