# 유튜브 메타데이터 수집 서비스 — 구현 계획서

## 1. 개요

추적 대상 유튜브 영상 ID 목록을 기반으로, YouTube Data API를 통해 메타데이터(정적 정보 + 통계)를 정해진 간격(기본 하루)마다 수집하여 시계열로 저장하고, API로 노출한다.

- 규모: 최대 수천 ~ 수만 개 영상
- 주요 읽기 패턴: 영상별 최신 상태 조회(다수), 시계열 기반 차트(소수, 확장 예정)
- YouTube 통계는 지나간 날짜를 다시 가져올 수 없다. 수집 누락·오염은 복구 불가능한 손실이므로, 설계 전반에서 "잘못 기록하느니 기록하지 않는다"를 우선한다.

## 2. 경계 및 외부 인터페이스

### Tracked Video ID Source

`Task<IReadOnlyList<string>> GetTrackedVideoIdsAsync()`를 노출하는 읽기 전용 인터페이스. 호출 시점의 전체 추적 대상 ID를 반환하며, 정렬 보장은 없음. 구현체는 `VideoSource:Type`으로 선택한다.

- **cargo** — MediaWiki Cargo `action=cargoquery`. `limit`/`offset`으로 전체를 페이징한다.
  - 빈 페이지가 나올 때까지 받고, offset은 실제 받은 행 수만큼 넘긴다. 서버가 요청한 `limit`보다 적게 줄 수 있고(서버 측 상한), 파싱된 ID 수는 빈 필드 행이나 콤마 분할로 행 수와 다를 수 있다.
  - offset 페이징이 안정적이도록 `order_by`가 없으면 조회 필드로 지정한다.
  - 응답에 `error` 키가 있거나 페이징 상한을 넘으면 실패로 처리한다. 목록을 조용히 자르지 않는다.
- **text** — 본문을 `,`/줄바꿈으로 분할.

소스가 준 ID는 Fetch 단계에서 중복을 제거하고 형식(`^[A-Za-z0-9_-]{11}$`)을 검증한다. 형식 불일치 항목은 경고 후 제외한다(소량의 오타가 수집 전체를 막지 않도록). 에러 페이지 본문 같은 대량 불량은 §4의 소스 이상 가드가 잡는다.

추적할 channel_id는 별도 소스 없이, 수집할 때마다 video의 channel_id 집합에서 자동 파생한다.

### YouTube Data API

`Google.Apis.YouTube.v3`. `videos.list`/`channels.list`, ID 50개 단위 배치, 요청당 1 쿼터 유닛(part 수와 무관). 이 규모에서 쿼터는 문제되지 않는다.

원본 응답은 보존하지 않으므로, 나중에 필요해질 가능성이 높은 필드는 처음부터 요청·저장한다.

| 대상 | part | 저장 필드 | 용도 |
|---|---|---|---|
| video | `snippet` | title, channel_id, channel_title, published_at, tags, description, category_id | 기본 정보 |
| video | `snippet` | thumbnail_url(가장 큰 썸네일) | 위키의 공유 이미지. 영상마다 있는 크기가 달라 video_id만으로는 가장 큰 썸네일의 URL을 알 수 없음 |
| video | `contentDetails` | duration, region_allowed, region_blocked(국가 코드 정렬), is_age_restricted | 국가 차단·연령 제한은 재생/임베드 가능 여부를 좌우 |
| video | `statistics` | view/like/comment count | 통계 |
| video | `status` | privacy_status, embeddable, made_for_kids | 비공개는 API가 반환하지 않아 Unavailable이 되지만 일부공개(unlisted)는 반환되므로 공개와 구별하려면 필요. 아동용 지정은 댓글 비활성화(comment_count null)의 원인 |
| video | `liveStreamingDetails` | scheduled_start_at, actual_start_at, actual_end_at | 프리미어/라이브는 published_at과 실제 공개 시각이 다르고, 공개 전에는 통계가 비어 있음 |
| channel | `snippet` | title, description, custom_url, published_at | 기본 정보 |
| channel | `statistics` | subscriber/view/video count, hidden_subscriber_count | subscriber_count null이 비공개 설정인지 구분 |

요청하지 않는 part: `topicDetails`, `localizations`, `recordingDetails`, `player`, `paidProductPlacementDetails`. 동시 시청자 수는 실시간 값이라 간격을 두고 찍는 스냅샷에 무의미하므로 저장하지 않는다.

