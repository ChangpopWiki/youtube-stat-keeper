# YoutubeStatKeeper

창팝위키에 등재된 창팝 영상의 유튜브 통계를 정해진 간격(기본 하루)마다 기록하고, 그 기록을 다시 창팝위키에 제공하는 서비스.

유튜브는 지나간 날짜의 조회수를 알려주지 않습니다. 그때 기록하지 않은 통계는 다시 얻을 수 없으므로, 이 서비스가 정해진 간격마다 남겨 둡니다.

1. 창팝위키의 Cargo 테이블에서 등재된 영상 ID 목록을 읽습니다.
2. YouTube Data API로 각 영상과 그 영상을 올린 채널의 메타데이터·통계(조회수, 좋아요, 댓글 수 등)를 수집해, 수집할 때마다 따로 저장합니다.
3. 저장한 현재 상태와 통계 추이를 REST API로 제공해 창팝위키에서 활용할 수 있게 합니다.

## 기술 스택

- .NET 11, ASP.NET Core Minimal API
- EF Core + SQLite (WAL 모드)
- YouTube Data API v3
- Docker (Alpine 기반)

## 로컬 개발

### Docker (권장)

```bash
cp .env.example .env   # 설정 채우기
docker network create chp_proxy   # 처음 한 번만. 리버스 프록시, 위키와 함께 쓰는 네트워크
docker compose up -d
```

`.env.example`에는 `COMPOSE_FILE=compose.yaml:compose.dev.yaml`이 들어 있어 개발 설정(`compose.dev.yaml`)이 자동으로 함께 적용됩니다. 프로덕션 `.env`에는 이 줄을 넣지 않으므로 같은 명령이 `compose.yaml`만 사용합니다.

소스 수정 시 `dotnet watch`가 자동 재시작합니다. API는 `http://localhost:8080`에서 접근.

### dotnet CLI 직접 실행

```bash
cd src
dotnet run
```

앱 기동 시 SQLite DB가 생성되고 EF Core 마이그레이션이 적용됩니다. Development 환경에서는 `appsettings.Development.json`에 따라 레포의 `var/youtube-stat-keeper.db`를 사용합니다.

### 스키마 변경

`dotnet-ef`는 로컬 도구(`dotnet-tools.json`)로 고정되어 있습니다. 모델 변경 후 마이그레이션을 추가합니다:

```bash
dotnet tool restore
dotnet ef migrations add <이름> --project src --output-dir Data/Migrations
```

마이그레이션은 다음 기동 시 자동 적용됩니다.

### 즉시 수집 (CLI)

스케줄 대기 없이 수집을 1회 실행하고 종료합니다:

```bash
docker compose up collect-now
```

`dotnet` CLI로 직접 실행할 때는:

```bash
cd src
dotnet run -- --collect-now
```

실패하거나 다른 수집이 실행 중이면 종료 코드 1로 끝납니다. 비정상 종료로 남은 실행 중 기록은 상주 서비스가 기동할 때 정리하므로, 그런 기록이 남아 있으면 서비스를 먼저 띄워야 즉시 수집이 됩니다. 프로덕션 컨테이너에서는 전용 서비스 없이 `docker compose run --rm youtube-stat-keeper --collect-now`로 실행합니다.

이번 예정분을 이미 수집했어도 다시 수집합니다. 성공하면 그 시점의 통계가 앞선 기록과 별개로 하나 더 남고, 실패하면 아무것도 남기지 않습니다. 모든 실행(성공·실패)은 `collection_runs` 테이블에 기록됩니다.

## 설정

설정은 기동할 때 검증하며, 필수 값이 비었거나 형식이 틀리면 기동하지 않습니다.

| 키 | 설명 | 기본값 |
|----|------|--------|
| `YouTube:ApiKey` | YouTube Data API 키 | (필수) |
| `VideoSource:Type` | 소스 종류: `cargo` \| `text` | (필수) |
| `VideoSource:Url` | 추적할 video_id 목록을 반환하는 HTTP 엔드포인트 | (필수) |
| `Collection:TimeKst` | 예정 시각의 기준이 되는 KST 시각 (`HH:mm` 형식) | `"00:00"` |
| `Collection:Interval` | 자동 수집 간격 (`TimeKst`부터 이 간격마다 예정 시각) | `"1.00:00:00"` |
| `Collection:RetryInterval` | 실패 후 같은 예정분 안에서 다시 시도하기까지의 간격 | `"01:00:00"` |
| `Collection:MaxRunsPerSchedule` | 예정 시각 하나당 최대 자동 실행 횟수 | `4` |
| `Collection:SourceShrinkThreshold` | 직전 성공 대비 소스 ID 수·반환 영상 수가 이 비율 미만이면 수집 중단 | `0.5` |
| `ConnectionStrings:Default` | SQLite 연결 문자열(상대 경로는 ContentRoot 기준) | `"Data Source=data/youtube-stat-keeper.db"` |