## 3. 데이터 모델 (개념 설계)

정확한 컬럼 타입/제약조건은 EF Core 마이그레이션에서 확정한다. 아래는 테이블 역할과 관계 정의 수준.

### `collection_runs` — 수집 실행 기록

수집 1회 = 1행. `trigger`(Scheduled | Manual), `status`(Running | Succeeded | Failed | Aborted), `started_at`, `finished_at`, `error`, 소스 ID 수, 수집 영상/채널 수, 신규·메타데이터 변경·상태 전이 수, 소모 쿼터.

- `Imported`는 정규 trigger가 아니라, 이 설계 이전(2026-09)에 수집된 데이터를 옮기며 날짜별로 합성한 run이다. 해당 기간의 상태 이력 일부(최초 Available, 이용 불가 전이 시점)는 당시 데이터에서 추론한 값이다.
- "이번 예정분을 수집했는가"는 그 예정 시각 이후에 시작한 `Succeeded` run 존재로 판단한다(§4 스케줄링).
- 성공·실패 모두 여기에 남는다.
- `Running`은 동시에 하나만 존재할 수 있다(부분 유니크 인덱스). 상주 서비스와 즉시 수집 CLI의 동시 쓰기를 막는다.
- 프로세스 비정상 종료로 남은 `Running`은 상주 서비스가 기동할 때 `Failed`로 정리한다. 즉시 수집 CLI는 정리하지 않는다(실행 중인 서비스의 run과 구별할 수 없으므로).
- run의 종료(`Succeeded` | `Aborted` | `Failed`)는 그 run이 아직 `Running`일 때만 기록된다. 수집 도중 정리된 run은 반영 전체가 롤백된다.

### `videos` — 영상의 현재 상태 (정적 + 최신 동적)

§2 표의 정적 필드와 최신 통계, 추적 상태 `status`(Available | Unavailable | Untracked)를 가진다. "이 영상 지금 어떤 상태인가"에 대한 단일 진입점.
불변식: `status` = 해당 영상 `video_status_history`의 마지막 값. 이용 불가/추적 제외 시 통계는 마지막 공개 상태를 그대로 유지한다.

썸네일 URL은 정적 필드로 보지 않고 최신 값만 둔다. 이미지를 교체해도 URL은 그대로여서 이력이 교체를 보여 주지 못하고, URL은 YouTube에 있는 크기가 달라질 때만 바뀌므로 메타데이터 이력에 섞으면 "메타데이터가 언제 바뀌었나" 조회가 오염된다.

### `video_metadata_history` — 정적 필드 변경 스냅샷

정적 필드 중 하나라도 바뀌면, `videos`의 정적 필드 전체를 복제한 행 + `recorded_date`(run이 시작한 KST 날짜) + `run_id`를 append. 필드 단위가 아니라 스냅샷 단위로 관리하여 특정 시점의 전체 상태를 한 번의 조회로 복원 가능하게 한다.

### `video_status_history` — 추적 상태 전이 로그 (append-only)

`status` + `recorded_date` + `run_id`. 전이가 감지된 run에서만 append. 이용 불가 시점에는 기록할 메타데이터가 없고, 메타데이터 이력에 섞으면 "메타데이터가 언제 바뀌었나" 조회가 오염되므로 분리한다.

상태 판정: 이번 소스 목록에 없음 → Untracked / 목록에 있으나 API가 반환하지 않음 → Unavailable / 목록에 있고 반환됨 → Available. 세 조건은 겹치지 않는다.
현재 `status`와 다를 때만 append하므로 재실행은 중복 행을 만들지 않는다.

### `video_stats_history` — 통계 시계열 (append-only)

video_id + run_id를 키로, 성공한 run마다 반환된 영상의 view/like/comment count를 한 행씩 기록한다. 각 행의 시각은 그 run의 `collection_runs.started_at`이다. 한 번 쓴 행은 바꾸지 않으므로, 언제 몇 번을 수집하든 run마다 별개의 점으로 남는다. 차트/시각화의 원천 데이터.

### `channels` / `channel_metadata_history` / `channel_status_history` / `channel_stats_history`

영상 쪽과 동일한 방식. 다만 채널의 Untracked는 "이번 수집에서 참조하는 영상이 없음", Unavailable은 "참조되었으나 API가 반환하지 않음"을 뜻한다.