### VideoSource 동작

- `cargo`: MediaWiki `action=cargoquery` URL. `fields=`의 첫 필드에서 ID를 읽고, 빈 페이지가 나올 때까지 `offset`으로 페이징한다. `order_by`가 없으면 그 필드로 정렬을 지정한다. 응답에 `error`가 있으면 실패로 처리한다.
- `text`: 본문을 `,`, 줄바꿈으로 split하여 videoId 목록으로 사용.
- 두 경우 모두 중복을 제거하고 형식(11자 `[A-Za-z0-9_-]`)이 맞지 않는 항목은 경고 후 제외한다.

### 소스 이상 가드

소스 ID가 0개이거나, 직전 성공 수집 대비 소스 ID 수 또는 API가 반환한 영상 수가 `SourceShrinkThreshold` 미만으로 줄면 수집을 반영하지 않고 중단(`Aborted`)한다. 의도적으로 추적 목록을 크게 줄였다면 다음으로 1회 반영한다:

```bash
dotnet run -- --collect-now --allow-shrink
```

## Docker Compose 배포

프로덕션은 CI가 GHCR에 올린 이미지를 받아 실행합니다(`compose.yaml`은 `build:` 없이 `image:`만 지정).
```bash
docker compose pull
docker compose up -d
```

`IMAGE_TAG`를 지정하면 해당 버전(`26.10-r3` 형식)으로 고정되고, 비우면 `latest`를 씁니다. GHCR 패키지가 private이면 서버에서 `read:packages` 권한의 PAT로 `docker login ghcr.io`를 먼저 실행합니다.

컨테이너는 외부 네트워크 `chp_proxy`에 연결되며 포트를 직접 열지 않습니다. 같은 네트워크의 위키는 `http://youtube-stat-keeper:8080`으로 접속하고, 공개 주소 `https://yt-stats.changpop.wiki`는 [infra-compose-stacks](https://github.com/ChangpopWiki/infra-compose-stacks)의 리버스 프록시가 연결합니다.

### 백업과 복원

`backup` 서비스가 매일 05:00(KST)에 DB를 복사해 손상 여부를 검사하고, 압축한 파일을 `var/backup/`과 Backblaze B2에 저장합니다. 서비스를 멈출 필요는 없습니다.

- `daily/`: 최근 `MAX_DAILY_BACKUPS`개(기본 7개)
- `monthly/`: 달마다 마지막 백업 하나. 지우지 않습니다.
- B2: 올린 파일을 지우지 않습니다. `.env`에 `B2_BUCKET_NAME`이 없으면 서버에만 백업을 남기고 실패로 기록합니다.

바로 백업하려면:

```bash
docker compose exec backup python /scripts/backup_db.py
```

복원할 때는 서비스를 멈추고 지금의 DB 파일을 옮긴 다음, 백업의 압축을 풀어 그 자리에 둡니다.

```bash
docker compose stop youtube-stat-keeper
mkdir var/before-restore
mv var/youtube-stat-keeper.db* var/before-restore/
gunzip --stdout var/backup/daily/<백업 파일>.db.gz > var/youtube-stat-keeper.db
docker compose up --detach
```

### CI 이미지 빌드

`.github/workflows/docker.yml`이 main push(소스·빌드 설정 변경 시)마다 테스트 후 amd64·arm64 이미지를 빌드해 `ghcr.io/changpopwiki/youtube-stat-keeper`에 push합니다. 태그는 `latest`, `YY.M-r<실행 번호>`, `sha-<커밋>`입니다. Actions 탭에서 수동 실행(`workflow_dispatch`)하면 기본적으로 빌드만 하고, `GHCR에 푸시하기`를 켜면 push합니다.

### 멀티아치 빌드

```bash
docker buildx build --platform linux/amd64,linux/arm64 -t youtube-stat-keeper .
```

빌드 스테이지가 빌드 호스트에서 크로스 컴파일하므로 QEMU 없이 빌드됩니다. 컨테이너는 UID/GID 1000으로 실행되며, 마운트하는 데이터 디렉터리(`var/`)의 소유자를 이에 맞춥니다. 다른 값이 필요하면:

```bash
docker buildx build --build-arg RUNTIME_UID=1001 --build-arg RUNTIME_GID=1001 -t youtube-stat-keeper .
```

### 패키지 버전

패키지 버전은 `Directory.Packages.props`(Central Package Management)에서만 관리합니다. csproj에는 버전을 적지 않습니다.

## API 엔드포인트

브라우저로 `/docs`를 열면 API 문서를 보면서 요청을 보내 볼 수 있습니다. OpenAPI 문서는 `/openapi/v1.json`에 있습니다.

| 엔드포인트 | 설명 |
|-----------|------|
| `GET /videos?channelId=&status=&sort=&limit=&offset=` | 조건에 맞는 영상 목록 (요약 + 최신 통계) |
| `GET /videos?ids=` | 콤마로 이은 ID(최대 100개)의 영상 목록 (요약 + 최신 통계) |
| `GET /videos/{videoId}` | 영상 현재 상태 (정적 + 최신 통계) |
| `GET /videos/{videoId}/history?from=&to=` | 통계 시계열 (성공한 run마다 한 항목, 수집 시각순) |
| `GET /videos/{videoId}/metadata-history` | 정적 필드 변경 이력 |
| `GET /videos/{videoId}/status-history` | 추적 상태 전이 이력 |
| `GET /channels?status=&sort=&limit=&offset=` | 조건에 맞는 채널 목록 (요약 + 채널 전체의 최신 통계) |
| `GET /channels/{channelId}` | 채널 현재 상태 |
| `GET /channels/{channelId}/history?from=&to=` | 채널 통계 시계열 (성공한 run마다 한 항목, 수집 시각순) |
| `GET /channels/{channelId}/metadata-history` | 채널 정적 필드 변경 이력 |
| `GET /channels/{channelId}/status-history` | 채널 추적 상태 전이 이력 |
| `GET /collection-runs?limit=` | 최근 수집 실행 기록 (기본 30, 최대 365) |
| `GET /changes?from=&to=` | run `from` 초과 `to` 이하에서 일어난 영상·채널의 메타데이터·추적 상태 변경을 대상별 시간순으로 (`to` 생략 시 마지막 run까지, 영상의 채널 제목은 비교하지 않음) |
| `GET /view-growth?days=&to=&limit=` | 두 run 사이에 조회수가 늘어난 영상 순위 (증가량 내림차순) |
| `GET /milestones?views=&limit=&offset=` | 조회수가 `views`(기본 1000000) 이상인 영상과 넘은 시기, 최근에 넘은 순 (기본 50개, 최대 100개) |
| `GET /health` | 마지막 성공 수집이 스케줄을 따라오고 있으면 200, 아니면 503 |

- 영상 목록의 `sort`는 `viewCount`, `likeCount`, `commentCount`, `publishedAt`, `statusSince` 중 하나, 채널 목록의 `sort`는 `viewCount`, `subscriberCount`, `videoCount`, `trackedVideoCount` 중 하나. 앞에 `-`를 붙이면 내림차순 (기본 `-viewCount`). 값이 없는 항목은 항상 맨 뒤.
- 영상·채널 목록의 `limit`는 기본 50, 최대 100. `total`은 페이지로 나누기 전의 수.
- 영상·채널 목록은 기본으로 모든 추적 상태를 담으므로, 순위처럼 지금 볼 수 있는 대상만 필요하면 `status=Available`로 거른다.
- `ids`는 다른 파라미터와 함께 쓸 수 없다. 영상은 요청한 순서대로 반환하고, 기록이 없거나 형식이 틀린 ID는 `missing`에 담는다.
- 영상·채널 목록의 `runId`, `collectedAt`은 마지막으로 성공한 run. `Available`이 아닌 대상의 통계는 마지막으로 조회된 때의 값이다.
- 영상의 `statusSince`는 지금 추적 상태를 처음 기록한 run의 시작 시각. `Unavailable`이면 그 run과 바로 앞 run 사이에 볼 수 없게 된 것이다. 최근에 볼 수 없게 된 영상은 `status=Unavailable&sort=-statusSince`로 찾는다.
- 영상의 `thumbnailUrl`은 유튜브에 실제로 있는 가장 큰 썸네일의 주소이고, `GET /videos/{videoId}`에만 담는다. 크기는 영상에 따라 1280x720, 640x480, 480x360 등이다. 이 값이 생긴 뒤로 수집된 적이 없는 영상은 `null`이다. 최신 값만 두므로 메타데이터 이력과 변경 기록에는 나오지 않는다.
- 채널의 `viewCount`, `videoCount`는 채널 전체의 값이고, `trackedVideoCount`는 그 채널이 올린 영상 가운데 소스에 있는 영상 수. 일부공개 영상만 올린 채널은 `viewCount`가 0일 수 있다.
- 조회수 증가 순위는 `to` 날짜(KST, 생략 시 마지막 성공 run의 날짜)까지의 마지막 성공 run과, 그 `days`일 전(기본 7, 최대 3650) 날짜까지의 마지막 성공 run을 비교한다. 그만큼 오래된 run이 없으면 첫 성공 run과 비교한다. `to`가 마지막 run보다 늦으면 비교 기간이 짧아지거나 순위가 비므로, 최신 순위는 `to` 없이 요청한다. `limit`는 기본 10, 최대 100.
- 조회수 증가 순위의 실제 비교 기간은 수집이 빠졌으면 `days`보다 길 수 있으므로, 화면에는 응답의 `from`, `to`에 담긴 `collectedAt`을 표시한다.
- 조회수 증가 순위에서 `from` run 뒤에 게시한 영상은 0에서 시작한 것으로 센다. 그 밖에 시작이나 끝의 조회수를 모르는 영상은 빼고, 그 수를 `excluded`에 담는다.
- 조회수 돌파 기록에서 영상은 `lastBelow`(기준 미만이던 마지막 기록)와 `firstReached`(기준 이상이 된 첫 기록)의 `collectedAt` 사이에 기준을 넘었다. 첫 기록부터 기준 이상이면 `lastBelow`가 `null`이며, 게시한 뒤 `firstReached` 전에 넘었다는 것만 알 수 있다.
- 조회수 돌파 기록은 `lastBelow`의 `collectedAt`이 늦은 순이며, `null`이면 `publishedAt`을 대신 쓴다. 조회수가 줄어 기준 아래로 내려간 영상은 담지 않는다.
- `/videos/{videoId}`와 `/channels/{channelId}`, 그 아래의 이력 조회는 없는 ID면 404. 이력 조회에서 ID는 있지만 조건에 맞는 기록이 없으면 빈 목록.
- 통계 시계열의 `from`, `to`는 `yyyy-MM-dd` 형식의 KST 날짜 (선택, 둘 다 포함). 그 run이 시작한 시각으로 거른다.
- 시각(`publishedAt`, `startedAt`, `collectedAt`, `statusSince` 등)은 UTC(ISO 8601, `Z`), 날짜(`recordedDate`, run이 시작한 날짜)는 KST 기준.
- 추적 상태 `status`: `Available` | `Unavailable` | `Untracked`.
- 이력·통계 항목의 `runId`는 `/collection-runs`의 `id`와 대응한다.

## 프로젝트 구조

코드와 문서에서 쓰는 용어는 [용어집](docs/GLOSSARY.md)에 정리되어 있습니다.

```
src/                # ASP.NET Core 앱 하나(YoutubeStatKeeper.Service.csproj)
├── Models/         # EF Core 엔티티
├── Data/           # AppDbContext, EF Core 마이그레이션
├── YouTube/        # YouTube API 클라이언트
├── VideoSource/    # 영상 ID 소스(cargo, text)
├── Pipeline/       # run 하나의 수집 (RunPipeline: Fetcher → SourceGuard → Applier, RunStore)
├── Scheduling/     # 실행 시점 규칙(RunSchedule)과 /health 판정(RunHealth)
├── Workers/        # 상주 스케줄러(RunScheduler, BackgroundService)
└── Endpoints/      # Minimal API 엔드포인트
tests/              # 테스트 프로젝트 하나(YoutubeStatKeeper.Tests.csproj), src와 같은 폴더 구성
backup/             # DB 백업 스크립트와 실행 예약
```

수집 흐름은 다음 순서로 읽으면 따라가기 쉽습니다.

1. `Program.cs`, `AppStartup.cs` — 상주 서비스와 즉시 수집(`--collect-now`)의 진입점
2. `Workers/RunScheduler.cs`, `Scheduling/RunSchedule.cs` — 언제 run을 시작하는가
3. `Pipeline/RunPipeline.cs` — run 하나의 전체 흐름
4. `Pipeline/Fetcher.cs`, `Pipeline/SourceGuard.cs`, `Pipeline/Applier.cs` — 각 단계
5. `Pipeline/TrackedWriter.cs` — 영상·채널 반영 규칙
6. `Pipeline/RunStore.cs` — run 기록과 상태 전이

## 동작 방식

상주 서비스의 스케줄러와 즉시 수집이 같은 파이프라인으로 run을 하나씩 실행합니다. 동시에 실행 중인 run은 하나뿐입니다.

```mermaid
flowchart TD
    S["상주 서비스 · RunScheduler<br/>RunSchedule로 실행 시점 판단"] -->|Scheduled| P
    C["즉시 수집 · --collect-now"] -->|Manual| P
    P["RunPipeline"] --> ST["run 시작 · RunStore.StartAsync<br/>Running으로 기록"]
    ST -->|다른 run이 Running| X["시작하지 않음<br/>RunAlreadyRunningException"]
    ST --> F["Fetch · Fetcher<br/>소스에서 영상 ID를 읽어 정규화<br/>videos.list → channels.list<br/>요청당 ID 50개, 요청마다 최대 3회 재시도"]
    F --> R[/"수집 결과 · FetchResult<br/>소스 ID, 영상·채널 DTO"/]
    R --> G{"Guard · SourceGuard<br/>직전 성공 run보다<br/>크게 줄었나요?"}
    G -->|예| AB["Aborted · RunStore.AbortAsync<br/>DB에 반영하지 않음"]
    G -->|아니요| A["Apply · Applier · 트랜잭션 하나<br/>UpsertAsync: 현재 상태, 메타데이터 이력, 통계 이력<br/>ApplyStatusesAsync: 추적 상태, 상태 이력"]
    A --> SU["Succeeded · RunStore.SucceedAsync<br/>커밋"]
    F -. 예외 .-> FA["Failed · RunStore.FailAsync<br/>반영 전체 롤백"]
    A -. 예외 .-> FA
```

- **Fetch**는 네트워크만 쓰고 DB에는 쓰지 않습니다. 재시도가 모두 실패하면 일부만 반영하지 않고 run 전체가 Failed로 끝납니다.
- **Guard**는 [소스 이상 가드](#소스-이상-가드)입니다. 소스나 API 응답이 비정상적으로 줄었으면 아무것도 반영하지 않습니다.
- **Apply**는 DB만 쓰고 트랜잭션 하나로 처리합니다. 소스에 있고 API 응답에 있는 대상은 `Available`, 소스에 있지만 응답에 없는 대상은 `Unavailable`, 소스에서 빠진 대상은 `Untracked`가 됩니다. 상태가 바뀌어도 기존 데이터는 지우지 않습니다.
- 예약 run이 Failed나 Aborted로 끝나면 스케줄러가 `RetryInterval` 뒤에 다시 시도하며, 다음 예정 시각 전까지 예정분마다 `MaxRunsPerSchedule`회까지 자동으로 실행합니다.

run 하나의 상태는 다음과 같이 바뀝니다. 모든 run은 `collection_runs`에 남습니다.

```mermaid
stateDiagram-v2
    [*] --> Running: StartAsync
    Running --> Succeeded: Apply 성공
    Running --> Aborted: 소스 이상 가드
    Running --> Failed: 예외
    Running --> Failed: 비정상 종료 후 상주 서비스가 기동하며 정리
    Succeeded --> [*]
    Aborted --> [*]
    Failed --> [*]
```

종료는 그 run이 아직 `Running`일 때만 기록됩니다. 수집 도중 다른 프로세스가 run을 Failed로 정리했다면, 그 run의 반영은 롤백되고 결과를 덮어쓰지 않습니다. 설계 근거는 [PLAN.md](PLAN.md)의 수집 설계에 있습니다.