## 4. 수집 설계

### 스케줄링

- 앱 내부 `BackgroundService`가 다음 예정 시각을 계산해 대기한다. SQLite는 단일 쓰기 주체가 적합하므로 API 서버와 같은 프로세스에 둔다.
- 예정 시각은 KST 기준 시각(`Collection:TimeKst`)부터 `Collection:Interval`마다 돌아온다. 간격은 임의의 길이를 쓸 수 있다. 하루를 나누어떨어지는 간격이면 날마다 같은 시각들이 되고, 그렇지 않으면 2026-01-01의 기준 시각부터 끊김 없이 이어진다.
- 예정 시각 T의 몫(예정분)은 T 이후에 시작해 성공한 run이 있으면 채워진다. 수동 run도 채우지만, T 전에 시작한 run은 점 하나를 더할 뿐 T의 몫을 채우지 않는다. 통계는 run마다 남으므로 예정과 무관한 수동 run도 시계열을 해치지 않는다.
- 가장 최근에 지난 예정분이 채워지지 않았으면 실행한다(기동 직후 포함). 다음 예정 시각이 오면 지난 예정분은 더 시도하지 않고 새 예정분으로 넘어간다.
- run이 `Failed`/`Aborted`로 끝나면 다음 예정 시각 전까지 `Collection:RetryInterval` 간격으로, 예정분마다 `Collection:MaxRunsPerSchedule`회까지 자동 실행한다. 수동 run은 횟수에 세지 않는다.
- `--collect-now`(trigger=Manual)는 예정분 충족 여부와 무관하게 1회 실행 후 종료한다.

### 파이프라인: Fetch → Guard → Apply

1. **Fetch** — 네트워크만, DB 쓰기 없음
   - 소스에서 추적 대상 ID 목록 조회
   - 50개 단위 `videos.list` → 응답의 channel_id 집합으로 50개 단위 `channels.list`
   - 요청 단위 재시도(최대 3회, 지수 백오프). 소진되면 run 전체를 `Failed`로 끝낸다. 실패한 요청을 건너뛰면 그 영상들이 Unavailable로 잘못 기록되므로 부분 진행은 하지 않는다.
   - 결과는 메모리의 수집 결과(`FetchResult`: 소스 ID 목록 + 영상/채널 DTO).
2. **Guard** — 소스 이상 가드(`SourceGuard`). 다음이면 run을 `Aborted`로 끝내고 데이터는 건드리지 않는다.
   - 소스 ID가 0개
   - 직전 `Succeeded` run의 소스 ID 수 대비 `Collection:SourceShrinkThreshold` 미만으로 감소
   - 직전 `Succeeded` run 대비 API가 반환한 영상 수가 같은 비율 미만으로 감소(대량 Unavailable 방지)
   - 의도적인 대량 제외는 `--collect-now --allow-shrink`로 1회 우회한다.
3. **Apply** — DB만, 네트워크 없음, 단일 트랜잭션
   - 수집 결과와 기존 행을 비교해 영상 → 채널 순으로 반영: 정적 필드 변경 시 metadata_history append, 통계는 현재 상태 갱신 + `*_stats_history` append, 상태 판정 결과가 현재 `status`와 다르면 status_history append
   - 반영과 상태 적용은 서로의 결과에 기대지 않으므로 호출 순서에 무관하다. 모든 쓰기는 마지막에 한 번 저장한다.
   - run을 `Succeeded`로 갱신
   - 기존 행은 묶음 단위로 미리 읽어 항목별 조회(N+1)를 피한다.

Apply는 입력(수집 결과 + DB)에 대해 결정적이므로 네트워크 없이 테스트한다. 실패 시 트랜잭션 전체가 롤백되어 다음 run이 전이를 다시 감지한다.

## 5. API 설계

### 데이터 접근

- SQLite 로컬 파일 + WAL 모드. 배치(쓰기)와 API(읽기) 동시 접근 안전.
- 인메모리 캐시 없이 EF Core로 직접 조회. 이 규모에서 SQLite 페이지 캐시로 충분.
- 공개 API. 별도 인증 없음.
- 응답은 전용 DTO로 반환한다(내비게이션 속성·내부 컬럼 비노출).
- OpenAPI 문서는 처리 메서드와 DTO의 문서 주석에서 생성한다. 문서를 보며 요청을 보내 볼 수 있는 화면(Scalar)을 함께 둔다. 인증 없는 공개 API이고 읽기만 하므로 둘 다 운영 환경에서도 연다.

### 엔드포인트

영상·채널마다 현재 상태, 통계 시계열, 메타데이터 이력, 상태 이력을 따로 노출하고, 영상·채널 목록과 변경 기록, 조회수 증가 순위, 조회수 돌파 기록, run 기록, 상태 점검을 더한다. 경로와 파라미터는 [README](README.md#api-엔드포인트)의 표를 따른다.

`GET /videos`는 영상 여러 개의 현재 상태를 한 번에 조회한다. 채널·추적 상태로 거르고 정렬해 페이지로 나누는 목록 조회와, `ids`로 지정한 영상만 받는 일괄 조회를 함께 맡는다.

- 항목은 목록 화면에 필요한 요약(제목, 채널, 게시 시각, 길이, 공개 상태, 통계, 추적 상태와 그 시작 시각)만 담는다. 설명과 태그는 크기가 커서 영상 하나를 조회할 때만 준다.
- 값이 같은 영상은 영상 ID순으로 놓는다. 좋아요·댓글 수는 같은 값이 흔해, 순서가 정해지지 않으면 페이지 사이에 영상이 겹치거나 빠진다. 값이 없는 영상은 정렬 방향과 관계없이 맨 뒤에 둔다.
- 데이터는 run이 성공할 때만 바뀌므로 페이지는 `limit`/`offset`으로 나눈다.
- `ids`는 대상과 순서를 모두 정하므로 다른 파라미터와 함께 받지 않는다. 요청한 순서대로 반환하고, 기록이 없거나 형식이 틀린 ID는 `missing`으로 알린다. ID 하나가 틀렸다고 나머지 영상까지 못 받지 않도록 400으로 처리하지 않는다. 비어 있는 `ids`는 빈 목록이다.
- `ids`가 상한을 넘으면 일부만 반환하지 않고 400으로 처리한다.
- 일부공개 영상도 소스에 있으면 담고, `privacyStatus`로 구별하게 한다.
- 응답에 마지막 성공 run과 그 수집 시각을 담아 통계가 언제 기준인지 알린다.
- 추적 상태의 시작 시각(`statusSince`)은 마지막 상태 이력을 남긴 run의 시작 시각이다. 상태 이력은 상태가 바뀔 때만 남으므로 조회 시점에 구하고 따로 저장하지 않는다. 볼 수 없게 된 영상을 최근 순으로 찾아 링크를 정리하는 데 쓴다.

`GET /channels`는 채널 여러 개의 현재 상태를 한 번에 조회한다. 정렬, 페이지, 추적 상태 필터는 영상 목록과 같은 규칙을 따른다.

- 순위의 기준은 채널 전체 조회수다. 소스에 있는 영상의 조회수만 더한 값은 담지 않는다.
- 소스에 있는 영상 수(`trackedVideoCount`)를 함께 담는다. `Untracked` 영상은 세지 않고, 소스에 있지만 지금 볼 수 없는 영상은 센다.
- 소스에 있는 영상이 모두 일부공개인 채널은 YouTube가 전체 조회수를 0으로 주기도 한다. 영상의 조회수로 채우지 않고 받은 값 그대로 보여준다.

통계 시계열은 run마다 한 항목을 수집 시각(run의 `started_at`)순으로 반환한다. `from`/`to`는 KST 날짜이며, run이 시작한 시각이 그 날짜 범위 안인 항목을 고른다.

통계 시계열과 메타데이터·상태 이력은 없는 영상·채널이면 단건 조회와 똑같이 404로 처리한다. 빈 목록은 대상은 있지만 조건에 맞는 기록이 없다는 뜻으로만 쓴다.

`GET /changes?from=&to=`는 run `from` 초과 `to` 이하에서 일어난 변경 기록을 대상별로 묶어 시간순으로 반환한다. 이력은 메타데이터 전체를 복제하고 run이 변경을 감지할 때만 남으므로, 범위 안의 이력을 같은 대상의 바로 앞 이력과 차례로 비교하면 빠짐없는 기록이 된다. 변경 필드는 저장하지 않고 조회 시점에 계산한다. 범위 안에서 바뀌었다가 되돌아온 값도 두 변경으로 모두 담는다.

- 대상마다 범위 안에서 바뀐 필드의 값을 시점 목록(`timeline`)으로 나열한다. 첫 항목은 시작 상태로, 범위 전부터 기록하던 대상은 run `from` 시점의 값, 범위 안에서 처음 기록한 대상은 처음 기록한 값이다. 이후 항목은 변경이 있었던 run마다 그 run에서 바뀐 필드의 새 값만 담는다. 값이 한 번씩만 나오므로 어떤 변경의 이전 값은 바로 앞 항목에서 읽는다. 같은 run에서 함께 바뀐 필드는 한 항목에 묶인다.
- 시작 상태 항목의 `runId`는 "그 run 시점의 상태"라는 뜻이다. 값 자체는 그보다 앞선 run에서 기록되었을 수 있다.
- `from`이 0이면 처음부터 보고, 0이 아닌데 없는 run이면 시작 시점을 정할 수 없어 400을 반환한다.
- 메타데이터는 필드 이름으로, 추적 상태는 `status`로 같은 값 묶음에 담는다.
- 영상의 `channelTitle`은 비교하지 않는다. 채널 메타데이터 변경과 겹쳐, 채널 이름 하나가 바뀌면 그 채널의 영상마다 변경이 생기기 때문이다. 이력과 run의 메타데이터 변경 수는 채널 제목 변경도 포함한다.
- 대상을 처음 기록할 때의 메타데이터와 상태는 변경으로 보지 않고, 범위 안에서 처음 기록한 대상을 `isNew`로 표시한다. 처음 기록되지도, 바뀌지도 않은 대상은 담지 않는다.
- run 하나의 변경은 `from = runId - 1`, `to = runId`로 본다.
- 통계(조회수 등)는 담지 않는다. 통계는 run마다 거의 늘 바뀌어 담으면 모든 대상이 매번 변경으로 잡히므로, 증감은 통계 시계열로 본다.

`GET /view-growth`는 두 run 사이에 조회수가 늘어난 영상을 증가량 순으로 조회한다. 통계 이력에서 조회 시점에 계산하며 따로 저장하지 않는다.

- 끝 날짜(`to`)까지의 마지막 성공 run과, 그 `days`일 전 날짜까지의 마지막 성공 run을 비교한다. 두 시점을 같은 규칙으로 고르므로 맞닿은 기간의 증가량을 더하면 전체 기간의 증가량이 된다. 기간 안의 첫 run을 시작으로 삼으면, 수집이 빠졌을 때 기간보다 훨씬 짧은 간격을 비교하게 된다.
- `days`만큼 오래된 run이 없으면 첫 성공 run을 시작으로 삼는다. 실제로 비교한 두 run과 수집 시각을 응답에 담아, 요청한 기간과 다를 수 있음을 알린다.
- 시작 run 뒤에 게시한 영상은 0에서 시작한 것으로 본다. 빼면 새로 올라와 빠르게 늘어난 영상이 순위에 나오지 않는다.
- 시작 run 전에 게시했지만 그때 조회수를 기록하지 않은 영상은 기간 중에 얼마나 늘었는지 알 수 없으므로 빼고, 그 수를 `excluded`로 알린다.
- 끝 run에서 API가 반환하지 않은 영상은 담지 않는다.
- 비교할 run이 둘이 안 되면 빈 순위를 반환한다.

`GET /milestones`는 조회수가 기준 이상인 영상과 기준을 넘은 시기를 조회한다. 통계 이력에서 조회 시점에 계산하며 따로 저장하지 않으므로, 기준 조회수는 요청마다 자유롭게 정한다.

- 통계는 run마다 남으므로 넘은 시각은 정확히 알 수 없다. 기준 이상으로 기록한 첫 run과 그 직전에 기록한 run을 함께 담아, 그 사이에 넘었음을 알린다.
- 첫 기록부터 기준 이상인 영상은 직전 기록이 없다. 게시한 뒤 첫 기록 전에 넘었다는 것만 알 수 있다.
- 직전 기록의 수집 시각이 늦은 순으로 놓고, 직전 기록이 없으면 게시 시각을 대신 쓴다. 기준 이상으로 기록한 시각을 쓰면, 오래전에 넘은 영상을 뒤늦게 추적했을 때 최근에 넘은 영상보다 앞에 나온다.
- 대상은 마지막으로 조회된 조회수로 고른다. 조회수가 줄어 기준 아래로 내려간 영상은 담지 않으므로, 같은 기준으로 본 영상 목록과 어긋나지 않는다.
- 기준이 1보다 작으면 거절한다. 허용 범위로 맞추면 요청과 다른 기준의 기록이 나간다.

`GET /health`는 가장 최근에 지난 예정 시각 이후에 시작한 `Succeeded` run이 있는지 본다. 정상 200, 아니면 503.

- 예정 시각 뒤 재시도 기간(`RetryInterval` × `MaxRunsPerSchedule`) 동안은, 이번 예정분이 성공할 기회가 남아 있으면 직전 예정분의 성공까지 허용한다. 기회가 남았다는 것은 이번 예정분의 run이 실행 중이거나, 다음 예정 시각이 오지 않았고 자동 실행 횟수가 남았다는 뜻이다.
- 재시도 기간은 스케줄러나 run이 멈춘 경우에도 끝내 503이 되게 하는 상한이다. 각 run이 걸리는 시간을 감안해 간격 한 번만큼 여유를 둔다.

추적 상태 값 집합(계약): `Available` | `Unavailable` | `Untracked`. DB에는 문자열로 저장되며, enum 멤버 rename은 저장 데이터 변경이므로 값 변경 시 마이그레이션이 필요하다.

## 6. 설정

Options 패턴 + `ValidateOnStart`. 필수 값이 비어 있거나 형식이 틀리면 기동 시점에 실패한다. 키와 기본값은 [README](README.md#설정)의 표를 따른다.

## 7. 프로젝트 구조 (C# / .NET)

ASP.NET Core 앱 하나(**Service** 프로젝트)이며 `src/` 바로 아래에 둔다. 역할은 폴더와 네임스페이스로 나눈다. 배포물과 소비자가 하나뿐이므로 어셈블리를 나누지 않는다.

- **Models / Data** — DB 모델, EF Core DbContext(SQLite) + 마이그레이션
- **YouTube / VideoSource** — YouTube API 클라이언트 래퍼, Video ID Source
- **Pipeline / Scheduling / Workers** — 수집 파이프라인(Fetch/Guard/Apply), 실행 시점 규칙, `BackgroundService` 스케줄러
- **Endpoints** — Minimal API

스키마는 EF Core Migrations로 관리하고 기동 시 적용한다.

## 8. 빌드 · 배포 · 저장소 규칙

- 컨테이너 이미지, 개발(amd64)·배포(ARM) 멀티아치. build 스테이지는 빌드 호스트 플랫폼에서 대상 아키텍처의 musl RID로 크로스 컴파일하고(`$BUILDPLATFORM` / `$TARGETARCH`), 런타임 스테이지에는 `RUN`을 두지 않아 QEMU 없이 빌드된다(GitHub Actions x64 러너 하나로 amd64·arm64 모두 빌드 가능).
- 런타임은 non-root로 실행한다. 기본 UID/GID는 1000(배포 환경의 데이터 디렉터리 소유자)이며 빌드 인자로 바꿀 수 있다.
- 빌드 입력은 Dockerfile의 `COPY`로 명시한다. BuildKit은 `COPY`가 참조하는 파일만 빌드 컨텍스트에서 전송하므로 `.dockerignore`는 두지 않는다. 새 빌드 입력이 생기면 Dockerfile만 고친다.
- `.gitignore`에는 이 프로젝트가 생성하는 것만 적는다. IDE·개인 도구 산출물은 각자 global ignore에서 처리한다.
- 패키지 버전은 Central Package Management(`Directory.Packages.props`)로 고정하고 와일드카드 버전은 쓰지 않는다.
- 배포 서버에서는 이 저장소를 그대로 복제해 `compose.yaml`로 실행한다. 시크릿은 서버의 `.env`에 두고, 외부 네트워크 `chp_proxy`로 리버스 프록시와 위키에 연결한다. 공개 주소(`yt-stats.changpop.wiki`)의 라우팅은 `infra-compose-stacks` 저장소가 맡는다.
- DB는 매일 SQLite 온라인 백업으로 복사해 서버와 원격 저장소(B2)에 함께 둔다. 과거 통계는 다시 수집할 수 없으므로 서버를 잃어도 복원할 수 있어야 한다. 손상 검사를 통과한 백업만 남기고, 원격의 백업은 자동으로 지우지 않는다.
